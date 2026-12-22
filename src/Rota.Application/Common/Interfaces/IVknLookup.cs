namespace Rota.Application.Common.Interfaces;

/// <summary>
/// VKN sorgulama sonucu.
///
/// <para>Sonuç <b>hiçbir zaman hata fırlatmaz</b>: çözülemedi de geçerli bir yanıt.
/// Kayıt akışı bu sorgunun başarısına bağlı olamaz — dış servis yavaşladığında ya da
/// kapandığında yeni müşteri kaydolamıyor olsaydı, kolaylık olsun diye eklenen bir
/// özellik ürünün önündeki en büyük engel hâline gelirdi.</para>
/// </summary>
/// <param name="Resolved">Unvan çözülebildi mi.</param>
/// <param name="Title">Çözülen yasal unvan. <paramref name="Resolved"/> false ise null.</param>
/// <param name="TaxOffice">Vergi dairesi — sağlayıcı veriyorsa.</param>
/// <param name="Reason">
/// Çözülemediyse nedeni. Kullanıcıya gösterilmez, günlüğe yazılır: "bulunamadı" ile
/// "servise ulaşılamadı" arasındaki fark, sorunun bizde mi mükellefte mi olduğunu
/// anlamanın tek yolu.
/// </param>
public sealed record VknLookupResult(
    bool Resolved,
    string? Title = null,
    string? TaxOffice = null,
    string? Reason = null)
{
    public static VknLookupResult Found(string title, string? taxOffice = null) =>
        new(true, title.Trim(), taxOffice);

    public static VknLookupResult NotFound(string reason) => new(false, Reason: reason);
}

/// <summary>
/// VKN'den mükellef unvanı çözme portu.
///
/// <para><b>Neden port:</b> Türkiye'de bu bilgiyi veren tek bir açık API yok. GİB'in
/// İnternet Vergi Dairesi ucu sabit oturum anahtarı ya da gerçek kullanıcı girişi
/// istiyor; özel entegratörler (e-Fatura sağlayıcıları) genellikle kendi API'lerinde
/// sunuyor. Hangisinin kullanılacağı müşterinin sözleşmesine göre değişiyor, bu yüzden
/// kaynak değil sözleşme sabitleniyor.</para>
///
/// <para>Bağlı bir sağlayıcı yokken <c>DisabledVknLookup</c> devrede: her zaman
/// "çözülemedi" der ve kullanıcı unvanı elle yazar.</para>
/// </summary>
public interface IVknLookup
{
    /// <summary>Günlükte ve tanılamada görünen sağlayıcı adı.</summary>
    string Name { get; }

    /// <summary>Gerçekten dışarı istek atıyor mu. False ise her sorgu "çözülemedi" döner.</summary>
    bool IsLive { get; }

    /// <summary>
    /// VKN'yi sorgular. Ağ hatası, zaman aşımı ve beklenmedik yanıt dahil her başarısızlık
    /// <see cref="VknLookupResult.NotFound"/> olarak döner; çağıran taraf try/catch yazmak
    /// zorunda kalmaz.
    /// </summary>
    Task<VknLookupResult> LookupAsync(string vkn, CancellationToken ct = default);
}
