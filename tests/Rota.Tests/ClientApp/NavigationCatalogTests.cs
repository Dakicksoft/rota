using Rota.ClientApp.Services.Navigation;

namespace Rota.Tests.ClientApp;

/// <summary>
/// Komut paletinin arama sıralaması.
///
/// <para>Palet 66 hedef üzerinde çalışıyor ve kullanıcı genelde iki üç harf yazıp Enter'a
/// basıyor — yani <b>ilk satır doğru olmak zorunda</b>. Sıralama bu yüzden puanlı: adın
/// başındaki eşleşme, ortasındaki eşleşmeden; o da grup adı ve açıklamadaki eşleşmeden
/// önce gelir.</para>
/// </summary>
[TestFixture]
public sealed class NavigationCatalogTests
{
    [Test]
    public void Katalog_menudeki_tum_hedefleri_iceriyor()
    {
        var destinations = NavigationCatalog.Destinations;

        Assert.Multiple(() =>
        {
            Assert.That(destinations, Is.Not.Empty);

            // Her hedefin gidilecek bir adresi ve ait olduğu bir grup olmalı;
            // grupsuz satır palette "nerede olduğu belirsiz" bir sonuç demek.
            Assert.That(destinations.All(d => !string.IsNullOrWhiteSpace(d.Href)), Is.True);
            Assert.That(destinations.All(d => !string.IsNullOrWhiteSpace(d.Group)), Is.True);
            Assert.That(destinations.All(d => !string.IsNullOrWhiteSpace(d.Label)), Is.True);
        });
    }

    [Test]
    public void Ayni_adrese_iki_kez_gidilmiyor()
    {
        var duplicates = NavigationCatalog.Destinations
            .GroupBy(d => d.Href, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        // Aynı adres iki satırda çıkarsa kullanıcı hangisini seçeceğini bilemez.
        Assert.That(duplicates, Is.Empty, "aynı adres birden çok menü girdisinde: " + string.Join(", ", duplicates));
    }

    [Test]
    public void Adin_basindaki_eslesme_once_geliyor()
    {
        var results = NavigationCatalog.Search("sürücü");

        Assert.That(results, Is.Not.Empty);

        // "Sürücüler" adıyla başlıyor; "Sürücü Sohbeti" de öyle. Açıklamasında sürücü
        // geçen sayfalar bunların arkasında kalmalı.
        Assert.That(results[0].Label, Does.StartWith("Sürücü"));
    }

    [Test]
    public void Grup_adiyla_da_bulunuyor()
    {
        // Kullanıcı sayfanın adını hatırlamayıp bölümü hatırlayabilir.
        var results = NavigationCatalog.Search("muhasebe");

        Assert.That(results, Is.Not.Empty);
        Assert.That(results.Any(r => r.Group.Contains("Muhasebe", StringComparison.OrdinalIgnoreCase)), Is.True);
    }

    [Test]
    public void Bos_sorgu_liste_donduruyor()
    {
        // Palet açılır açılmaz boş görünmemeli; ilk hedefler gösteriliyor.
        Assert.That(NavigationCatalog.Search(null), Is.Not.Empty);
        Assert.That(NavigationCatalog.Search("   "), Is.Not.Empty);
    }

    [Test]
    public void Eslesmeyen_sorgu_bos_donuyor()
    {
        Assert.That(NavigationCatalog.Search("zzzxyq"), Is.Empty);
    }

    [Test]
    public void Sonuc_sayisi_sinirli()
    {
        // Palet kaydırma gerektirmemeli: ekranda görünen kadarı yeter.
        Assert.That(NavigationCatalog.Search("a", limit: 5), Has.Count.LessThanOrEqualTo(5));
    }
}
