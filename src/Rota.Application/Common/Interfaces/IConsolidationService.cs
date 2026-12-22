using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Sefere sipariş ekleme sonucu. Başarısızlıkta <see cref="Error"/> kullanıcıya gösterilir.</summary>
public sealed record ConsolidationResult(
    bool Succeeded, string? Error = null, Guid? ManifestOrderId = null,
    double TotalWeightKg = 0, double CapacityUsedPercent = 0, IReadOnlyList<string>? Warnings = null)
{
    public static ConsolidationResult Fail(string error) => new(false, error);
}

/// <summary>Maliyet paylaştırma sonucu — hangi siparişe ne düştü.</summary>
public sealed record AllocationSummary(
    long TotalCost, CostAllocationBasis Basis, IReadOnlyList<AllocationLine> Lines);

public sealed record AllocationLine(
    Guid OrderId, string OrderPublicId, double BasisValue, long Amount, decimal Percent, bool IsInvoiced);

/// <summary>
/// Parsiyel (LTL) konsolidasyon: birden çok siparişi tek sefere toplama ve sefer maliyetini
/// aralarında paylaştırma.
///
/// <para>Ölçüler (ağırlık, hacim, desi) sipariş sefere eklenirken kolilerden hesaplanıp
/// <see cref="ManifestOrder"/>'da dondurulur — koli sonradan düzenlense bile maliyet dağılımı
/// kaymaz.</para>
/// </summary>
public interface IConsolidationService
{
    /// <summary>
    /// Siparişi sefere ekler. Aracın azami yükünü aşıyorsa uyarı döner ama <b>engellemez</b> —
    /// kapasite verisi çoğu zaman eksiktir ve operasyonu durdurmak yanlış olur; karar
    /// operatörün.
    /// </summary>
    /// <param name="createStops">
    /// Siparişin alım/teslim durakları da sefere eklensin mi. Varsayılan true — ticari bağ ile
    /// operasyonel rota birlikte yürür. Durakları zaten kendisi yazan çağıranlar (optimizer
    /// commit'i, elle sefer oluşturma) false geçer.
    /// </param>
    Task<ConsolidationResult> AddOrderAsync(
        Guid manifestId, Guid orderId, bool createStops = true, CancellationToken ct = default);

    /// <summary>Siparişi seferden çıkarır; bekleyen durakları da silinir ve rota yeniden numaralanır.</summary>
    Task<bool> RemoveOrderAsync(Guid manifestId, Guid orderId, CancellationToken ct = default);

    /// <summary>
    /// Optimizer commit'i / elle sefer oluşturma için toplu ticari bağ: verilen siparişlerin
    /// ölçülerini toplu sorgularla hesaplar, <see cref="ManifestOrder"/> satırlarını bellekte
    /// kurar ve sefer toplamlarını yazar. <b>SaveChanges çağırmaz</b> — çağıranın tek kayıt
    /// turuyla atomik kalması için. Kapasite/ekipman uyarılarını döndürür.
    /// </summary>
    Task<IReadOnlyList<string>> LinkOrdersForCommitAsync(
        Manifest manifest, IReadOnlyList<Guid> orderIds, CancellationToken ct = default);

    /// <summary>Sefer maliyetini geçerli ölçüye göre siparişlere paylaştırır ve kaydeder.</summary>
    Task<AllocationSummary?> AllocateCostAsync(Guid manifestId, CancellationToken ct = default);

    /// <summary>Paylaştırmayı hesaplar ama kaydetmez — operatöre önizleme göstermek için.</summary>
    Task<AllocationSummary?> PreviewAllocationAsync(
        Guid manifestId, long? costOverride = null, CostAllocationBasis? basisOverride = null,
        CancellationToken ct = default);
}
