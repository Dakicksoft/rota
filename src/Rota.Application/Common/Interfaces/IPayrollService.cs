using Rota.Domain.Entities;
using Rota.Domain.People;

namespace Rota.Application.Common.Interfaces;

/// <summary>Bir dönemin bordro çalıştırma sonucu.</summary>
/// <summary>Bordronun bir maliyet hesabına düşen payı.</summary>
/// <param name="AccountCode">Tekdüzen hesap kodu (740 / 760 / 770).</param>
/// <param name="Cost">İşverene toplam maliyet (brüt + işveren payı), kuruş.</param>
public sealed record PayrollCostLine(
    string AccountCode, string AccountLabel, int Headcount, long Cost);

public sealed record PayrollRunResult(
    int Year, int Month, int Processed, long TotalGross, long TotalNet, long TotalEmployerCost,
    IReadOnlyList<string> Skipped, IReadOnlyList<PayrollCostLine>? CostBreakdown = null)
{
    /// <summary>
    /// Hizmet üretimine giden pay (740). Brüt kârın doğru okunabilmesi için ayrı gösterilir:
    /// sürücü ücreti genel yönetim giderinde saklanırsa hizmet maliyeti eksik görünür.
    /// </summary>
    public long DirectCost => CostBreakdown?
        .Where(l => l.AccountCode == "740").Sum(l => l.Cost) ?? 0;

    public static PayrollRunResult Empty(int year, int month) => new(year, month, 0, 0, 0, 0, []);
}

/// <summary>
/// Bordro.
///
/// <para><b>Parametreler koddan değil kullanıcıdan gelir:</b> SGK oranları, vergi
/// dilimleri ve asgari ücret her yıl değişir. Kodda sabitlenirlerse bordro sessizce
/// yanlış hesaplar ve hata ancak SGK bildiriminde ortaya çıkar.</para>
/// </summary>
public interface IPayrollService
{
    /// <summary>Bir yılın parametreleri; tanımlı değilse null.</summary>
    Task<PayrollParameters?> ParametersAsync(int year, CancellationToken ct = default);

    /// <summary>Yılın parametrelerini ve dilimlerini kaydeder ya da günceller.</summary>
    Task<PayrollParameterSet> SaveParametersAsync(
        int year, long minimumWageGross, decimal sgkEmployeeRate,
        decimal unemploymentEmployeeRate, decimal sgkEmployerRate,
        decimal unemploymentEmployerRate, decimal stampDutyRate,
        IReadOnlyList<TaxBracket> brackets, decimal sgkCeilingMultiplier = 7.5m,
        bool applyMinimumWageExemption = true, CancellationToken ct = default);

    /// <summary>
    /// Dönemin bordrosunu üretir. Kümülatif matrah aynı yılın önceki bordrolarından
    /// devralınır; aynı dönem iki kez çalıştırılırsa mevcut bordrolar atlanır.
    /// </summary>
    /// <param name="post">
    /// <c>false</c> ise yalnızca hesaplar — muhasebeye yazmadan önce görmek için.
    /// </param>
    Task<PayrollRunResult> RunAsync(
        int year, int month, bool post = false, CancellationToken ct = default);

    /// <summary>Bir dönemin bordroları.</summary>
    Task<IReadOnlyList<Payslip>> ListAsync(int year, int month, CancellationToken ct = default);

    /// <summary>Tek bir personelin bordrosunu önizler; kayıt yazmaz.</summary>
    Task<PayrollResult?> PreviewAsync(
        Guid employeeId, int year, int month, CancellationToken ct = default);
}
