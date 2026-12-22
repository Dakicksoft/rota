namespace Rota.Application.Common.Interfaces;

/// <summary>e-İrsaliye gönderim sonucu.</summary>
public sealed record DespatchAdviceResult(
    bool Success, Guid? Ettn = null, string? Status = null, string? Xml = null, string? ErrorMessage = null)
{
    public static DespatchAdviceResult Failure(string message) => new(false, ErrorMessage: message);
}

/// <summary>
/// e-İrsaliye (GİB <c>DespatchAdvice</c>) üretimi ve gönderimi.
///
/// <para>e-Faturadan ayrı bir servis: irsaliye <b>malla birlikte yola çıkar</b>, fatura sonra
/// kesilir. Sevkiyat anında düzenlenir, taşıma bilgisi (plaka + şoför) taşır ve tutar içermez.</para>
/// </summary>
public interface IDespatchAdviceService
{
    /// <summary>
    /// Bir siparişten irsaliye taslağı üretir: kalemler siparişin kolilerinden, alıcı bilgisi
    /// müşteri kaydından, taşıma bilgisi atanmış araç ve sürücüden doldurulur.
    /// Aynı sipariş için iptal edilmemiş bir irsaliye varsa yenisi üretilmez.
    /// </summary>
    Task<Guid?> CreateFromOrderAsync(Guid orderId, DateTime? despatchedAt = null, CancellationToken ct = default);

    /// <summary>UBL-TR 1.2 XML gösterimini üretir (gönderim yapmaz — önizleme ve arşiv için).</summary>
    Task<string?> BuildXmlAsync(Guid despatchAdviceId, CancellationToken ct = default);

    /// <summary>
    /// İrsaliyeyi GİB'e gönderir. Gönderim kapalıysa (<c>EInvoice:Enabled=false</c>) yalnızca
    /// XML üretilir ve belge <c>prepared</c> işaretlenir.
    /// </summary>
    Task<DespatchAdviceResult> SendAsync(Guid despatchAdviceId, CancellationToken ct = default);
}
