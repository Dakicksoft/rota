using Rota.Domain.Entities;

namespace Rota.Tests.Commerce;

/// <summary>
/// Vitrin kısa adı (slug).
///
/// <para>Adres bu addan oluşuyor ve müşteriye gönderiliyor. İki kural kritik: biçim
/// adreste kullanılabilir olmalı, ve ad vitrinin kendi sayfa yollarıyla çakışmamalı —
/// "cart" adlı bir mağaza sepet sayfasını erişilemez hâle getirirdi.</para>
/// </summary>
[TestFixture]
public sealed class StoreSlugTests
{
    private static Store New(string name = "Rota Demo Market") =>
        Store.Create(name, key: "store_test", description: null, currency: "TRY");

    [Test]
    public void Olusturulurken_addan_turetiliyor_ve_benzersizlestiriliyor()
    {
        var first = New("Abc Market");
        var second = New("Abc Market");

        Assert.Multiple(() =>
        {
            Assert.That(first.Slug, Does.StartWith("abc-market-"));

            // Tekillik GLOBAL olmak zorunda: vitrin kiracıyı bilmeden mağazayı bu addan
            // çözüyor, iki şirketin aynı adlı mağazası çakışırdı.
            Assert.That(second.Slug, Is.Not.EqualTo(first.Slug),
                "aynı adla açılan iki mağaza aynı kısa adı aldı");
        });
    }

    [Test]
    public void Turkce_harfler_adreste_kullanilabilir_hale_geliyor()
    {
        var store = New("Şişli Gıda Çarşısı");

        Assert.Multiple(() =>
        {
            Assert.That(store.Slug, Does.StartWith("sisli-gida-carsisi-"));
            Assert.That(store.Slug, Does.Match("^[a-z0-9-]+$"), "adreste kullanılamayacak karakter kaldı");
        });
    }

    [Test]
    public void Ad_degisince_kisa_ad_degismiyor()
    {
        // Müşterilere gönderilmiş bağlantılar eski adı taşıyor; değiştirmek hepsini kırardı.
        var store = New("Eski Ad");
        var before = store.Slug;

        store.Update("Yeni Ad", null, "TRY", "Europe/Istanbul", null);

        Assert.That(store.Slug, Is.EqualTo(before));
    }

    // ── Elle değiştirme ─────────────────────────────────────────────────────

    [Test]
    public void Sahip_kendi_kisa_adini_yazabiliyor()
    {
        var store = New();

        store.ChangeSlug("Abc-Market");

        // Büyük harf küçüğe iniyor: adresler büyük/küçük harf duyarlı değil, iki farklı
        // yazımın iki farklı mağazaya çözülmesi karışıklık olurdu.
        Assert.That(store.Slug, Is.EqualTo("abc-market"));
    }

    [TestCase("ab", TestName = "Cok kisa")]
    [TestCase("-abc", TestName = "Tireyle basliyor")]
    [TestCase("abc-", TestName = "Tireyle bitiyor")]
    [TestCase("abc--market", TestName = "Cift tire")]
    [TestCase("abc market", TestName = "Bosluk")]
    [TestCase("abc_market", TestName = "Alt cizgi")]
    [TestCase("şişli", TestName = "Turkce harf")]
    [TestCase("abc/market", TestName = "Egik cizgi")]
    [TestCase("", TestName = "Bos")]
    public void Adreste_kullanilamayacak_ad_reddediliyor(string slug)
    {
        var store = New();
        var before = store.Slug;

        Assert.Multiple(() =>
        {
            Assert.That(() => store.ChangeSlug(slug), Throws.ArgumentException);
            Assert.That(store.Slug, Is.EqualTo(before), "reddedilen ad yine de yazıldı");
        });
    }

    [TestCase("cart")]
    [TestCase("checkout")]
    [TestCase("login")]
    [TestCase("orders")]
    [TestCase("order-received")]
    public void Vitrinin_kendi_sayfa_yollari_kisa_ad_olamiyor(string reserved)
    {
        // Bu adlardan biri kısa ad olsaydı, o sayfa artık açılmaz ve adres mağazaya
        // giderdi — sepet ya da ödeme ekranı erişilemez hâle gelirdi.
        var store = New();

        Assert.That(() => store.ChangeSlug(reserved), Throws.ArgumentException);
    }

    // ── Vitrin alan adı ─────────────────────────────────────────────────────

    [TestCase("magaza.firmaniz.com", "magaza.firmaniz.com", TestName = "Cıplak ad")]
    [TestCase("https://magaza.firmaniz.com", "magaza.firmaniz.com", TestName = "Sema ile")]
    [TestCase("https://magaza.firmaniz.com/", "magaza.firmaniz.com", TestName = "Sema ve egik cizgi")]
    [TestCase("HTTPS://Magaza.Firmaniz.COM", "magaza.firmaniz.com", TestName = "Buyuk harf")]
    [TestCase("  magaza.firmaniz.com  ", "magaza.firmaniz.com", TestName = "Bosluk")]
    [TestCase("magaza.firmaniz.com:443", "magaza.firmaniz.com", TestName = "Port")]
    [TestCase("magaza.firmaniz.com/vitrin", "magaza.firmaniz.com", TestName = "Yol")]
    public void Yapistirilan_adres_cıplak_ana_bilgisayara_iniyor(string input, string expected)
    {
        // Vitrin çözümlemede tarayıcının adres çubuğundaki ana bilgisayarla
        // karşılaştırıyor; şema ya da yol taşıyan bir değer hiçbir zaman eşleşmez ve
        // müşteri "tanımladım ama çalışmıyor" derdi.
        var store = New();

        store.SetHost(input);

        Assert.That(store.Host, Is.EqualTo(expected));
    }

    [TestCase("localhost", TestName = "Tek etiket")]
    [TestCase("firma", TestName = "Noktasiz")]
    [TestCase("-magaza.firma.com", TestName = "Tireyle basliyor")]
    [TestCase("magaza..firma.com", TestName = "Bos etiket")]
    [TestCase("magaza_firma.com", TestName = "Alt cizgi")]
    [TestCase("mağaza.firma.com", TestName = "Turkce harf")]
    [TestCase("192.168.1.10", TestName = "IP adresi")]
    [TestCase("a.b", TestName = "Cok kisa")]
    public void Gecersiz_alan_adi_reddediliyor(string host)
    {
        var store = New();

        Assert.Multiple(() =>
        {
            Assert.That(() => store.SetHost(host), Throws.ArgumentException);
            Assert.That(store.Host, Is.Null, "reddedilen alan adı yine de yazıldı");
        });
    }

    [Test]
    public void Bos_deger_alan_adini_kaldiriyor()
    {
        // Kaldırmak geçerli bir işlem: mağaza kendi alan adından vazgeçip yol parçasına
        // dönebilir.
        var store = New();
        store.SetHost("magaza.firma.com");

        store.SetHost("   ");

        Assert.That(store.Host, Is.Null);
    }
}
