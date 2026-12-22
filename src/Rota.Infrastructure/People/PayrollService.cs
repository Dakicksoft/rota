using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.People;

namespace Rota.Infrastructure.People;

/// <summary>
/// Bordro üretimi ve muhasebeleştirme. Hesap <see cref="PayrollCalculator"/> içinde;
/// burası parametreleri, kümülatif matrahı ve yevmiye kaydını yönetir.
/// </summary>
public sealed class PayrollService(
    IApplicationDbContext db, ILedgerService ledger, IDateTime dateTime) : IPayrollService
{
    private const string SourceType = "payroll";

    public async Task<PayrollParameters?> ParametersAsync(int year, CancellationToken ct = default)
    {
        var set = await db.PayrollParameterSets.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Year == year, ct);

        if (set is null) return null;

        var brackets = await db.PayrollTaxBrackets.AsNoTracking()
            .Where(b => b.Year == year)
            .OrderBy(b => b.Sequence)
            .ToListAsync(ct);

        return set.ToParameters(brackets.Select(b => b.ToBracket()).ToList());
    }

    public async Task<PayrollParameterSet> SaveParametersAsync(
        int year, long minimumWageGross, decimal sgkEmployeeRate,
        decimal unemploymentEmployeeRate, decimal sgkEmployerRate,
        decimal unemploymentEmployerRate, decimal stampDutyRate,
        IReadOnlyList<TaxBracket> brackets, decimal sgkCeilingMultiplier = 7.5m,
        bool applyMinimumWageExemption = true, CancellationToken ct = default)
    {
        var existing = await db.PayrollParameterSets.FirstOrDefaultAsync(p => p.Year == year, ct);
        if (existing is not null) db.PayrollParameterSets.Remove(existing);

        var oldBrackets = await db.PayrollTaxBrackets.Where(b => b.Year == year).ToListAsync(ct);
        db.PayrollTaxBrackets.RemoveRange(oldBrackets);

        var set = PayrollParameterSet.Create(
            year, minimumWageGross, sgkEmployeeRate, unemploymentEmployeeRate,
            sgkEmployerRate, unemploymentEmployerRate, stampDutyRate,
            sgkCeilingMultiplier, applyMinimumWageExemption);

        db.PayrollParameterSets.Add(set);

        db.PayrollTaxBrackets.AddRange(brackets.Select((b, index) =>
            PayrollTaxBracket.Create(year, index, b.UpperLimit, b.Rate)));

        await db.SaveChangesAsync(ct);
        return set;
    }

    public async Task<PayrollRunResult> RunAsync(
        int year, int month, bool post = false, CancellationToken ct = default)
    {
        if (month is < 1 or > 12)
            return PayrollRunResult.Empty(year, month) with { Skipped = ["Geçersiz ay."] };

        var parameters = await ParametersAsync(year, ct);
        if (parameters is null)
            return PayrollRunResult.Empty(year, month) with
            {
                Skipped = [$"{year} yılının bordro parametreleri tanımlı değil."],
            };

        var periodEnd = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        var periodStart = new DateOnly(year, month, 1);

        var employees = await db.Employees
            .Where(e => e.HiredOn <= periodEnd
                        && (e.TerminatedOn == null || e.TerminatedOn >= periodStart))
            .ToListAsync(ct);

        var existing = await db.Payslips
            .Where(p => p.Year == year && p.Month == month)
            .Select(p => p.EmployeeId)
            .ToListAsync(ct);

        var alreadyRun = existing.ToHashSet();

        // Kümülatif matrah aynı yılın önceki dönemlerinden devralınır.
        var priors = await db.Payslips.AsNoTracking()
            .Where(p => p.Year == year && p.Month < month)
            .ToListAsync(ct);

        var skipped = new List<string>();
        var slips = new List<Payslip>();

        foreach (var employee in employees)
        {
            if (alreadyRun.Contains(employee.Id))
            {
                skipped.Add($"{employee.FullName}: dönem zaten işlenmiş.");
                continue;
            }

            if (employee.GrossSalary <= 0)
            {
                skipped.Add($"{employee.FullName}: brüt ücret tanımlı değil.");
                continue;
            }

            var cumulative = priors
                .Where(p => p.EmployeeId == employee.Id)
                .OrderByDescending(p => p.Month)
                .Select(p => p.CumulativeTaxBase)
                .FirstOrDefault();

            var result = PayrollCalculator.Calculate(employee.GrossSalary, cumulative, parameters);
            slips.Add(Payslip.Create(employee.Id, year, month, result));
        }

        var breakdown = BuildBreakdown(slips, employees);

        if (!post)
            return new PayrollRunResult(year, month, slips.Count,
                slips.Sum(s => s.Gross), slips.Sum(s => s.NetPay),
                slips.Sum(s => s.EmployerCost), skipped, breakdown);

        db.Payslips.AddRange(slips);
        await db.SaveChangesAsync(ct);

        if (slips.Count > 0) await PostAsync(slips, employees, periodEnd, ct);

        return new PayrollRunResult(year, month, slips.Count,
            slips.Sum(s => s.Gross), slips.Sum(s => s.NetPay),
            slips.Sum(s => s.EmployerCost), skipped, breakdown);
    }

    public async Task<IReadOnlyList<Payslip>> ListAsync(
        int year, int month, CancellationToken ct = default) =>
        await db.Payslips.AsNoTracking()
            .Where(p => p.Year == year && p.Month == month)
            .ToListAsync(ct);

    public async Task<PayrollResult?> PreviewAsync(
        Guid employeeId, int year, int month, CancellationToken ct = default)
    {
        var parameters = await ParametersAsync(year, ct);
        if (parameters is null) return null;

        var employee = await db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId, ct);

        if (employee is null) return null;

        var cumulative = await db.Payslips.AsNoTracking()
            .Where(p => p.EmployeeId == employeeId && p.Year == year && p.Month < month)
            .OrderByDescending(p => p.Month)
            .Select(p => (long?)p.CumulativeTaxBase)
            .FirstOrDefaultAsync(ct) ?? 0;

        return PayrollCalculator.Calculate(employee.GrossSalary, cumulative, parameters);
    }

    /// <summary>
    /// Bordronun hangi maliyet hesabına ne kadar düştüğü. Önizlemede de dönüyor:
    /// muhasebeleştirmeden önce "sürücü maliyeti nereye yazılacak" görülebilmeli.
    /// </summary>
    private static IReadOnlyList<PayrollCostLine> BuildBreakdown(
        IReadOnlyList<Payslip> slips, IReadOnlyList<Employee> employees)
    {
        var departments = employees.ToDictionary(e => e.Id, e => e.Department);

        return slips
            .GroupBy(slip => PayrollCostAllocation.AccountFor(
                departments.GetValueOrDefault(slip.EmployeeId, Department.Administration)))
            .Select(g => new PayrollCostLine(
                g.Key, PayrollCostAllocation.AccountLabel(g.Key), g.Count(),
                g.Sum(s => s.EmployerCost)))
            .OrderBy(l => l.AccountCode)
            .ToList();
    }

    /// <summary>
    /// Bordronun muhasebe kaydı. Gider brüt ücret ve işveren payının toplamıdır; kesintiler
    /// çalışana değil devlete borçtur, bu yüzden 360 ve 361'e ayrılır.
    ///
    /// <para><b>Gider hesabı departmana göre ayrışır:</b> sürücü ve depo ücreti 740 Hizmet
    /// Üretim Maliyeti'ne gider. Tamamı 770'te toplanınca brüt kâr yapay şişer ve taşeron
    /// (740) ile öz filo kârlılığı yapısal olarak yanlış karşılaştırılır.</para>
    /// </summary>
    private async Task PostAsync(
        IReadOnlyList<Payslip> slips, IReadOnlyList<Employee> employees,
        DateOnly periodEnd, CancellationToken ct)
    {
        var description = $"Bordro {periodEnd:MM.yyyy}";

        // Denge kontrolü kaydetmeden önce: eskiden SaveChanges'tan sonra çalışıyordu,
        // yani dengesiz kayıt zaten deftere yazılmış oluyordu ve istisna bunu geri almıyordu.
        var gross = slips.Sum(s => s.Gross);
        var employerShare = slips.Sum(s => s.SgkEmployer + s.UnemploymentEmployer);

        if (slips.Sum(s => s.NetPay + s.TaxesPayable + s.SocialSecurityPayable)
            != gross + employerShare)
            throw new InvalidOperationException(
                "Bordro kaydı dengesiz; kesinti toplamı brüt + işveren payına eşit değil.");

        var departments = employees.ToDictionary(e => e.Id, e => e.Department);

        var groups = slips
            .GroupBy(slip => PayrollCostAllocation.AccountFor(
                departments.GetValueOrDefault(slip.EmployeeId, Department.Administration)))
            .OrderBy(g => g.Key);

        foreach (var group in groups)
        {
            // Her maliyet hesabı için üç ayrı borç kalemi: net ücret, vergi, SGK.
            await Post(group.Key, ChartOfAccounts.EmployeePayables, group.Sum(s => s.NetPay));
            await Post(group.Key, ChartOfAccounts.TaxesPayable, group.Sum(s => s.TaxesPayable));
            await Post(group.Key, ChartOfAccounts.SocialSecurityPayable,
                group.Sum(s => s.SocialSecurityPayable));
        }

        foreach (var slip in slips) slip.MarkPosted();
        await db.SaveChangesAsync(ct);

        return;

        async Task Post(string debit, string credit, long amount)
        {
            if (amount <= 0) return;

            await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
                debit, credit, amount, description, JournalEntryType.General,
                periodEnd, "TRY", $"BRD-{periodEnd:yyyyMM}", null, SourceType), ct);
        }
    }
}
