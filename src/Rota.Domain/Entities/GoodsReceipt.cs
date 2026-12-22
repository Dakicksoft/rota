using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Mal kabul belgesinin durumu.</summary>
public enum GoodsReceiptStatus
{
    /// <summary>Geçerli — stok girişi ve sipariş satırları bu belgeye dayanıyor.</summary>
    Posted = 0,

    /// <summary>İptal edildi; girişleri ters kayıtla geri alındı.</summary>
    Reversed = 1,
}

/// <summary>
/// Mal kabul belgesi — bir siparişe tek seferde giren malın kaydı.
///
/// <para><b>Neden ayrı varlık:</b> önceden mal kabul yalnızca sipariş satırındaki
/// "teslim alınan miktar" sayacını artırıyordu. O sayaçtan geriye gidilemez: hangi
/// kabulde ne girdiği, kim ne zaman girdiği ve hangi stok hareketinin hangi kabule ait
/// olduğu kayıtlı değildi. Yanlış kabul edilen mal ancak elle stok düzeltmesiyle
/// çıkarılabiliyordu ve sipariş satırı yanlış kalıyordu.</para>
///
/// <para>Belge, kabulün geri alınabilir olmasını sağlar: iptalde satır miktarları
/// düşülür, stok çıkışı yapılır ve muhasebe kaydı terslenir — üçü de aynı işlem
/// sınırında.</para>
/// </summary>
public sealed class GoodsReceipt : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Belge numarası (<c>MK-2026-0001</c>).</summary>
    public string Number { get; private set; } = null!;

    public Guid PurchaseOrderId { get; private set; }

    /// <summary>Malın girdiği depo — sipariş sonradan başka depoya çekilse de kabul burada kaldı.</summary>
    public Guid WarehouseId { get; private set; }

    public DateOnly ReceiptDate { get; private set; }

    public GoodsReceiptStatus Status { get; private set; } = GoodsReceiptStatus.Posted;

    /// <summary>Tedarikçinin irsaliye numarası — üçlü eşleştirmede aranan belge budur.</summary>
    public string? DeliveryNoteNumber { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>Bu kabulle deftere giren toplam stok değeri (kuruş).</summary>
    public long TotalValue { get; private set; }

    public DateTime? ReversedAt { get; private set; }
    public string? ReversalReason { get; private set; }

    private GoodsReceipt() { }

    public static GoodsReceipt Create(
        string number, Guid purchaseOrderId, Guid warehouseId, DateOnly receiptDate,
        string? deliveryNoteNumber = null, string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);

        return new GoodsReceipt
        {
            PublicId = PublicIdGenerator.New("receipt"),
            Number = number.Trim(),
            PurchaseOrderId = purchaseOrderId,
            WarehouseId = warehouseId,
            ReceiptDate = receiptDate,
            DeliveryNoteNumber = string.IsNullOrWhiteSpace(deliveryNoteNumber)
                ? null : deliveryNoteNumber.Trim(),
            Notes = notes?.Trim(),
        };
    }

    public void SetTotal(long totalValue) => TotalValue = totalValue;

    public bool CanReverse => Status == GoodsReceiptStatus.Posted;

    public void MarkReversed(string? reason, DateTime at)
    {
        if (Status == GoodsReceiptStatus.Reversed)
            throw new InvalidOperationException("Mal kabul zaten iptal edilmiş.");

        Status = GoodsReceiptStatus.Reversed;
        ReversalReason = string.IsNullOrWhiteSpace(reason) ? "Gerekçe belirtilmedi." : reason.Trim();
        ReversedAt = at;
    }

    public static string Label(GoodsReceiptStatus status) => status switch
    {
        GoodsReceiptStatus.Posted => "Geçerli",
        GoodsReceiptStatus.Reversed => "İptal edildi",
        _ => status.ToString(),
    };
}

/// <summary>
/// Mal kabul satırı. Sipariş satırına ve stok kartına bağlıdır; iptalde tam olarak bu
/// miktar geri alınır — "ne kadar girmişti" sorusunun tek doğru kaynağı.
/// </summary>
public sealed class GoodsReceiptLine : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid GoodsReceiptId { get; private set; }
    public Guid PurchaseOrderLineId { get; private set; }
    public Guid StockItemId { get; private set; }

    public string Description { get; private set; } = null!;

    /// <summary>Kabul edilen miktar (binde).</summary>
    public long Quantity { get; private set; }

    /// <summary>Kabul anındaki birim maliyet (kuruş) — sonradan değişen fiyat bu satırı etkilemez.</summary>
    public long UnitCost { get; private set; }

    public int Sequence { get; private set; }

    private GoodsReceiptLine() { }

    public static GoodsReceiptLine Create(
        Guid goodsReceiptId, Guid purchaseOrderLineId, Guid stockItemId,
        string description, long quantity, long unitCost, int sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        return new GoodsReceiptLine
        {
            GoodsReceiptId = goodsReceiptId,
            PurchaseOrderLineId = purchaseOrderLineId,
            StockItemId = stockItemId,
            Description = description.Trim(),
            Quantity = quantity,
            UnitCost = unitCost,
            Sequence = sequence,
        };
    }

    /// <summary>Satırın stok değeri (kuruş) — miktar bindede tutulduğu için 1000'e bölünür.</summary>
    public long Value => (long)Math.Round(Quantity / 1000m * UnitCost, MidpointRounding.AwayFromZero);
}
