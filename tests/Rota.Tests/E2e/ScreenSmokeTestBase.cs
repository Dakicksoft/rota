using System.Text;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;

namespace Rota.Tests.E2e;

/// <summary>
/// Ekran gruplarının ortak duman testi mantığı.
///
/// <para><b>Neden gruplara bölünüyor:</b> bütün ekranları tek teste yığmak doğrusal olarak
/// yavaşlatıyor ve bir ekranın kırılması diğerlerinin sonucunu gölgeliyor. Grup başına ayrı
/// test, her birinin ayrı tetiklenebilmesini ve bağımsız raporlanmasını sağlıyor.</para>
///
/// <para><b>Neden hepsi <see cref="ExplicitAttribute"/>:</b> her ekran bir tam sayfa
/// yüklemesi ve her yükleme WASM çalışma zamanını baştan başlatıyor. Varsayılan koşuya
/// konsalardı dakikalar eklerlerdi.</para>
/// </summary>
public abstract class ScreenSmokeTestBase : PageTest
{
    private const int TimeoutMs = 60_000;

    /// <summary>Taranacak ekranlar ve her birinin neden listede olduğu.</summary>
    protected abstract (string Route, string Why)[] Screens { get; }

    public override BrowserNewContextOptions ContextOptions() => new()
    {
        // Geliştirme sertifikası kendinden imzalı.
        IgnoreHTTPSErrors = true,
        BaseURL = E2eFixture.ConsoleUrl,
    };

    [SetUp]
    public void EnsureAvailable() => E2eFixture.SkipIfUnavailable();

    /// <summary>
    /// Adresin giriş/hesap ekranı olup olmadığı.
    ///
    /// <para>Yol parçası olarak karşılaştırılıyor: düz <c>Contains("/account")</c>
    /// <c>/ledger/accounts</c> gibi tamamen alakasız ekranları da yakalıyordu.</para>
    /// </summary>
    private static bool IsAccountScreen(string url)
    {
        var path = new Uri(url).AbsolutePath;

        return path.Equals("/account", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/account/", StringComparison.OrdinalIgnoreCase);
    }

    private async Task SignInAsync()
    {
        await Page.GotoAsync("/");
        await Page.GetByPlaceholder("ornek@eposta.com").FillAsync(E2eFixture.Email);
        await Page.Locator("input[type=password]").FillAsync(E2eFixture.Password);
        await Page.Locator("button[type=submit]").ClickAsync();

        await Page.WaitForURLAsync(url => !IsAccountScreen(url), new() { Timeout = TimeoutMs });
    }

    /// <summary>
    /// Tek ekranı açar. Sorun yoksa <see langword="null"/>, varsa nedeni döner.
    /// </summary>
    private async Task<string?> OpenAsync(string route)
    {
        try
        {
            await Page.GotoAsync(route, new() { Timeout = TimeoutMs });

            // Uygulama kabuğunun gelmesi bekleniyor. Bu bekleme testin içi boş kalmasına
            // karşı: WASM açılışı bitmeden bakılan Blazor hata kabuğu her zaman gizlidir,
            // yani hiç render olmamış bir sayfa da "geçti" görünürdü. İlk denemede tam
            // olarak bu olmuştu — kaldırmayın.
            var main = Page.Locator(".mud-main-content");
            await main.WaitForAsync(new() { Timeout = TimeoutMs });

            if (await Page.Locator("#blazor-error-ui").IsVisibleAsync())
                return "Blazor hata kabuğu açıldı";

            // Oturum düştüyse uygulama girişe geri atar; o hâlde ekranı hiç görmemiş
            // oluruz ama düzen kabuğu yine gelir ve test geçmiş görünürdü.
            if (IsAccountScreen(Page.Url))
                return $"girişe geri atıldı: {Page.Url}";

            // Düzen kabuğu (.mud-main-content) sayfa bileşeni hiçbir şey basmasa da render
            // oluyor; yalnızca ona bakmak bomboş bir ekranı "geçti" sayardı. İçerikte gözle
            // görülür bir şey olduğu da doğrulanıyor.
            var content = (await main.InnerTextAsync()).Trim();

            if (content.Length < 40)
                return $"ekran boş geldi ({content.Length} karakter)";

            return null;
        }
        catch (Exception ex)
        {
            var message = ex.Message.Split('\n')[0];

            // Playwright zaman aşımı için ayrı bir tip fırlatmıyor; mesajdan ayırt ediliyor.
            return message.Contains("Timeout", StringComparison.OrdinalIgnoreCase)
                ? $"{TimeoutMs / 1000} sn içinde açılmadı"
                : message;
        }
    }

    /// <summary>
    /// Grubu gezer; açılmayan ekranları ve sunucu hatalarını topluca raporlar.
    /// </summary>
    protected async Task SweepAsync()
    {
        var serverErrors = new List<string>();
        var current = "";

        // Sunucu hatası ekranda görünmeyebilir; ağ trafiğinden yakalanıyor.
        Page.Response += (_, response) =>
        {
            if (response.Status >= 500
                && response.Url.Contains("/int/v1", StringComparison.OrdinalIgnoreCase))
                serverErrors.Add($"{current} → {response.Status} {response.Url}");
        };

        await SignInAsync();

        var failures = new StringBuilder();
        var opened = 0;

        foreach (var (route, why) in Screens)
        {
            current = route;
            var watch = System.Diagnostics.Stopwatch.StartNew();

            var error = await OpenAsync(route);

            // Yalnızca takılmada bir kez daha bakılıyor. Gerekçesi ölçüldü: gruplar tek tek
            // koşarken her ekran ~1 sn'de açılıyor, ama iki grup aynı süreçte arka arkaya
            // koşup geliştirme sunucusu ~27 tam sayfa yüklemesi gördükten sonra tek bir
            // istek 60 sn'yi dolduruyor. Aynı ekran yalnız koşuda 1 sn'de açıldığı için bu,
            // ekranın değil ortamın sorunu. Boş ekran / hata kabuğu / girişe atılma gibi
            // kesin kararlar tekrarlanmıyor; onlar tek denemede rapor ediliyor.
            if (error is not null && error.Contains("açılmadı"))
                error = await OpenAsync(route);

            watch.Stop();

            if (error is null) opened++;
            else failures.AppendLine($"  {route} ({why})\n      {error}");

            // Ekran başına süre, zaman aşımlarının belirli bir ekrandan mı yoksa koşu
            // ilerledikçe biriken yavaşlamadan mı geldiğini ayırt ediyor.
            NUnit.Framework.TestContext.Out.WriteLine(
                $"  {watch.ElapsedMilliseconds,6} ms  {route}");
        }

        NUnit.Framework.TestContext.Out.WriteLine($"Açılan ekran: {opened} / {Screens.Length}");

        foreach (var error in serverErrors) failures.AppendLine($"  {error}");

        Assert.That(failures.ToString(), Is.Empty,
            $"gerçek tarayıcıda açılmayan ekranlar ya da sunucu hatası:\n{failures}");
    }
}
