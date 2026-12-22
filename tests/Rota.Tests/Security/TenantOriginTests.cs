using Rota.Api.Cors;

namespace Rota.Tests.Security;

/// <summary>
/// CORS'ta izin verilen kaynakların belirlenmesi.
///
/// <para>Bu listede hata iki yönde de pahalı: fazla geniş olması başka sitelerin
/// kullanıcının oturumuyla API'ye istek atabilmesi, fazla dar olması müşterinin
/// vitrininin hiç açılmaması demek.</para>
/// </summary>
[TestFixture]
public sealed class TenantOriginTests
{
    private static TenantOriginProvider Provider() =>
        new(["https://app.rota.solutions", "https://portal.rota.solutions"]);

    [Test]
    public void Yapilandirmadaki_kaynaklar_kabul_ediliyor()
    {
        var provider = Provider();

        Assert.Multiple(() =>
        {
            Assert.That(provider.IsAllowed("https://app.rota.solutions"), Is.True);
            Assert.That(provider.IsAllowed("https://portal.rota.solutions"), Is.True);
        });
    }

    [Test]
    public void Taninmayan_kaynak_reddediliyor()
    {
        var provider = Provider();

        Assert.Multiple(() =>
        {
            Assert.That(provider.IsAllowed("https://kotu-site.example"), Is.False);
            Assert.That(provider.IsAllowed(""), Is.False);
            Assert.That(provider.IsAllowed(null), Is.False);

            // Alt alan adı kendiliğinden kabul edilmiyor: rota.solutions'a izin vermek
            // altındaki her adı da açsaydı, ele geçirilen tek bir alt alan adı yeterdi.
            Assert.That(provider.IsAllowed("https://sahte.app.rota.solutions"), Is.False);
        });
    }

    [Test]
    public void Musterinin_alan_adi_veritabanindan_ekleniyor()
    {
        var provider = Provider();

        Assert.That(provider.IsAllowed("https://shop.firma.com"), Is.False, "önceden tanınmamalı");

        provider.SetTenantHosts(["shop.firma.com", "portal.baskafirma.com"]);

        Assert.Multiple(() =>
        {
            Assert.That(provider.IsAllowed("https://shop.firma.com"), Is.True);
            Assert.That(provider.IsAllowed("https://portal.baskafirma.com"), Is.True);
            // Sabit liste kaybolmuyor.
            Assert.That(provider.IsAllowed("https://app.rota.solutions"), Is.True);
        });
    }

    [Test]
    public void Alan_adi_silinince_erisim_de_kalkiyor()
    {
        // Ekleme kadar kaldırmanın da işlemesi gerekiyor: müşteri ayrıldığında alan adı
        // listede kalırsa erişimi sürer.
        var provider = Provider();
        provider.SetTenantHosts(["shop.firma.com"]);

        provider.SetTenantHosts(["baska.firma.com"]);

        Assert.Multiple(() =>
        {
            Assert.That(provider.IsAllowed("https://shop.firma.com"), Is.False);
            Assert.That(provider.IsAllowed("https://baska.firma.com"), Is.True);
        });
    }

    [Test]
    public void Http_uzerinden_musteri_alan_adi_acilmiyor()
    {
        // Müşterinin alan adına şifresiz bağlantı üzerinden izin vermek, çerezi ve jetonu
        // açığa çıkarırdı.
        var provider = Provider();
        provider.SetTenantHosts(["shop.firma.com"]);

        Assert.That(provider.IsAllowed("http://shop.firma.com"), Is.False);
    }

    [Test]
    public void Bicim_farklari_eslesmeyi_bozmuyor()
    {
        // Tarayıcı Origin başlığını sonda eğik çizgisiz gönderiyor; veritabanındaki değer
        // elle girildiği için büyük harf ya da eğik çizgi taşıyabiliyor.
        var provider = new TenantOriginProvider(["https://app.rota.solutions/"]);
        provider.SetTenantHosts([" Shop.Firma.COM ", "portal.firma.com/"]);

        Assert.Multiple(() =>
        {
            Assert.That(provider.IsAllowed("https://app.rota.solutions"), Is.True);
            Assert.That(provider.IsAllowed("https://shop.firma.com"), Is.True);
            Assert.That(provider.IsAllowed("https://portal.firma.com"), Is.True);
        });
    }

    [Test]
    public void Port_farki_ayri_kaynak_sayiliyor()
    {
        // Geliştirmede aynı ana bilgisayarda farklı portlar farklı uygulamalar.
        var provider = new TenantOriginProvider(["https://localhost:7823"]);

        Assert.Multiple(() =>
        {
            Assert.That(provider.IsAllowed("https://localhost:7823"), Is.True);
            Assert.That(provider.IsAllowed("https://localhost:7146"), Is.False);
        });
    }
}

/// <summary>
/// Platformun kendi alan adlarının kiracıya kapalı olması.
///
/// <para>Ortak vitrin dağıtımının alan adını kendi mağazasına bağlayan bir kiracı, o
/// adresten hizmet alan bütün diğer mağazaların yerine geçerdi — vitrin mağazayı önce
/// alan adından çözüyor.</para>
/// </summary>
[TestFixture]
public sealed class PlatformHostTests
{
    private static Rota.Api.Cors.PlatformHosts Hosts() =>
        new(["https://app.rota.solutions", "https://store.rota.solutions", "https://portal.rota.solutions"]);

    [TestCase("store.rota.solutions")]
    [TestCase("app.rota.solutions")]
    [TestCase("portal.rota.solutions")]
    public void Platformun_kendi_adresleri_kiraciya_kapali(string host) =>
        Assert.That(Hosts().IsReserved(host), Is.True);

    [TestCase("magaza.firmaniz.com")]
    [TestCase("shop.abcticaret.com.tr")]
    public void Musterinin_kendi_alan_adi_serbest(string host) =>
        Assert.That(Hosts().IsReserved(host), Is.False);

    [Test]
    public void Buyuk_kucuk_harf_korumayi_atlatmiyor()
    {
        // Alan adları büyük/küçük harf duyarlı değil; "Store.Rota.Solutions" yazarak
        // kontrolü atlatmak mümkün olmamalı.
        Assert.That(Hosts().IsReserved("Store.Rota.Solutions"), Is.True);
    }

    [Test]
    public void Alt_alan_adi_kendiliginden_kapali_degil()
    {
        // Yalnızca listedeki tam adlar kapalı; müşterinin kendi alt alan adı serbest.
        Assert.That(Hosts().IsReserved("magaza.store.rota.solutions"), Is.False);
    }
}
