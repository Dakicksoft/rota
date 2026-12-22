using Rota.Domain.Entities;
using Rota.Domain.Inventory;

namespace Rota.Application.Common.Interfaces;

/// <summary>İşlemin sonucu; başarısızsa gerekçesi.</summary>
public sealed record StockResult(bool Success, string? Error = null)
{
    public static StockResult Ok { get; } = new(true);
    public static StockResult Fail(string error) => new(false, error);
}

/// <summary>Bir kalemin depo bazında dağılımı.</summary>
public sealed record StockOnHand(
    Guid StockItemId, string Code, string Name, string Unit, long TotalQuantity,
    long UnitCost, long TotalValue, bool NeedsReorder,
    IReadOnlyList<(Guid WarehouseId, string WarehouseCode, long Quantity)> ByWarehouse,
    // Düzenleme formu mevcut eşiği geri göndermek zorunda: gönderilmezse güncelleme
    // onu null'a çeker ve kritik seviye uyarısı sessizce kapanırdı.
    long? ReorderLevel = null, bool IsActive = true);

/// <summary>
/// Depo ve stok.
///
/// <para><b>Neden servis:</b> ortalama maliyet hareketlerin sırasına bağlıdır. Giriş
/// birim maliyeti yeniden hesaplar, çıkış o anki ortalamadan düşer. Bu sırayı çağrı
/// yerine bırakmak, aynı malzemenin iki farklı maliyetle giderleşmesine yol açardı.</para>
/// </summary>
public interface IInventoryService
{
    Task<Warehouse> CreateWarehouseAsync(
        string code, string name, Guid? parentId = null, Guid? placeId = null,
        CancellationToken ct = default);

    Task<StockItem> CreateItemAsync(
        string code, string name, StockCategory category, string unit = "adet",
        long? reorderLevel = null, Guid? preferredVendorId = null, string? barcode = null,
        CancellationToken ct = default);

    /// <summary>
    /// Depoya giriş yapar; ortalama maliyet yeniden hesaplanır ve stok hesabı borçlanır.
    /// </summary>
    Task<StockResult> ReceiveAsync(
        Guid stockItemId, Guid warehouseId, long quantity, long unitCost,
        StockMovementType type = StockMovementType.Purchase, DateOnly? date = null,
        Guid? sourceId = null, string? sourceType = null, string? reference = null,
        CancellationToken ct = default);

    /// <summary>
    /// Mal kabul iptali: malı depodan çıkarır ve <b>giderleştirmez</b> — stok hesabının
    /// karşısına satıcı hesabı yazılır, yani iktisap kaydı terslenir.
    ///
    /// <para>Çıkış o anki ortalama maliyetten yapılır, kabuldeki fiyattan değil:
    /// ağırlıklı ortalamada karışan maliyet ayrıştırılamaz. Aradaki fark stok
    /// değerinde kalır ve sonraki çıkışlara yayılır.</para>
    /// </summary>
    Task<StockResult> ReverseReceiptAsync(
        Guid stockItemId, Guid warehouseId, long quantity, DateOnly? date = null,
        Guid? sourceId = null, string? sourceType = null, string? reference = null,
        CancellationToken ct = default);

    /// <summary>
    /// Depodan çıkış yapar; maliyet o anki ortalamadan hesaplanır ve giderleşir.
    /// </summary>
    Task<StockResult> IssueAsync(
        Guid stockItemId, Guid warehouseId, long quantity,
        StockMovementType type = StockMovementType.Issue, DateOnly? date = null,
        Guid? sourceId = null, string? sourceType = null, string? reference = null,
        CancellationToken ct = default);

    /// <summary>
    /// Depolar arası transfer. Toplam stok ve değer değişmez, yalnızca yer değiştirir —
    /// bu yüzden muhasebe kaydı doğurmaz.
    /// </summary>
    Task<StockResult> TransferAsync(
        Guid stockItemId, Guid fromWarehouseId, Guid toWarehouseId, long quantity,
        DateOnly? date = null, CancellationToken ct = default);

    /// <summary>
    /// Sayım sonucunu işler: fark artıysa fazlalık girer, eksiyse fire giderleşir.
    /// </summary>
    Task<StockResult> CountAsync(
        Guid stockItemId, Guid warehouseId, long countedQuantity, DateOnly? date = null,
        string? notes = null, CancellationToken ct = default);

    /// <summary>Mevcut stok — depo dağılımıyla.</summary>
    Task<IReadOnlyList<StockOnHand>> OnHandAsync(
        Guid? warehouseId = null, bool reorderOnly = false, CancellationToken ct = default);

    /// <summary>Bir kalemin hareket geçmişi.</summary>
    Task<IReadOnlyList<StockMovement>> MovementsAsync(
        Guid stockItemId, DateOnly? from = null, DateOnly? to = null, CancellationToken ct = default);
}
