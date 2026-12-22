namespace Rota.Application.Common.Interfaces;

/// <summary>Gece turunun sonucu — hangi işin ne kadar kayda dokunduğu.</summary>
/// <param name="OverdueInvoices">Vadesi geçmiş olarak işaretlenen fatura sayısı.</param>
/// <param name="ExpiredContracts">Süresi dolan sözleşmeler.</param>
/// <param name="RenewedContracts">Kendiliğinden uzayan sözleşmeler.</param>
/// <param name="ExpiredReconciliations">Zaman aşımına uğrayan mutabakat talepleri.</param>
/// <param name="RepairedBalances">Deftere göre düzeltilen önbellek bakiyesi sayısı.</param>
/// <param name="ImportedRates">TCMB'den çekilen kur sayısı; kapalıysa 0.</param>
/// <param name="DueMaintenance">Vadesi gelen ya da yaklaşan bakım sayısı.</param>
/// <param name="ExpiredQuotations">Geçerliliği cevapsız dolan teklifler.</param>
/// <param name="Failures">Düşen adımların gerekçeleri; tur yine de devam eder.</param>
public sealed record NightlyRunResult(
    int OverdueInvoices, int ExpiredContracts, int RenewedContracts,
    int ExpiredReconciliations, int RepairedBalances, int ImportedRates,
    IReadOnlyList<string> Failures, int DueMaintenance = 0, int ExpiredQuotations = 0)
{
    public bool HasWork => OverdueInvoices + ExpiredContracts + RenewedContracts
        + ExpiredReconciliations + RepairedBalances + ImportedRates
        + DueMaintenance + ExpiredQuotations > 0;

    public static NightlyRunResult Empty { get; } = new(0, 0, 0, 0, 0, 0, []);
}

/// <summary>
/// Günlük bakım turu.
///
/// <para><b>Neden gerekli:</b> "faturanın vadesi geçti", "sözleşme doldu", "mutabakat
/// cevaplanmadı" gibi durumlar <i>kimse bir şey yapmadığı için</i> doğar. Olay tabanlı
/// tetikleme bunları yakalayamaz; kod bu geçişleri yapmayı biliyordu ama hiçbir yerden
/// çağrılmıyordu. Fatura hiçbir zaman kendiliğinden "vadesi geçti"ye düşmediği için
/// kredi riski ve vade farkı hesaplarının girdisi eksik kalıyordu.</para>
///
/// <para>Adımlar birbirinden bağımsız çalışır: biri düşerse tur durmaz, gerekçe
/// sonuca yazılır. Tek bir bozuk kayıt yüzünden bütün gece bakımının atlanması,
/// düzeltilen sorundan büyük olurdu.</para>
/// </summary>
public interface INightlyMaintenanceService
{
    Task<NightlyRunResult> RunAsync(CancellationToken ct = default);
}
