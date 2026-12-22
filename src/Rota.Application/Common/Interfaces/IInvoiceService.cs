using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>
/// KDV tevkifatı girdisi. Oran kesir olarak taşınır (2/10); ondalığa çevirmek yuvarlama
/// farkı doğurur ve bu fark beyannamede kuruş uyuşmazlığı olarak geri gelir.
/// </summary>
public sealed record VatWithholdingInput(string? Code, int Numerator, int Denominator)
{
    /// <summary>Tevkifatsız — açıkça "uygulama" demek için.</summary>
    public static VatWithholdingInput None { get; } = new(null, 0, 0);
}

/// <summary>Fatura kalemi girdisi — tutarlar kuruş, KDV oranı yüzde.</summary>
public sealed record InvoiceLineInput(
    string Description, long UnitPrice, decimal Quantity = 1,
    decimal TaxRate = VatRates.Standard, long Discount = 0, string? Unit = null);

/// <summary>
/// Fatura yaşam döngüsü — kesim, gelir tahakkuku ve tahsilat. Her muhasebe etkisi
/// <see cref="ILedgerService"/> üzerinden yevmiyeye yazılır; fatura tek başına bakiye değiştirmez.
/// </summary>
public interface IInvoiceService
{
    /// <summary>
    /// Serbest kalemlerle taslak fatura oluşturur (kalıcılaştırılır). Tevkifat verilmezse
    /// carinin varsayılan tevkifatı uygulanır — belirlenmiş alıcı olmak carinin özelliğidir.
    /// </summary>
    Task<LedgerInvoice> CreateAsync(
        IReadOnlyList<InvoiceLineInput> lines, Guid? customerId = null, string? customerType = null,
        Guid? orderId = null, DateOnly? dueDate = null, string? notes = null,
        VatWithholdingInput? withholding = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Vadesi geçmiş gönderilmiş faturaları işaretler ve işaretlenen sayıyı döndürür.
    /// Gece turundan çağrılır: bu geçiş kimse bir şey yapmadığı için doğar, dolayısıyla
    /// olay tabanlı tetiklemeyle yakalanamaz. İşaretlenmeyen fatura kredi riski ve vade
    /// farkı hesaplarının girdisini eksik bırakır.
    /// </summary>
    Task<int> MarkOverdueAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Taslak faturanın tevkifatını değiştirir ve toplamları tazeler. Deftere işlenmiş
    /// faturada reddedilir.
    /// </summary>
    Task<bool> SetWithholdingAsync(
        Guid invoiceId, VatWithholdingInput withholding, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fleet-Ops siparişinden taslak fatura üretir: teslimat teklifi + koli değerleri kalem olur.
    /// Aynı sipariş için taslak fatura zaten varsa onu döndürür (mükerrer fatura üretmez).
    /// </summary>
    Task<LedgerInvoice?> CreateFromOrderAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gelir tahakkuku: <b>borç 120 Alıcılar / alacak 600 Yurt İçi Satışlar</b> (+ KDV varsa
    /// <b>alacak 391 Hesaplanan KDV</b>). Faturayı gelir tablosuna taşır; bir kez uygulanır.
    /// </summary>
    Task<bool> RecogniseRevenueAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tahsilat: <b>borç 100 Kasa (veya 102 Bankalar) / alacak 120 Alıcılar</b>. Fatura durumu
    /// kalan bakiyeye göre <c>Partial</c>/<c>Paid</c> olur.
    /// </summary>
    Task<bool> RecordPaymentAsync(
        Guid invoiceId, long amount, string cashAccountCode = ChartOfAccounts.Cash,
        CancellationToken cancellationToken = default);
}
