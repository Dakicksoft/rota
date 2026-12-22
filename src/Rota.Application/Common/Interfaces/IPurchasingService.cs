using Rota.Domain.Entities;
using Rota.Domain.Inventory;

namespace Rota.Application.Common.Interfaces;

/// <summary>İşlemin sonucu; başarısızsa gerekçesi.</summary>
public sealed record PurchaseResult(bool Success, string? Error = null, Guid? ReceiptId = null)
{
    public static PurchaseResult Ok { get; } = new(true);
    public static PurchaseResult Fail(string error) => new(false, error);
    public static PurchaseResult Received(Guid receiptId) => new(true, ReceiptId: receiptId);
}

/// <summary>Sipariş kalemi girdisi.</summary>
public sealed record PurchaseLineInput(
    Guid StockItemId, string Description, long Quantity, long UnitPrice, decimal TaxRate = 0.20m);

/// <summary>Mal kabul satırı.</summary>
public sealed record ReceiptLineInput(Guid LineId, long Quantity);

/// <summary>
/// Satın alma.
///
/// <para><b>Neden servis:</b> mal kabul iki şeyi birden yapar — sipariş kalemini kapatır
/// ve depoya giriş işler. İkisi ayrı yerlerde yapılırsa sipariş kapanır ama stok girmez
/// (ya da tersi) ve fark aylar sonra sayımda ortaya çıkar.</para>
/// </summary>
public interface IPurchasingService
{
    Task<PurchaseOrder> CreateAsync(
        Guid vendorId, Guid warehouseId, IReadOnlyList<PurchaseLineInput> lines,
        DateOnly? orderDate = null, DateOnly? expectedOn = null, string? notes = null,
        CancellationToken ct = default);

    Task<PurchaseResult> SubmitAsync(Guid orderId, CancellationToken ct = default);
    Task<PurchaseResult> ApproveAsync(Guid orderId, CancellationToken ct = default);
    Task<PurchaseResult> CancelAsync(Guid orderId, string reason, CancellationToken ct = default);

    /// <summary>
    /// Mal kabul: mal kabul belgesi kesilir, sipariş kalemleri kapanır ve depoya giriş
    /// işlenir. Üçü tek işlem sınırındadır — bir adım düşerse hiçbiri kalıcı olmaz,
    /// yoksa sipariş kapanıp stok girmeyebilir.
    /// </summary>
    /// <returns>Başarılıysa kesilen mal kabul belgesinin kimliği <see cref="PurchaseResult.ReceiptId"/>'de döner.</returns>
    Task<PurchaseResult> ReceiveAsync(
        Guid orderId, IReadOnlyList<ReceiptLineInput> lines, DateOnly? date = null,
        string? deliveryNoteNumber = null, CancellationToken ct = default);

    /// <summary>
    /// Mal kabulü iptal eder: stok çıkışı yapılır, sipariş satırlarındaki teslim alınan
    /// miktar düşülür ve muhasebe kaydı terslenir. Yanlış kabul edilen malın tek
    /// düzgün çıkış yolu budur; elle stok düzeltmesi sipariş satırını yanlış bırakır.
    /// </summary>
    Task<PurchaseResult> ReverseReceiptAsync(
        Guid receiptId, string reason, CancellationToken ct = default);

    /// <summary>Bir siparişin mal kabul belgeleri, satırlarıyla.</summary>
    Task<IReadOnlyList<(GoodsReceipt Receipt, IReadOnlyList<GoodsReceiptLine> Lines)>>
        ReceiptsAsync(Guid orderId, CancellationToken ct = default);

    /// <summary>Faturayı siparişle ve mal kabulle karşılaştırır; kayıt değiştirmez.</summary>
    Task<MatchResultDetail?> MatchAsync(
        Guid orderId, long invoicedTotal, decimal? tolerancePermille = null,
        CancellationToken ct = default);

    /// <summary>
    /// Faturayı siparişe bağlar. Eşleşme tolerans dışındaysa reddedilir — ödeme durur.
    /// </summary>
    Task<PurchaseResult> AttachInvoiceAsync(
        Guid orderId, string invoiceNumber, long invoicedTotal,
        decimal? tolerancePermille = null, CancellationToken ct = default);

    /// <summary>Siparişler ve kalemleri.</summary>
    Task<IReadOnlyList<(PurchaseOrder Order, IReadOnlyList<PurchaseOrderLine> Lines)>> ListAsync(
        PurchaseOrderStatus? status = null, CancellationToken ct = default);

    /// <summary>
    /// Kritik seviyenin altındaki kalemler için sipariş önerisi — varsayılan tedarikçiye
    /// göre gruplanmış.
    /// </summary>
    Task<IReadOnlyList<(Guid VendorId, string VendorName, IReadOnlyList<StockOnHand> Items)>>
        ReorderSuggestionsAsync(CancellationToken ct = default);
}
