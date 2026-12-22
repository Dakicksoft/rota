using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Tests.Security;

/// <summary>
/// Kiracıya özel alan adlarının doğrulanması.
///
/// <para>Değer çıplak ana bilgisayar adı olarak saklanmak zorunda: vitrin ve portal
/// çözümlemede tarayıcının adres çubuğundaki ana bilgisayarla karşılaştırıyor. Şema ya
/// da yol taşıyan bir değer hiçbir zaman eşleşmez ve müşteri "tanımladım ama çalışmıyor"
/// derdi.</para>
///
/// <para>Kural mağaza ve şirkette ortak; ikisi de aynı yardımcıyı kullanıyor. Ayrı ayrı
/// yazılsaydı biri düzeltilip öteki unutulduğunda farklı davranırlardı — bu test ikisini
/// birden tutuyor.</para>
/// </summary>
[TestFixture]
public sealed class HostNameTests
{
    [TestCase("portal.firmaniz.com", "portal.firmaniz.com")]
    [TestCase("https://portal.firmaniz.com", "portal.firmaniz.com")]
    [TestCase("https://portal.firmaniz.com/giris", "portal.firmaniz.com")]
    [TestCase("HTTP://Portal.Firmaniz.COM:8443", "portal.firmaniz.com")]
    [TestCase("  portal.firmaniz.com.  ", "portal.firmaniz.com")]
    public void Yapistirilan_adres_indirgeniyor(string input, string expected) =>
        Assert.That(HostName.Normalize(input), Is.EqualTo(expected));

    [TestCase("localhost")]
    [TestCase("firma")]
    [TestCase("-portal.firma.com")]
    [TestCase("portal..firma.com")]
    [TestCase("portal_firma.com")]
    [TestCase("pörtal.firma.com")]
    [TestCase("10.0.0.5")]
    [TestCase("")]
    [TestCase(null)]
    public void Gecersiz_deger_reddediliyor(string? input) =>
        Assert.That(HostName.Normalize(input), Is.Null);

    [Test]
    public void Sirket_ve_magaza_ayni_kurali_uyguluyor()
    {
        var company = Company.Register("Test Lojistik A.Ş.", "4731826501");
        var store = Store.Create("Test Market", key: "store_test");

        company.SetPortalHost("https://portal.firma.com/");
        store.SetHost("https://magaza.firma.com/");

        Assert.Multiple(() =>
        {
            Assert.That(company.PortalHost, Is.EqualTo("portal.firma.com"));
            Assert.That(store.Host, Is.EqualTo("magaza.firma.com"));

            Assert.That(() => company.SetPortalHost("localhost"), Throws.ArgumentException);
            Assert.That(() => store.SetHost("localhost"), Throws.ArgumentException);
        });
    }

    [Test]
    public void Bos_deger_alan_adini_kaldiriyor()
    {
        var company = Company.Register("Test Lojistik A.Ş.", "4731826501");
        company.SetPortalHost("portal.firma.com");

        company.SetPortalHost("  ");

        Assert.That(company.PortalHost, Is.Null);
    }
}
