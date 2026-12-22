namespace Rota.Application.Common.Interfaces;

/// <summary>
/// e-Fatura senaryosu. GİB'de alıcı <b>kayıtlı e-Fatura mükellefi</b> ise fatura e-Fatura olarak
/// mükellefin posta kutusuna gönderilir; değilse e-Arşiv olarak GİB'e raporlanır ve alıcıya
/// e-posta/bağlantı ile iletilir.
/// </summary>
public enum EInvoiceScenario
{
    /// <summary>Alıcı e-Fatura mükellefi — GİB posta kutusuna gider.</summary>
    EFatura = 0,

    /// <summary>Alıcı mükellef değil — e-Arşiv olarak raporlanır.</summary>
    EArsiv = 1,
}

/// <summary>Satıcı (gönderen) kimlik bilgileri — GİB'e bildirilen mükellef bilgisi.</summary>
public sealed record EInvoiceSupplier(
    string Vkn, string Title, string? TaxOffice = null,
    string? Street = null, string? District = null, string? City = null,
    string? PostalCode = null, string? Phone = null, string? Email = null,
    string Country = "Türkiye");

/// <summary>Alıcı kimlik bilgileri. Bireysel alıcıda <see cref="Tckn"/>, kurumsal alıcıda VKN dolar.</summary>
public sealed record EInvoiceCustomer(
    string Title, string? Vkn = null, string? Tckn = null, string? TaxOffice = null,
    string? Street = null, string? District = null, string? City = null,
    string? PostalCode = null, string? Email = null, string Country = "Türkiye");

/// <summary>e-Fatura gönderim sonucu.</summary>
public sealed record EInvoiceResult(
    bool Success, Guid? Ettn = null, string? Status = null, string? Xml = null, string? ErrorMessage = null)
{
    public static EInvoiceResult Failure(string message) => new(false, ErrorMessage: message);
}

/// <summary>
/// GİB e-Fatura / e-Arşiv gönderimi. UBL-TR 1.2 XML üretimi ve entegratöre iletim burada yapılır;
/// senaryo (e-Fatura mı e-Arşiv mi) alıcının mükellefiyet durumundan belirlenir.
/// </summary>
public interface IEInvoiceService
{
    /// <summary>Faturanın UBL-TR 1.2 XML gösterimini üretir (gönderim yapmaz — önizleme/arşiv için).</summary>
    Task<string?> BuildXmlAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Faturayı GİB'e gönderir. Başarıda ETTN ve durum faturaya işlenir; hata mesajı da
    /// (varsa) fatura üzerinde saklanır ki konsolda görünsün.
    /// </summary>
    Task<EInvoiceResult> SendAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    /// <summary>Alıcının GİB'de kayıtlı e-Fatura mükellefi olup olmadığını sorgular.</summary>
    Task<bool> IsRegisteredTaxpayerAsync(string vkn, CancellationToken cancellationToken = default);
}
