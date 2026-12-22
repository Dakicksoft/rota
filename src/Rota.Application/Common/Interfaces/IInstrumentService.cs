using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>İşlemin sonucu; başarısızsa gerekçesi.</summary>
public sealed record InstrumentResult(bool Success, string? Error = null)
{
    public static InstrumentResult Ok { get; } = new(true);
    public static InstrumentResult Fail(string error) => new(false, error);
}

/// <summary>
/// Çek/senet portföyü ve muhasebe kaydı.
///
/// <para><b>Neden servis:</b> her durum değişikliği bir yevmiye kaydı doğurur. Çeki tahsile
/// vermek 101'i hareket ettirmez ama tahsil etmek 102'ye aktarır, karşılıksız çıkması borcu
/// müşteriye geri yazar. Bu eşleştirmeyi ekranda tekrarlamak iki yerde iki farklı muhasebe
/// üretirdi.</para>
/// </summary>
public interface IInstrumentService
{
    /// <summary>
    /// Müşteriden çek/senet alır: 101 Alınan Çekler borçlanır, müşterinin 120 hesabı
    /// alacaklanır — yani cari borcu kapanır.
    /// </summary>
    Task<InstrumentResult> ReceiveAsync(Guid instrumentId, CancellationToken ct = default);

    /// <summary>Tedarikçiye çek verir: 320 borçlanır, 103 Verilen Çekler alacaklanır.</summary>
    Task<InstrumentResult> IssueAsync(Guid instrumentId, CancellationToken ct = default);

    /// <summary>Tahsile verir — muhasebe kaydı doğurmaz, evrak hâlâ bizim varlığımız.</summary>
    Task<InstrumentResult> SendToCollectionAsync(Guid instrumentId, string bank, CancellationToken ct = default);

    /// <summary>Tahsil eder: banka (ya da kasa) borçlanır, 101 alacaklanır.</summary>
    Task<InstrumentResult> CollectAsync(
        Guid instrumentId, string cashAccountCode = ChartOfAccounts.Bank, CancellationToken ct = default);

    /// <summary>
    /// Karşılıksız işaretler: alınan çekte borç müşteriye geri yazılır (120 borç / 101 alacak),
    /// verilen çekte borcumuz geri döner (103 borç / 320 alacak).
    /// </summary>
    Task<InstrumentResult> BounceAsync(Guid instrumentId, string reason, CancellationToken ct = default);

    /// <summary>Tedarikçiye ciro eder: 320 borçlanır, 101 alacaklanır.</summary>
    Task<InstrumentResult> EndorseAsync(Guid instrumentId, Guid vendorId, CancellationToken ct = default);

    /// <summary>Keşideciye iade eder: müşterinin borcu geri doğar.</summary>
    Task<InstrumentResult> ReturnToDrawerAsync(Guid instrumentId, CancellationToken ct = default);

    /// <summary>Kendi çekimiz ödendi: 103 borçlanır, banka alacaklanır.</summary>
    Task<InstrumentResult> PayAsync(
        Guid instrumentId, string cashAccountCode = ChartOfAccounts.Bank, CancellationToken ct = default);
}
