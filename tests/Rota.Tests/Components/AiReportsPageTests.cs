using System.Text.RegularExpressions;
using Bunit;
using Rota.ClientApp.Pages.Reports;

namespace Rota.Tests.Components;

/// <summary>
/// Akıllı raporlar ekranının soru → cevap yolu.
///
/// <para><b>Neden sayfa seviyesinde:</b> ekranın değeri tek bir bileşende değil zincirde —
/// soru kutusu, istek, yanıtın yorumu ve tablonun birlikte çıkması. Zincirin bir halkası
/// kopunca (yanıt gövdesi okunmaz, tablo çizilmez) sunucu testleri yeşil kalır ama ekran boş
/// görünür.</para>
/// </summary>
[TestFixture]
public sealed class AiReportsPageTests : ComponentTestBase
{
    private const string Answer =
        """
        {
          "success": true,
          "explanation": "Bu haftaki İngiltere teslimlerinde kaç farklı araç kullanıldığı sayıldı.",
          "narrative": "Bu hafta İngiltere'ye 2 farklı araçla toplam 3 teslimat yapıldı.",
          "specJson": { "dataset": "stops", "range": "thisWeek", "measures": ["vehicleCount"] },
          "result": {
            "success": true,
            "dataset": "stops",
            "title": "Duraklar ve teslimatlar",
            "chart": "table",
            "rangeLabel": "bu hafta",
            "truncated": false,
            "columns": [
              { "key": "vehiclePlate", "label": "Araç plakası", "kind": "Text", "isMeasure": false },
              { "key": "stopCount", "label": "Durak sayısı", "kind": "Number", "isMeasure": true }
            ],
            "rows": [["34 ABC 001", 2], ["34 ABC 002", 1]]
          }
        }
        """;

    [Test]
    public async Task Soru_sorulunca_yorum_ve_tablo_gosterilir()
    {
        OnGet("/ai-reports/ask", Answer);

        var cut = Render<AiReports>();

        cut.Find("textarea").Input("Bu hafta kaç aracım İngiltere'ye mal götürdü?");
        await ClickAsync(cut, c => c.FindAll("button").First(b => b.TextContent.Contains("Raporu getir")));

        cut.WaitForAssertion(() =>
            Assert.That(cut.Markup, Does.Contain("2 farklı araçla")), TimeSpan.FromSeconds(5));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Duraklar ve teslimatlar"));
            Assert.That(cut.Markup, Does.Contain("34 ABC 001"), "tablo satırları çizilmeli");
            Assert.That(cut.Markup, Does.Contain("bu hafta"), "hangi dönem sorulduğu görünmeli");
        });
    }

    /// <summary>
    /// Grafik türü seçimi.
    ///
    /// <para><b>Bulunan sorun:</b> <c>ChartOverride="_chart"</c> yazılmıştı. Razor, string
    /// tipli bir parametrede tırnak içini düz metin sayıyor; bileşene alan değeri değil
    /// <c>"_chart"</c> dizesi gidiyordu. Hiçbir türe uymadığı için her seferinde varsayılan
    /// sütun grafiği çiziliyor, düğmeler işlevsiz görünüyordu.</para>
    /// </summary>
    [TestCase(0, "", TestName = "Tablo seçilince grafik çizilmez")]
    [TestCase(2, "mud-chart-line", TestName = "Çizgi seçilince çizgi grafiği gelir")]
    [TestCase(3, "mud-chart-donut", TestName = "Halka seçilince halka grafiği gelir")]
    public async Task Grafik_turu_secimi_cizimi_degistirir(int index, string expected)
    {
        OnGet("/ai-reports/ask", Answer);

        var cut = Render<AiReports>();
        cut.Find("textarea").Input("teslimat dağılımı");
        await ClickAsync(cut, c => c.FindAll("button").First(b => b.TextContent.Contains("Raporu getir")));
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("34 ABC 001")), TimeSpan.FromSeconds(5));

        await ClickAsync(cut, c => c.FindAll(".mud-toggle-item")[index]);

        var kind = Regex.Match(cut.Markup, @"mud-chart-(bar|line|donut|pie)\b").Value;
        Assert.That(kind, Is.EqualTo(expected));
    }

    [Test]
    public async Task Grafik_dugmeleri_turkce_etiketli()
    {
        OnGet("/ai-reports/ask", Answer);

        var cut = Render<AiReports>();
        cut.Find("textarea").Input("teslimat dağılımı");
        await ClickAsync(cut, c => c.FindAll("button").First(b => b.TextContent.Contains("Raporu getir")));
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("34 ABC 001")), TimeSpan.FromSeconds(5));

        // Etiketler ham anahtar ("bar", "donut") olarak görünüyordu: MudToggleItem'da "Icon"
        // diye bir parametre yok, verilen değer sessizce HTML özniteliğine düşüyordu.
        Assert.That(
            cut.FindAll(".mud-toggle-item").Select(i => i.TextContent.Trim()),
            Is.EqualTo(new[] { "Tablo", "Sütun", "Çizgi", "Halka" }));
    }

    [Test]
    public void Ilk_acilista_ornek_sorular_gosterilir()
    {
        var cut = Render<AiReports>();

        // Boş bir ekran "ne sorabilirim" sorusunu cevaplamıyor; örnekler o yüzden var.
        Assert.That(cut.Markup, Does.Contain("Örnek sorular"));
        Assert.That(cut.Markup, Does.Contain("İngiltere"));
    }

    [Test]
    public async Task Netlestirme_istendiginde_kullaniciya_sorulur()
    {
        OnGet("/ai-reports/ask",
            """{"success":false,"clarification":"Hangi dönemi kastediyorsunuz — bu ay mı, bu yıl mı?"}""");

        var cut = Render<AiReports>();

        cut.Find("textarea").Input("en iyiler");
        await ClickAsync(cut, c => c.FindAll("button").First(b => b.TextContent.Contains("Raporu getir")));

        // Anlaşılmayan soruya boş tablo göstermek yerine ne eksik olduğu söylenmeli.
        cut.WaitForAssertion(() =>
            Assert.That(cut.Markup, Does.Contain("Hangi dönemi kastediyorsunuz")), TimeSpan.FromSeconds(5));
    }
}
