using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Satın alma siparişinin durumu.</summary>
public enum PurchaseOrderStatus
{
    /// <summary>Talep hazırlanıyor.</summary>
    Draft = 0,

    /// <summary>Onaya gönderildi.</summary>
    Submitted = 1,

    /// <summary>Onaylandı, tedarikçiye verilebilir.</summary>
    Approved = 2,

    /// <summary>Kısmen teslim alındı.</summary>
    PartiallyReceived = 3,

    /// <summary>Tamamı teslim alındı.</summary>
    Received = 4,

    /// <summary>Faturası eşleşti ve kapandı.</summary>
    Closed = 5,

    /// <summary>Reddedildi ya da iptal edildi.</summary>
    Cancelled = 6,
}

/// <summary>Üçlü eşleştirmenin sonucu.</summary>
public enum MatchOutcome
{
    /// <summary>Sipariş, mal kabul ve fatura tutuyor.</summary>
    Matched = 0,

    /// <summary>Fark tolerans içinde — onaya sunulabilir.</summary>
    WithinTolerance = 1,

    /// <summary>Fark tolerans dışında — ödeme durur.</summary>
    Mismatch = 2,
}

/// <summary>
/// Satın alma siparişi.
///
/// <para><b>Neden gerekli:</b> tedarikçi faturası geldiğinde "bu neyin faturası, sipariş
/// verilmiş miydi, mal geldi mi" sorusunun cevabı yoktu. Sipariş kaydı olmadan fazla
/// fiyatlı ya da hiç teslim alınmamış fatura fark edilmeden ödenir.</para>
/// </summary>
public sealed class PurchaseOrder : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Sipariş numarası (<c>SAS-2026-0001</c>).</summary>
    public string Number { get; private set; } = null!;

    public Guid VendorId { get; private set; }
    public string VendorName { get; private set; } = null!;

    /// <summary>Malın teslim edileceği depo.</summary>
    public Guid WarehouseId { get; private set; }

    public DateOnly OrderDate { get; private set; }
    public DateOnly? ExpectedOn { get; private set; }

    public PurchaseOrderStatus Status { get; private set; } = PurchaseOrderStatus.Draft;

    /// <summary>KDV hariç toplam (kuruş).</summary>
    public long Subtotal { get; private set; }

    /// <summary>KDV toplamı (kuruş).</summary>
    public long TaxTotal { get; private set; }

    /// <summary>Genel toplam (kuruş).</summary>
    public long Total { get; private set; }

    public string Currency { get; private set; } = "TRY";

    /// <summary>Eşleşen tedarikçi faturası — <see cref="ExpenseClaim"/> ya da harici belge.</summary>
    public string? InvoiceNumber { get; private set; }
    public long? InvoicedTotal { get; private set; }
    public DateTime? MatchedAt { get; private set; }

    public string? Notes { get; private set; }
    public string? RejectionReason { get; private set; }

    private PurchaseOrder() { }

    public static PurchaseOrder Create(
        string number, Guid vendorId, string vendorName, Guid warehouseId, DateOnly orderDate,
        DateOnly? expectedOn = null, string currency = "TRY", string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(vendorName);

        if (expectedOn is { } expected && expected < orderDate)
            throw new ArgumentException(
                "Beklenen teslim tarihi sipariş tarihinden önce olamaz.", nameof(expectedOn));

        return new PurchaseOrder
        {
            PublicId = PublicIdGenerator.New("po"),
            Number = number.Trim(),
            VendorId = vendorId,
            VendorName = vendorName.Trim(),
            WarehouseId = warehouseId,
            OrderDate = orderDate,
            ExpectedOn = expectedOn,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            Notes = notes?.Trim(),
        };
    }

    /// <summary>Kalemlerden toplamları yeniden hesaplar.</summary>
    public void Recalculate(IEnumerable<PurchaseOrderLine> lines)
    {
        var list = lines.ToList();

        Subtotal = list.Sum(l => l.LineTotal);
        TaxTotal = list.Sum(l => l.TaxAmount);
        Total = Subtotal + TaxTotal;
    }

    /// <summary>Onaya gitmemiş sipariş değiştirilebilir.</summary>
    public bool CanEdit => Status is PurchaseOrderStatus.Draft;

    public bool Submit()
    {
        if (Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.Cancelled)) return false;
        if (Total <= 0) return false;

        Status = PurchaseOrderStatus.Submitted;
        RejectionReason = null;
        return true;
    }

    public bool Approve()
    {
        if (Status != PurchaseOrderStatus.Submitted) return false;

        Status = PurchaseOrderStatus.Approved;
        return true;
    }

    public bool Cancel(string reason)
    {
        // Mal girmişse iptal edilemez: stok hareketi geri alınamaz, iade gerekir.
        if (Status is PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received
            or PurchaseOrderStatus.Closed) return false;

        Status = PurchaseOrderStatus.Cancelled;
        RejectionReason = string.IsNullOrWhiteSpace(reason) ? "Gerekçe belirtilmedi." : reason.Trim();
        return true;
    }

    /// <summary>Mal kabul sonrası durumu günceller.</summary>
    /// <summary>
    /// Teslim durumunu satırlara göre günceller. Tüm kabuller iptal edilirse sipariş
    /// onaylı hâline döner — "kısmen teslim alındı" görünen ama hiç malı olmayan bir
    /// sipariş iptal edilemez hâle gelirdi.
    /// </summary>
    public void UpdateReceiptStatus(bool fullyReceived, bool anyReceived = true)
    {
        if (Status is PurchaseOrderStatus.Closed or PurchaseOrderStatus.Cancelled) return;

        Status = fullyReceived ? PurchaseOrderStatus.Received
            : anyReceived ? PurchaseOrderStatus.PartiallyReceived
            : PurchaseOrderStatus.Approved;
    }

    /// <summary>Faturayı siparişe bağlar ve kapatır.</summary>
    public bool AttachInvoice(string invoiceNumber, long invoicedTotal, DateTime at)
    {
        if (Status is not (PurchaseOrderStatus.Received or PurchaseOrderStatus.PartiallyReceived))
            return false;

        InvoiceNumber = invoiceNumber.Trim();
        InvoicedTotal = invoicedTotal;
        MatchedAt = at;
        Status = PurchaseOrderStatus.Closed;
        return true;
    }

    public bool IsOpen => Status is PurchaseOrderStatus.Approved
        or PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Submitted;

    public static string Label(PurchaseOrderStatus status) => status switch
    {
        PurchaseOrderStatus.Draft => "Taslak",
        PurchaseOrderStatus.Submitted => "Onay bekliyor",
        PurchaseOrderStatus.Approved => "Onaylandı",
        PurchaseOrderStatus.PartiallyReceived => "Kısmen teslim alındı",
        PurchaseOrderStatus.Received => "Teslim alındı",
        PurchaseOrderStatus.Closed => "Kapandı",
        PurchaseOrderStatus.Cancelled => "İptal",
        _ => status.ToString(),
    };

    public static string Label(MatchOutcome outcome) => outcome switch
    {
        MatchOutcome.Matched => "Eşleşti",
        MatchOutcome.WithinTolerance => "Tolerans içinde",
        MatchOutcome.Mismatch => "Uyuşmuyor",
        _ => outcome.ToString(),
    };
}

/// <summary>
/// Sipariş kalemi. Sipariş edilen ve teslim alınan miktar ayrı tutulur: kısmi teslim
/// yaygındır ve kalan miktar bilinmeden ikinci parti beklenemez.
/// </summary>
public sealed class PurchaseOrderLine : BaseAuditableEntity, ICompanyScoped, IVersioned
{
    /// <summary>
    /// İyimser kilit sürümü. Kaydetme sırasında interceptor artırır; iki eşzamanlı
    /// güncellemeden ikincisi <c>DbUpdateConcurrencyException</c> alır ve sessizce
    /// üzerine yazamaz.
    /// </summary>
    public int Version { get; set; }

    public Guid CompanyId { get; set; }
    public Guid PurchaseOrderId { get; private set; }
    public int Sequence { get; private set; }

    public Guid StockItemId { get; private set; }
    public string Description { get; private set; } = null!;

    /// <summary>Sipariş edilen miktar (binde).</summary>
    public long OrderedQuantity { get; private set; }

    /// <summary>Teslim alınan miktar (binde).</summary>
    public long ReceivedQuantity { get; private set; }

    /// <summary>Birim fiyat (kuruş), KDV hariç.</summary>
    public long UnitPrice { get; private set; }

    public decimal TaxRate { get; private set; }

    private PurchaseOrderLine() { }

    public static PurchaseOrderLine Create(
        Guid purchaseOrderId, Guid stockItemId, string description, long orderedQuantity,
        long unitPrice, decimal taxRate = 0.20m, int sequence = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(orderedQuantity);
        ArgumentOutOfRangeException.ThrowIfNegative(unitPrice);
        ArgumentOutOfRangeException.ThrowIfNegative(taxRate);

        return new PurchaseOrderLine
        {
            PurchaseOrderId = purchaseOrderId,
            StockItemId = stockItemId,
            Description = description.Trim(),
            OrderedQuantity = orderedQuantity,
            UnitPrice = unitPrice,
            TaxRate = taxRate,
            Sequence = sequence,
        };
    }

    /// <summary>KDV hariç satır tutarı (kuruş).</summary>
    public long LineTotal => (long)Math.Round(
        OrderedQuantity / 1000m * UnitPrice, MidpointRounding.AwayFromZero);

    public long TaxAmount => (long)Math.Round(LineTotal * TaxRate, MidpointRounding.AwayFromZero);

    /// <summary>Henüz teslim alınmamış miktar (binde).</summary>
    public long OutstandingQuantity => Math.Max(0, OrderedQuantity - ReceivedQuantity);

    public bool IsFullyReceived => ReceivedQuantity >= OrderedQuantity;

    /// <summary>
    /// Teslim alınan miktarı işler. Sipariş edilenden fazlası kabul edilmez — fazla
    /// teslim ayrı bir siparişle karşılanmalı, yoksa fatura eşleşmesi tutmaz.
    /// </summary>
    public bool Receive(long quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        if (quantity > OutstandingQuantity) return false;

        ReceivedQuantity += quantity;
        return true;
    }

    /// <summary>
    /// Kabul edilmiş miktarı geri alır (mal kabul iptali). Girmemiş maldan fazlası
    /// geri alınamaz; aksi hâlde teslim alınan miktar negatife düşer ve üçlü
    /// eşleştirme anlamını yitirir.
    /// </summary>
    public bool Unreceive(long quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        if (quantity > ReceivedQuantity) return false;

        ReceivedQuantity -= quantity;
        return true;
    }
}
