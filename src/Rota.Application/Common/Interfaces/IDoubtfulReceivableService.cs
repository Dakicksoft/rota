using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

public sealed record DoubtfulResult(bool Success, string? Error = null)
{
    public static DoubtfulResult Ok { get; } = new(true);
    public static DoubtfulResult Fail(string error) => new(false, error);
}

/// <summary>
/// Şüpheli alacak (VUK 323).
///
/// <para><b>Neden gerekli:</b> yaşlandırma raporu 90+ günlük alacakları gösteriyordu ama
/// hiçbir muhasebe aksiyonuna bağlanmıyordu. Tahsili şüpheli hâle gelmiş alacak 120'de
/// duruyor, karşılık ayrılmıyor ve dönem kârı gerçekte olmayan bir alacakla şişiyor.
/// VUK 323 karşılık ayırmayı hem hak hem de doğru sunum olarak öngörür.</para>
///
/// <para>Süreç dört adım: alacağın 128'e taşınması, 129 karşılığının ayrılması, sonra ya
/// tahsilat (karşılık çözülür) ya da kayıttan düşme.</para>
/// </summary>
public interface IDoubtfulReceivableService
{
    /// <summary>
    /// Faturayı şüpheli alacağa taşır ve karşılık ayırır:
    /// <b>128 borç / 120 alacak</b> ve <b>654 borç / 129 alacak</b>.
    /// </summary>
    /// <param name="provisionAmount">
    /// Ayrılacak karşılık; verilmezse alacağın tamamı. Teminatlı kısım için karşılık
    /// ayrılmaz, o yüzden tutar ayarlanabilir.
    /// </param>
    Task<DoubtfulResult> MarkAsync(
        Guid invoiceId, string reason, long? provisionAmount = null, CancellationToken ct = default);

    /// <summary>
    /// Şüpheli alacak tahsil edildi: <b>129 borç / 644 alacak</b> (karşılık çözülür) ve
    /// tahsilat kasaya/bankaya <b>100/102 borç / 128 alacak</b>.
    /// </summary>
    Task<DoubtfulResult> RecoverAsync(
        Guid invoiceId, long amount, string cashAccountCode = ChartOfAccounts.Bank,
        CancellationToken ct = default);

    /// <summary>
    /// Alacağın tahsil edilemeyeceği kesinleşti: <b>129 borç / 128 alacak</b>. Karşılık
    /// zaten gider yazıldığı için kayıttan düşme yeni bir gider doğurmaz.
    /// </summary>
    Task<DoubtfulResult> WriteOffAsync(Guid invoiceId, CancellationToken ct = default);

    /// <summary>Şüpheli alacaklar — panelde ve karşılık raporunda gösterilir.</summary>
    Task<IReadOnlyList<LedgerInvoice>> ListAsync(CancellationToken ct = default);
}
