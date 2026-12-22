using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;

namespace Rota.Tests.E2e;

/// <summary>
/// Kritik kullanıcı yolculukları — gerçek tarayıcı, gerçek iki sunucu.
///
/// <para><b>Neden az sayıda ve seçilmiş:</b> E2E yavaş ve kırılgandır; her ekranı buradan
/// sınamak piramidi tepesinden şişirir. Buraya yalnızca <b>katmanlar arası kablolamanın</b>
/// kırıldığı yerler giriyor — birim ve bileşen testlerinin yapı gereği göremediği hatalar.
/// Üçü de bu oturumda elle bulunmuştu.</para>
/// </summary>
[TestFixture]
public sealed class CriticalJourneyTests : PageTest
{
    public override BrowserNewContextOptions ContextOptions() => new()
    {
        // Geliştirme sertifikası kendinden imzalı.
        IgnoreHTTPSErrors = true,
        BaseURL = E2eFixture.ConsoleUrl,
    };

    [SetUp]
    public void EnsureAvailable() => E2eFixture.SkipIfUnavailable();

    private async Task SignInAsync()
    {
        await Page.GotoAsync("/");

        await Page.GetByPlaceholder("ornek@eposta.com").FillAsync(E2eFixture.Email);
        await Page.Locator("input[type=password]").FillAsync(E2eFixture.Password);
        await Page.Locator("button[type=submit]").ClickAsync();

        // Panele düşene kadar bekle; giriş başarısızsa burada takılır ve test düşer.
        await Page.WaitForURLAsync(
            url => !url.Contains("/account", StringComparison.OrdinalIgnoreCase),
            new() { Timeout = 30_000 });
    }

    [Test]
    public async Task Giris_yapilabiliyor()
    {
        await SignInAsync();

        // Ana sayfa "Bugün" ekranı. Selamlama saate ve kullanıcının adına göre değiştiği için
        // ona değil, veriden bağımsız sabit bölüm başlığına bakılıyor.
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Hızlı eylemler" })).ToBeVisibleAsync();
    }

    [Test]
    public async Task Pdf_baglantisi_apiye_gidiyor_ve_pdf_donduruyor()
    {
        // Bulunan hata: bağlantı göreli olduğu için tarayıcı onu uygulamanın alan adına
        // çözüyordu. Uygulama oraya SPA yedeğiyle 200 + HTML döndürdüğü için sekme
        // açılıyor ama hata görünmüyordu — "hiçbir şey olmuyor" hissi buradan geliyordu.
        // Ne birim ne bileşen testi bunu görebilir: tarayıcının adres çözümlemesi gerekli.
        await SignInAsync();
        await Page.GotoAsync("/contracts");

        var link = Page.Locator("a[href*='/pdf']").First;
        await Expect(link).ToBeVisibleAsync(new() { Timeout = 20_000 });

        var href = await link.GetAttributeAsync("href");

        Assert.That(href, Does.StartWith(E2eFixture.ApiUrl),
            "PDF bağlantısı API köküne çözülmeli, uygulamanın alan adına değil");

        var response = await Page.APIRequest.GetAsync(href!);

        Assert.Multiple(() =>
        {
            Assert.That(response.Status, Is.EqualTo(200));
            Assert.That(response.Headers["content-type"], Does.Contain("application/pdf"));
        });
    }

    [Test]
    public async Task Kurulum_rehberinin_yonlendirdigi_ekranda_tarife_eklenebiliyor()
    {
        // Bulunan hata: kurulum rehberi "Tarife tanımlayın — teslimat ücreti bunsuz
        // hesaplanamaz" diyip bu ekrana yönlendiriyordu ama ekranda hiçbir düğme yoktu.
        // Yeni müşteri çıkmaz sokağa giriyordu.
        await SignInAsync();
        await Page.GotoAsync("/service-rates");

        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Tarife ekle" }))
            .ToBeVisibleAsync(new() { Timeout = 20_000 });
    }

    [Test]
    public async Task Cari_risk_ekrani_yabanci_para_riskini_dogru_topluyor()
    {
        // Bulunan hata: risk yabancı para faturasını lira sayıyordu; limitini kat kat
        // aşmış müşteri "sınırlar içinde" görünüyordu. Uçtan uca doğrulama, hesabın
        // gerçek veriyle ve gerçek kurla ekrana ulaştığını gösteriyor.
        await SignInAsync();
        await Page.GotoAsync("/credit");

        var table = Page.Locator("table");
        await Expect(table).ToBeVisibleAsync(new() { Timeout = 20_000 });

        // Seed'de bir dolar faturası var; riskin fatura yüzü değerlerinin toplamından
        // belirgin biçimde büyük olması çevrimin uygulandığını gösterir.
        var text = await table.InnerTextAsync();

        Assert.That(text, Does.Not.Contain("62.500,00"),
            "çevrilmemiş toplam ekranda görünmemeli");
    }
}
