using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Rota.Tests.Api;

/// <summary>
/// Bütün uçları tarayan yetki denetimi.
///
/// <para><b>Neden tek tek test yerine tarama:</b> 80 uç kayıtçısı var ve sayı artıyor.
/// Tek tek yazılan testler yeni eklenen ucu kapsamaz; korumasız bırakılmış bir uç ancak
/// birileri fark ederse görülür. Tarama, listeyi yönlendirme tablosundan okuyor —
/// yarın eklenen uç da otomatik denetleniyor.</para>
///
/// <para><b>Ne sınıyor:</b> iç API'nin (<c>/int/v1</c>) her ucu kimlik doğrulaması
/// istemeli. Kamuya açık olması gerekenler ayrıca listelenmiş; listede olmayan bir uç
/// korumasızsa test düşer ve gerekçesini yazar.</para>
/// </summary>
[TestFixture]
public sealed class EndpointAuthorizationSweepTests : ApiTestBase
{
    /// <summary>
    /// Bilerek kimliksiz bırakılan yollar. Buraya bir şey eklemek bilinçli bir karar
    /// olmalı: iç API'de kimliksiz erişilebilen her uç, kiracı verisine açık kapıdır.
    /// </summary>
    private static readonly string[] KnownPublic = [];

    /// <summary>
    /// İzin politikası olmadan, yalnızca "giriş yapmış olsun" diyen uçlar — her biri
    /// gerekçesiyle. Liste kısıtlayıcı olsun diye burada duruyor: yeni bir uç izin
    /// politikası olmadan eklendiğinde test düşer ve karar bilinçli verilmiş olur.
    /// </summary>
    private static readonly Dictionary<string, string> PolicyExempt = new()
    {
        // Kullanıcının kendi bağlamı: izne bağlamak, izinleri okumak için izin istemek olurdu.
        ["GET /int/v1/companies/mine"] = "kullanıcının kendi şirketi",
        ["GET /int/v1/iam/permissions/mine"] = "kullanıcının kendi izinleri",

        // Adres tamamlama sipariş oluşturmayı besliyor; sipariş girebilen herkes kullanır.
        ["GET /int/v1/geocoder/forward"] = "adres arama — sipariş akışının parçası",
        ["GET /int/v1/geocoder/reverse"] = "konumdan adres — sipariş akışının parçası",
        ["POST /int/v1/geocoder/route"] = "rota önizleme — sipariş akışının parçası",

        // FeedbackEndpointRegistrar'da gerekçesi yazılı: geri bildirim vermek ayrıcalık
        // değil, listeleme ve yanıtlama kiracı süzgeciyle sınırlı.
        ["GET /int/v1/feedback/"] = "geri bildirim listesi, kiracı kapsamında",
        ["POST /int/v1/feedback/"] = "geri bildirim göndermek ayrıcalık değil",
        ["POST /int/v1/feedback/{id:guid}/status"] = "geri bildirim yanıtlama, kiracı kapsamında",
    };

    /// <summary>"GET /int/v1/..." — hata mesajında ve istisna listesinde aynı biçim.</summary>
    private static string Describe(RouteEndpoint endpoint) =>
        $"{string.Join('/', endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])} "
        + endpoint.RoutePattern.RawText;

    private static IReadOnlyList<RouteEndpoint> InternalEndpoints()
    {
        var source = ApiFixture.Factory.Services.GetRequiredService<EndpointDataSource>();

        return source.Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/int/v1", StringComparison.Ordinal) == true)
            .ToList();
    }

    [Test]
    public void Ic_apinin_her_ucu_yetki_istiyor()
    {
        var unprotected = InternalEndpoints()
            .Where(e => e.Metadata.GetMetadata<IAuthorizeData>() is null)
            .Where(e => !KnownPublic.Contains(e.RoutePattern.RawText))
            .Select(Describe)
            .Distinct()
            .OrderBy(x => x)
            .ToList();

        Assert.That(unprotected, Is.Empty,
            "kimlik doğrulaması istemeyen iç uçlar:\n" + string.Join('\n', unprotected));
    }

    [Test]
    public void Ic_apinin_her_ucu_izin_politikasina_bagli()
    {
        // RequireAuthorization() tek başına "giriş yapmış olsun" der; hangi izin
        // gerektiğini söylemez. İzin politikası olmayan uç, giriş yapan herkese açıktır —
        // depo görevlisi muhasebe raporunu çekebilir.
        var withoutPolicy = InternalEndpoints()
            .Where(e => e.Metadata.GetMetadata<IAuthorizeData>() is { } auth
                        && string.IsNullOrWhiteSpace(auth.Policy))
            .Select(Describe)
            .Distinct()
            .Where(d => !PolicyExempt.ContainsKey(d))
            .OrderBy(x => x)
            .ToList();

        Assert.That(withoutPolicy, Is.Empty,
            "izin politikası olmayan yeni iç uçlar — ya politika ekleyin ya da "
            + "PolicyExempt'e gerekçesiyle yazın:\n" + string.Join('\n', withoutPolicy));
    }

    [Test]
    public void Taranan_uc_sayisi_beklenen_buyuklukte()
    {
        // Tarama yanlışlıkla boş kalırsa iki test de sessizce geçer; o zaman bu katman
        // hiçbir şey doğrulamıyor demektir.
        Assert.That(InternalEndpoints(), Has.Count.GreaterThan(100),
            "yönlendirme tablosu okunamadıysa tarama boşa çalışır");
    }
}
