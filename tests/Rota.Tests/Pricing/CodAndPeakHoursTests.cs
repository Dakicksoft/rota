using Rota.ClientApp.Services.FleetOps;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Pricing;

namespace Rota.Tests.Pricing;

/// <summary>
/// Kapıda ödeme (COD) ve yoğun saat ücretleri.
///
/// <para><b>Kapıda ödeme</b> alıcının malı teslim alırken ödediği para; kurye bunu satıcı
/// adına tahsil eder. Tarifedeki COD ücreti <b>tahsil edilen para değil</b>, tahsilat
/// hizmetinin bedelidir ve navlunun üzerine eklenir. Yüzde seçilirse oran <b>tahsil edilen
/// tutar</b> üzerinden işler.</para>
///
/// <para><b>Yoğun saat</b> ücretinde yüzde ise <b>navlun</b> üzerinden işler — ikisinin
/// tabanı farklı ve karıştırılması yanlış fiyata yol açar. Saat penceresi tanımsızsa ücret
/// her teslimata uygulanır.</para>
///
/// <para>Ekran bu ayarları yalnızca "Var"/"—" olarak gösteriyordu ve hiç düzenletmiyordu;
/// değerler zaten hiçbir uçtan dışarı çıkmıyordu.</para>
/// </summary>
[TestFixture]
public sealed class CodAndPeakHoursTests
{
    private static ServiceRate Flat(long baseKurus = 100_00) =>
        ServiceRate.Create("Test", RateCalculationMethod.FixedRate, baseFee: baseKurus);

    // ── Kapıda ödeme ────────────────────────────────────────────────────────

    [Test]
    public void Cod_yuzdesi_tahsil_edilen_tutar_uzerinden()
    {
        var rate = Flat(100_00);
        rate.ConfigureCod("percent", flatFee: null, percent: 2);

        // 1.000 TL tahsilat → %2 = 20 TL. Navlun (100 TL) üzerinden hesaplansaydı 2 TL olurdu.
        var quote = PricingEngine.Calculate(rate, new QuoteInput(CodAmount: 1_000_00));

        Assert.Multiple(() =>
        {
            Assert.That(quote.Lines.Single(l => l.Code == "COD").Amount, Is.EqualTo(20_00));
            Assert.That(quote.Total, Is.EqualTo(120_00));
        });
    }

    [Test]
    public void Cod_sabit_ucreti_tahsilattan_bagimsiz()
    {
        var rate = Flat(100_00);
        rate.ConfigureCod("flat", flatFee: 15_00, percent: null);

        var az = PricingEngine.Calculate(rate, new QuoteInput(CodAmount: 100_00));
        var cok = PricingEngine.Calculate(rate, new QuoteInput(CodAmount: 10_000_00));

        Assert.That(az.Total, Is.EqualTo(115_00));
        Assert.That(cok.Total, Is.EqualTo(115_00));
    }

    [Test]
    public void Kapida_odeme_yoksa_cod_ucreti_kesilmiyor()
    {
        var rate = Flat(100_00);
        rate.ConfigureCod("flat", flatFee: 15_00, percent: null);

        // Peşin ödenen siparişte tahsilat yok; ücret de olmamalı.
        var quote = PricingEngine.Calculate(rate, new QuoteInput(CodAmount: null));

        Assert.That(quote.Lines.Any(l => l.Code == "COD"), Is.False);
        Assert.That(quote.Total, Is.EqualTo(100_00));
    }

    [Test]
    public void Cod_kaldirilabiliyor()
    {
        // Açma yolu vardı, kapatma yolu yoktu.
        var rate = Flat(100_00);
        rate.ConfigureCod("percent", null, 2);

        rate.ClearCod();

        Assert.Multiple(() =>
        {
            Assert.That(rate.HasCodFee, Is.False);
            Assert.That(rate.CodPercent, Is.Null, "tutar da sıfırlanmalı");
            Assert.That(rate.CodCalculationMethod, Is.Null);
            Assert.That(PricingEngine.Calculate(rate, new QuoteInput(CodAmount: 1_000_00)).Total,
                Is.EqualTo(100_00));
        });
    }

    // ── Yoğun saat ──────────────────────────────────────────────────────────

    [Test]
    public void Yogun_saat_yuzdesi_navlun_uzerinden()
    {
        var rate = Flat(200_00);
        rate.ConfigurePeakHours("percent", null, 25, new TimeOnly(17, 0), new TimeOnly(20, 0));

        var at = new DateTime(2026, 6, 8, 18, 0, 0, DateTimeKind.Utc);
        var quote = PricingEngine.Calculate(rate, new QuoteInput(At: at));

        Assert.That(quote.Lines.Single(l => l.Code == "PEAK").Amount, Is.EqualTo(50_00));
        Assert.That(quote.Total, Is.EqualTo(250_00));
    }

    [Test]
    public void Pencere_disinda_yogun_saat_ucreti_yok()
    {
        var rate = Flat(200_00);
        rate.ConfigurePeakHours("flat", 30_00, null, new TimeOnly(17, 0), new TimeOnly(20, 0));

        var at = new DateTime(2026, 6, 8, 10, 0, 0, DateTimeKind.Utc);

        Assert.That(PricingEngine.Calculate(rate, new QuoteInput(At: at)).Total, Is.EqualTo(200_00));
    }

    [Test]
    public void Pencere_tanimsizsa_her_saat_uygulaniyor()
    {
        // Diyalog bunu uyarı olarak yazıyor; davranışın kendisi burada sabitleniyor.
        var rate = Flat(200_00);
        rate.ConfigurePeakHours("flat", 30_00, null, null, null);

        var gece = new DateTime(2026, 6, 8, 3, 0, 0, DateTimeKind.Utc);

        Assert.That(PricingEngine.Calculate(rate, new QuoteInput(At: gece)).Total, Is.EqualTo(230_00));
    }

    [Test]
    public void Gece_yarisini_asan_pencere_calisiyor()
    {
        var rate = Flat(200_00);
        rate.ConfigurePeakHours("flat", 30_00, null, new TimeOnly(22, 0), new TimeOnly(6, 0));

        var geceYarisiSonrasi = new DateTime(2026, 6, 8, 2, 0, 0, DateTimeKind.Utc);
        var ogle = new DateTime(2026, 6, 8, 12, 0, 0, DateTimeKind.Utc);

        Assert.That(PricingEngine.Calculate(rate, new QuoteInput(At: geceYarisiSonrasi)).Total,
            Is.EqualTo(230_00));
        Assert.That(PricingEngine.Calculate(rate, new QuoteInput(At: ogle)).Total, Is.EqualTo(200_00));
    }

    [Test]
    public void Yogun_saat_kaldirilabiliyor()
    {
        var rate = Flat(200_00);
        rate.ConfigurePeakHours("flat", 30_00, null, new TimeOnly(17, 0), new TimeOnly(20, 0));

        rate.ClearPeakHours();

        Assert.Multiple(() =>
        {
            Assert.That(rate.HasPeakHoursFee, Is.False);
            Assert.That(rate.PeakHoursFlatFee, Is.Null);
            Assert.That(rate.PeakHoursStart, Is.Null);
        });
    }

    // ── Ekrandaki özet ──────────────────────────────────────────────────────

    private static ServiceRateDto Dto(
        bool hasCod = false, string? codMethod = null, long? codFlat = null, double? codPercent = null,
        bool hasPeak = false, string? peakMethod = null, long? peakFlat = null,
        double? peakPercent = null, TimeOnly? start = null, TimeOnly? end = null) =>
        new(Guid.NewGuid(), "rate_x", "Test", "delivery", "FixedRate", 100_00, null, null, "TRY",
            hasCod, hasPeak, null, codMethod, codFlat, codPercent,
            peakMethod, peakFlat, peakPercent, start, end);

    [Test]
    public void Ekran_ozeti_tutari_yaziyor()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Dto().CodSummary, Is.EqualTo("—"));
            Assert.That(Dto(hasCod: true, codMethod: "flat", codFlat: 15_00).CodSummary,
                Is.EqualTo("15,00 TRY"));
            Assert.That(Dto(hasCod: true, codMethod: "percent", codPercent: 2).CodSummary,
                Is.EqualTo("tahsilatın %2'i"));
        });
    }

    [Test]
    public void Ekran_ozeti_yogun_saat_penceresini_yaziyor()
    {
        var sinirli = Dto(hasPeak: true, peakMethod: "flat", peakFlat: 30_00,
            start: new TimeOnly(17, 0), end: new TimeOnly(20, 0));

        var sinirsiz = Dto(hasPeak: true, peakMethod: "percent", peakPercent: 25);

        Assert.Multiple(() =>
        {
            Assert.That(sinirli.PeakSummary, Is.EqualTo("30,00 TRY · 17:00–20:00"));
            Assert.That(sinirsiz.PeakSummary, Is.EqualTo("navlunun %25'i · her saat"),
                "pencere yoksa bunu söylemek şart");
        });
    }
}
