using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Otomatik ücret hesaplamasının sonucu.</summary>
public sealed record ChargeCalculationResult(
    int Created, int Updated, long TotalAmount, IReadOnlyList<string> Notes);

/// <summary>
/// Ek hizmet ücretleri ve yakıt farkı.
///
/// <para>Bekleme ücreti burada hesaplanır çünkü fiili varış/ayrılış damgaları, tarife eşleşmesi
/// ve mükerrer kalem denetimi üç ayrı tabloya bakmayı gerektirir — saf
/// <c>PricingEngine</c>'in işi değil.</para>
/// </summary>
public interface IChargeService
{
    /// <summary>
    /// Siparişin duraklarındaki fiili bekleme sürelerinden ücret kalemleri üretir.
    /// Daha önce üretilmiş otomatik kalemler <b>güncellenir</b>, mükerrer eklenmez; operatörün
    /// elle dokunduğu kalemlere karışılmaz.
    /// </summary>
    Task<ChargeCalculationResult> RecalculateDetentionAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>Siparişe elle ek hizmet ücreti ekler; tarife varsa tutarı ondan hesaplar.</summary>
    Task<Guid?> AddChargeAsync(
        Guid orderId, AccessorialType type, decimal quantity, long? unitPriceOverride = null,
        string? description = null, ChargeParty party = ChargeParty.Customer,
        Guid? waypointId = null, string? notes = null, CancellationToken ct = default);

    /// <summary>
    /// Siparişe uygulanacak yakıt farkı yüzdesini bulur: müşteriye özel tarife varsa onu,
    /// yoksa şirketin genel tarifesini kullanır. Tarife yoksa sıfır.
    /// </summary>
    Task<decimal> ResolveFuelSurchargePercentAsync(Guid? customerId, CancellationToken ct = default);
}
