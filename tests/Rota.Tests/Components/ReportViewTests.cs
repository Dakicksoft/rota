using System.Text.Json;
using Bunit;
using Rota.ClientApp.Components.Reporting;
using Rota.ClientApp.Services.FleetOps;

namespace Rota.Tests.Components;

/// <summary>
/// Rapor sonucunun ekrandaki hâli.
///
/// <para><b>Neden ayrı test:</b> sunucu ham değer gönderiyor — para kuruş, mesafe metre,
/// süre saniye. Ölçek dönüşümü istemcide ve tam olarak burada yanlış yapılırsa yönetici
/// 12.500 ₺'lik bir gideri 1.250.000 ₺ olarak okur. Bu, sunucu testlerinden görünmeyen
/// ama faturaya bakan kişinin ilk göreceği hata sınıfı.</para>
/// </summary>
[TestFixture]
public sealed class ReportViewTests : ComponentTestBase
{
    /// <summary>JSON metnini hücre dizisine çevirir; <c>Clone</c> belge kapandıktan sonra da erişilebilsin diye.</summary>
    private static List<List<JsonElement>> Rows(string json)
    {
        using var document = JsonDocument.Parse(json);

        return document.RootElement.EnumerateArray()
            .Select(row => row.EnumerateArray().Select(cell => cell.Clone()).ToList())
            .ToList();
    }

    [Test]
    public void Tek_sayilik_sonuc_buyuk_rakam_olarak_gosterilir()
    {
        var result = new ReportResultDto(
            true, "stops", "Duraklar ve teslimatlar",
            Columns: [new ReportColumnDto("vehicleCount", "Araç sayısı", "Number", true)],
            Rows: Rows("[[7]]"),
            RangeLabel: "bu hafta");

        var cut = Render<ReportView>(p => p.Add(v => v.Result, result));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("7"));
            Assert.That(cut.Markup, Does.Contain("Araç sayısı"));
            Assert.That(cut.Markup, Does.Contain("bu hafta"), "dönem etiketi cevabın parçası");
            Assert.That(cut.FindAll("table"), Is.Empty, "tek sayı için tablo çizilmemeli");
        });
    }

    [Test]
    public void Para_sutunu_kurustan_liraya_cevrilir()
    {
        var result = new ReportResultDto(
            true, "invoices", "Satış faturaları",
            Columns:
            [
                new ReportColumnDto("customerName", "Müşteri", "Text", false),
                new ReportColumnDto("revenue", "Toplam tutar", "Money", true),
            ],
            Rows: Rows("""[["Yıldız Lojistik", 1250000]]"""));

        var cut = Render<ReportView>(p => p.Add(v => v.Result, result));

        Assert.Multiple(() =>
        {
            // 1.250.000 kuruş = 12.500,00 ₺
            Assert.That(cut.Markup, Does.Contain("12.500,00"), "kuruş TL'ye çevrilmemiş");
            Assert.That(cut.Markup, Does.Not.Contain("1250000"), "ham kuruş ekrana basılmamalı");
            Assert.That(cut.Markup, Does.Contain("Yıldız Lojistik"));
        });
    }

    [Test]
    public void Mesafe_ve_sure_okunur_birime_cevrilir()
    {
        var result = new ReportResultDto(
            true, "orders", "Siparişler",
            Columns:
            [
                new ReportColumnDto("status", "Durum", "Text", false),
                new ReportColumnDto("distanceTotal", "Toplam mesafe", "Distance", true),
                new ReportColumnDto("durationTotal", "Toplam süre", "Duration", true),
            ],
            Rows: Rows("""[["Tamamlandı", 250000, 7200]]"""));

        var cut = Render<ReportView>(p => p.Add(v => v.Result, result));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("250,0 km"), "metre kilometreye çevrilmeli");
            Assert.That(cut.Markup, Does.Contain("2,0 saat"), "saniye saate çevrilmeli");
        });
    }

    [Test]
    public void Bos_hucre_cizgiyle_gosterilir()
    {
        var result = new ReportResultDto(
            true, "orders", "Siparişler",
            Columns:
            [
                new ReportColumnDto("driverName", "Sürücü", "Text", false),
                new ReportColumnDto("orderCount", "Sipariş sayısı", "Number", true),
            ],
            Rows: Rows("""[[null, 3]]"""));

        var cut = Render<ReportView>(p => p.Add(v => v.Result, result));

        // Boş hücreyi sıfır göstermek yanlış olurdu: atanmamış sürücü "0 sürücü" değildir.
        Assert.That(cut.Markup, Does.Contain("—"));
    }

    [Test]
    public void Kayit_yoksa_bos_durum_gosterilir()
    {
        var result = new ReportResultDto(
            true, "stops", "Duraklar", Columns: [], Rows: [], RangeLabel: "bu hafta");

        var cut = Render<ReportView>(p => p.Add(v => v.Result, result));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Kayıt bulunamadı"));
            Assert.That(cut.FindAll("table"), Is.Empty);
        });
    }

    [Test]
    public void Basarisiz_sonucta_sebep_gosterilir()
    {
        var result = new ReportResultDto(false, ErrorMessage: "Bu rapor için yetkiniz yok.");

        var cut = Render<ReportView>(p => p.Add(v => v.Result, result));

        Assert.That(cut.Markup, Does.Contain("yetkiniz yok"));
    }

    [Test]
    public void Grafik_secildiginde_cizim_gosterilir()
    {
        var result = new ReportResultDto(
            true, "stops", "Duraklar",
            Columns:
            [
                new ReportColumnDto("country", "Ülke", "Text", false),
                new ReportColumnDto("stopCount", "Durak sayısı", "Number", true),
            ],
            Rows: Rows("""[["İngiltere", 3], ["Almanya", 1]]"""),
            Chart: "bar");

        var cut = Render<ReportView>(p => p
            .Add(v => v.Result, result)
            .Add(v => v.ChartOverride, "bar"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("svg"), Is.Not.Empty, "çubuk grafik çizilmedi");
            Assert.That(cut.FindAll("table"), Is.Not.Empty, "tablo grafiğin yanında kalmalı");
        });
    }

    [Test]
    public void Tablo_secildiginde_grafik_cizilmez()
    {
        var result = new ReportResultDto(
            true, "stops", "Duraklar",
            Columns:
            [
                new ReportColumnDto("country", "Ülke", "Text", false),
                new ReportColumnDto("stopCount", "Durak sayısı", "Number", true),
            ],
            Rows: Rows("""[["İngiltere", 3]]"""),
            Chart: "table");

        var cut = Render<ReportView>(p => p.Add(v => v.Result, result));

        Assert.That(cut.FindAll("svg"), Is.Empty);
    }
}
