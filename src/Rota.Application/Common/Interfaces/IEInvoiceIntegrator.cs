namespace Rota.Application.Common.Interfaces;

/// <summary>Entegratöre gönderilecek belge.</summary>
/// <param name="Kind">Belge türü — <c>invoice</c> ya da <c>despatch-advice</c>.</param>
/// <param name="Scenario">e-Fatura senaryosu (<c>efatura</c>/<c>earsiv</c>); irsaliyede boş.</param>
/// <param name="Number">GİB biçiminde belge numarası (16 karakter).</param>
/// <param name="Ettn">Belgenin evrensel tekil kimliği.</param>
/// <param name="Xml">UBL-TR 1.2 belgesi.</param>
public sealed record EDocumentEnvelope(
    string Kind, string? Scenario, string Number, Guid Ettn, string Xml);

/// <summary>
/// Entegratör yanıtı.
/// </summary>
/// <param name="Accepted">Belge entegratöre teslim edildi mi.</param>
/// <param name="Delivered">
/// Belge <b>gerçekten gönderildi</b> mi. Entegratör bağlı değilken false döner ve belge
/// yalnızca hazırlanmış sayılır — hazırlanmışı gönderilmiş saymak, kesilmediği hâlde
/// kesilmiş görünen fatura demektir.
/// </param>
/// <param name="Status">Durum etiketi: <c>prepared</c> | <c>sent</c> | <c>error</c>.</param>
public sealed record EDocumentResponse(
    bool Accepted, bool Delivered, string Status, string? Error = null, string? Reference = null)
{
    public static EDocumentResponse Prepared { get; } = new(true, false, "prepared");

    public static EDocumentResponse Sent(string? reference = null) =>
        new(true, true, "sent", Reference: reference);

    public static EDocumentResponse Failed(string error) => new(false, false, "error", error);
}

/// <summary>
/// e-Belge entegratörü taşıma katmanı.
///
/// <para><b>Neden ayrı port:</b> UBL-TR üretimi ve senaryo seçimi mevzuata bağlıdır ve
/// her entegratörde aynıdır; gönderim ise seçilen entegratörün (Foriba, Logo, İzibiz…)
/// kendi API sözleşmesine bağlıdır. İkisi aynı sınıfta olduğu sürece entegratör
/// değiştirmek mevzuat koduna dokunmayı gerektiriyordu.</para>
///
/// <para>Uygulamada bağlı bir entegratör yoksa belge <b>hazırlanmış</b> olarak kalır;
/// gönderilmiş sayılmaz.</para>
/// </summary>
public interface IEInvoiceIntegrator
{
    /// <summary>Entegratörün adı — durum ekranında ve log'da görünür.</summary>
    string Name { get; }

    /// <summary>Gerçekten gönderim yapabilecek durumda mı (yapılandırma tam mı).</summary>
    bool IsLive { get; }

    Task<EDocumentResponse> SendAsync(EDocumentEnvelope document, CancellationToken ct = default);
}
