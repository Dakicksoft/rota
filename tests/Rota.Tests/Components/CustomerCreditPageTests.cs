using Bunit;
using Rota.ClientApp.Pages.Contacts;

namespace Rota.Tests.Components;

/// <summary>
/// Cari risk ekranı — render davranışı.
///
/// <para>Bu ekranda bu oturumda gerçek bir hata bulunmuştu: risk yabancı para faturasını
/// lira sayıyordu ve limitini 4,7 kat aşmış müşteri "%62,5 dolu" görünüyordu. Hata birim
/// testinden görünmüyordu; ekranı açınca görünüyordu.</para>
/// </summary>
[TestFixture]
public sealed class CustomerCreditPageTests : ComponentTestBase
{
    private const string Watchlist = """
    [
      {
        "customerId": "019fe29c-0000-7000-8000-000000000001",
        "name": "Zeynep Kaya",
        "creditLimit": 10000000,
        "paymentTermDays": 30,
        "billingStatus": "Current",
        "decision": "RequireApproval",
        "reason": "Kredi limiti aşılıyor.",
        "exposure": 47143750,
        "available": -37143750,
        "utilizationPercent": 471.4,
        "openBalance": 47143750,
        "overdueBalance": 1800000,
        "overdueInvoiceCount": 1,
        "oldestOverdueDays": 32
      }
    ]
    """;

    [Test]
    public void Ekran_hatasiz_render_oluyor()
    {
        OnGet("credit/watchlist", Watchlist);

        var page = Render<CustomerCredit>();

        Assert.That(page.Markup, Does.Contain("Cari Risk"));
    }

    [Test]
    public void Risk_ve_doluluk_ekranda_gorunuyor()
    {
        OnGet("credit/watchlist", Watchlist);

        var markup = Render<CustomerCredit>().Markup;

        Assert.Multiple(() =>
        {
            Assert.That(markup, Does.Contain("Zeynep Kaya"));
            Assert.That(markup, Does.Contain("471.437,50"), "risk yerel para karşılığıyla");
            Assert.That(markup, Does.Contain("471,4"), "doluluk yüzdesi");
        });
    }

    [Test]
    public void Limit_asiminda_kalan_negatif_gosteriliyor()
    {
        // Limitini aşmış müşteride "kalan" pozitif görünürse operatör boşluk olduğunu sanır.
        OnGet("credit/watchlist", Watchlist);

        var markup = Render<CustomerCredit>().Markup;

        Assert.That(markup, Does.Contain("-371.437,50"));
    }

    [Test]
    public void Bos_listede_ekran_patlamiyor()
    {
        // Varsayılan sahte cevap boş dizi; yeni kurulumda ekran böyle açılıyor.
        var page = Render<CustomerCredit>();

        Assert.That(page.Markup, Does.Contain("Cari Risk"));
    }
}
