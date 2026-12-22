using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.People;
using Rota.Infrastructure.EInvoice;

namespace Rota.Infrastructure.People;

/// <summary>
/// İşten ayrılış hesabı ve MUHSGK veri seti.
///
/// <para>Kıdem tavanı bordro parametrelerinden gelir. Tavanı koda gömmek, tavan
/// değiştiği anda tüm hesapların sessizce yanlışa dönmesi demektir; parametre yoksa
/// hesap yapılmaz, çünkü tavansız hesap gerçekte ödenecek tutardan yüksek çıkar.</para>
/// </summary>
public sealed class TerminationService(
    IApplicationDbContext db,
    IHumanResourcesService humanResources,
    IOptions<EInvoiceSettings> eInvoiceOptions) : ITerminationService
{
    public async Task<TerminationSettlement?> PreviewAsync(
        Guid employeeId, DateOnly terminatedOn, long monthlyBenefits = 0,
        bool payNotice = true, CancellationToken ct = default)
    {
        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId, ct);

        if (employee is null) return null;

        var parameters = await db.PayrollParameterSets.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Year == terminatedOn.Year, ct);

        if (parameters is null) return null;

        var dailyWage = SeveranceCalculator.DailyWage(employee.GrossSalary, monthlyBenefits);

        var severance = SeveranceCalculator.Severance(
            employee.HiredOn, terminatedOn, dailyWage,
            parameters.SeveranceCeiling, parameters.StampDutyRate);

        // İhbar süresi kullandırıldıysa tazminat doğmaz; ayrılış ekranında seçilir.
        var notice = payNotice
            ? SeveranceCalculator.NoticePay(employee.HiredOn, terminatedOn, dailyWage)
            : NoticePayResult.None;

        // Kullanılmayan yıllık izin ücreti de ayrılışta ödenir; günlük ücret üzerinden.
        var balance = await humanResources.BalanceAsync(employeeId, terminatedOn, ct);
        var unusedDays = Math.Max(0, balance?.Remaining ?? 0);

        return new TerminationSettlement(
            employee.Id, employee.FullName, employee.HiredOn, terminatedOn,
            severance, notice, unusedDays, dailyWage * unusedDays);
    }

    public async Task<MuhsgkDeclaration?> BuildMuhsgkAsync(
        int year, int month, CancellationToken ct = default)
    {
        var slips = await db.Payslips.AsNoTracking()
            .Where(p => p.Year == year && p.Month == month)
            .ToListAsync(ct);

        if (slips.Count == 0) return null;

        var employeeIds = slips.Select(s => s.EmployeeId).Distinct().ToList();

        // Süzgeç işten çıkanı görebilmek için atlanıyor: personel çıkışta yumuşak silinir
        // ama bordrosu durur, adı beyannameye yazılmalı. Kiracı kapsamı elle geri konuyor —
        // bordroların şirketi neyse personel de o şirketten okunur. Atlanan süzgeç
        // ikisini birden kaldırdığı için burada açıkça yazılmazsa başka bir şirketin
        // personeli de eşleşebilirdi.
        var companyIds = slips.Select(s => s.CompanyId).Distinct().ToList();

        var employees = await db.Employees.AsNoTracking().IgnoreQueryFilters()
            .Where(e => employeeIds.Contains(e.Id) && companyIds.Contains(e.CompanyId))
            .Select(e => new { e.Id, e.FullName, e.NationalId })
            .ToDictionaryAsync(e => e.Id, ct);

        // Prim gün sayısı: tam ay çalışan için 30. Kısmi ay (giriş/çıkış) burada
        // hesaplanmıyor; bordro zaten tam ay üzerinden üretiliyor ve gün sayısını
        // uydurmak SGK tarafında yanlış hizmet kaydı doğurur.
        var daysInPeriod = 30;

        var lines = slips.Select(slip =>
        {
            var employee = employees.GetValueOrDefault(slip.EmployeeId);

            return new MuhsgkLine(
                employee?.NationalId ?? "",
                employee?.FullName ?? "—",
                daysInPeriod,
                slip.Gross,
                slip.CumulativeTaxBase,
                slip.IncomeTax,
                slip.StampDuty,
                slip.SgkEmployee + slip.UnemploymentEmployee,
                slip.SgkEmployer + slip.UnemploymentEmployer);
        }).ToList();

        var settings = eInvoiceOptions.Value;

        return new MuhsgkDeclaration(
            year, month, settings.Vkn, settings.Title, lines);
    }
}
