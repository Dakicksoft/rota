using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;

// Ad alanı bilinçli olarak Housekeeping: 'Maintenance' araç bakımı varlığının adı,
// aynı adı ad alanı olarak kullanmak her iki tarafı da belirsizleştiriyor.
namespace Rota.Infrastructure.Housekeeping;

/// <summary>Gece turu ayarları (<c>NightlyMaintenance</c> yapılandırma bölümü).</summary>
public sealed class NightlyMaintenanceSettings
{
    public const string Key = "NightlyMaintenance";

    /// <summary>Turun çalışacağı yerel saat (0–23). Gece yarısından sonra, mesai öncesi.</summary>
    public int HourOfDay { get; set; } = 3;

    /// <summary>Turun tamamen kapatılması — bakım penceresi ya da sorun giderme için.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// TCMB kur çekimi. Açık: kur okuma, kamuya açık bir referans kaynağından tek yönlü
    /// veri alımıdır ve defter dövizli kayıt için kur bulamazsa işlemi durdurur — kurun
    /// eksik olması, çekimin kendisinden daha fazla soruna yol açar.
    /// </summary>
    public bool SyncExchangeRates { get; set; } = true;

    /// <summary>
    /// Önbellek bakiyelerinin defterle karşılaştırılması. Sapma bulunursa defter esas
    /// alınır ve kayıt log'lanır.
    /// </summary>
    public bool VerifyLedgerBalances { get; set; } = true;
}

/// <summary>
/// Günlük bakım turu. Her adım kendi <c>try</c> bloğunda: biri düşerse tur devam eder ve
/// gerekçe sonuca yazılır. Tek bir bozuk kayıt yüzünden bütün gece bakımının atlanması,
/// düzeltilen sorundan büyük olurdu.
/// </summary>
public sealed class NightlyMaintenanceService(
    IApplicationDbContext db,
    IInvoiceService invoices,
    IContractService contracts,
    IReconciliationService reconciliations,
    IExchangeRateService exchangeRates,
    IMaintenancePlanService maintenancePlans,
    IQuotationService quotations,
    IOptions<NightlyMaintenanceSettings> options,
    ILogger<NightlyMaintenanceService> logger) : INightlyMaintenanceService
{
    private readonly NightlyMaintenanceSettings _settings = options.Value;

    public async Task<NightlyRunResult> RunAsync(CancellationToken ct = default)
    {
        var failures = new List<string>();

        var overdue = await StepAsync("Vade işaretleme",
            () => invoices.MarkOverdueAsync(ct), failures);

        var (expired, renewed) = await StepAsync("Sözleşme dolumu",
            () => contracts.ProcessExpiriesAsync(ct), failures);

        var expiredRequests = await StepAsync("Mutabakat zaman aşımı",
            () => reconciliations.ExpireOverdueAsync(ct), failures);

        var repaired = _settings.VerifyLedgerBalances
            ? await StepAsync("Bakiye denetimi", () => VerifyBalancesAsync(ct), failures)
            : 0;

        var rates = _settings.SyncExchangeRates
            ? await StepAsync("TCMB kuru", async () =>
                (await exchangeRates.SyncFromTcmbAsync(ct: ct)).Imported, failures)
            : 0;

        // Yaklaşan bakım yalnızca sayılıyor: bakım iş emri açmak muhasebeleşen bir işlem
        // değil ama filo sorumlusunun görmesi gereken bir sayı.
        var dueMaintenance = await StepAsync("Bakım planı",
            async () => (await maintenancePlans.DueAsync(ct)).Count, failures);

        // Süresiz açık kalan teklif, aylar sonra bugünkü maliyetle bağlanmak demektir.
        var expiredQuotations = await StepAsync("Teklif süresi",
            () => quotations.ExpireOverdueAsync(ct), failures);

        var result = new NightlyRunResult(
            overdue, expired, renewed, expiredRequests, repaired, rates, failures,
            dueMaintenance, expiredQuotations);

        if (result.HasWork || failures.Count > 0)
            logger.LogInformation(
                "Gece turu: {Overdue} vade, {Expired} dolan sözleşme, {Renewed} uzayan, "
                + "{Requests} mutabakat zaman aşımı, {Repaired} bakiye düzeltmesi, "
                + "{Rates} kur, {Maintenance} yaklaşan bakım, {Failures} hata",
                overdue, expired, renewed, expiredRequests, repaired, rates,
                dueMaintenance, failures.Count);

        return result;
    }

    /// <summary>
    /// Önbelleklenmiş hesap bakiyelerini yevmiyeyle karşılaştırır ve sapmayı düzeltir.
    ///
    /// <para>Bakiye türetilmiş bir değerdir; tek doğru kaynak yevmiye kayıtlarıdır.
    /// Sapma iyimser kilit öncesinde oluşmuş olabilir ya da elle veri müdahalesinden
    /// gelebilir. Sessizce düzeltmek yerine log'lanıyor: sapmanın kendisi bir
    /// belirtidir, kaybolmaması gerekir.</para>
    /// </summary>
    private async Task<int> VerifyBalancesAsync(CancellationToken ct)
    {
        var accounts = await db.LedgerAccounts.ToListAsync(ct);
        if (accounts.Count == 0) return 0;

        var totals = await db.LedgerJournals.AsNoTracking()
            .Select(j => new { j.DebitAccountId, j.CreditAccountId, j.BaseAmount })
            .ToListAsync(ct);

        var debits = totals.GroupBy(t => t.DebitAccountId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseAmount));

        var credits = totals.GroupBy(t => t.CreditAccountId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.BaseAmount));

        var repaired = 0;

        foreach (var account in accounts)
        {
            var debit = debits.GetValueOrDefault(account.Id);
            var credit = credits.GetValueOrDefault(account.Id);

            var expected = LedgerAccount.IsDebitNormal(account.Type)
                ? debit - credit
                : credit - debit;

            if (expected == account.Balance) continue;

            logger.LogWarning(
                "Bakiye sapması: {Code} önbellekte {Cached}, defterde {Ledger}; defter esas alındı.",
                account.Code, account.Balance, expected);

            account.SetBalance(expected);
            repaired++;
        }

        if (repaired > 0) await db.SaveChangesAsync(ct);
        return repaired;
    }

    private async Task<T> StepAsync<T>(string name, Func<Task<T>> step, List<string> failures)
    {
        try
        {
            return await step();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Gece turu adımı başarısız: {Step}", name);
            failures.Add($"{name}: {ex.Message}");
            return default!;
        }
    }
}
