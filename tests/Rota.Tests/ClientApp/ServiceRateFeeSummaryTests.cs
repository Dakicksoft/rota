using Rota.ClientApp.Services.FleetOps;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Pricing;

namespace Rota.Tests.ClientApp;

/// <summary>
/// Tarife ekranındaki ücret metni.
///
/// <para><b>Bulunan hata:</b> ekran yalnızca taban ücreti basıyordu. "Şehir İçi Standart"
/// tarifesi 30,00 TRY görünüyor ama metre başına 1 kuruş da alıyordu; 20 km'lik teslimatta
/// gerçek tutar 230,00 TRY'ydi. Operatör bu ekrana bakıp müşteriye fiyat teyit ettiğinde
/// gerçeğin çok altında bir rakam söylüyordu.</para>
///
/// <para>Testler metnin <see cref="PricingEngine"/> ile aynı alanları anlattığını
/// sabitliyor: motor bir alanı hesaba katıyorsa ekran onu göstermek zorunda.</para>
/// </summary>
[TestFixture]
public sealed class ServiceRateFeeSummaryTests
{
    private static ServiceRateDto Dto(
        string method, long? baseFee, long? perUnitFee = null, string? perUnitType = null) =>
        new(Guid.NewGuid(), "rate_x", "Test", "delivery", method,
            baseFee, perUnitFee, perUnitType, "TRY", false, false, null);

    [Test]
    public void Mesafe_basina_ucret_gizlenmiyor()
    {
        // Seed'deki gerçek tarife: 30 TL taban + metre başına 1 kuruş.
        var summary = Dto("PerMeter", 3_000, 1, "m").FeeSummary;

        Assert.That(summary, Is.EqualTo("30,00 TRY + 10,00 TRY/km"));
    }

    [Test]
    public void Ekrandaki_metin_motorun_hesabiyla_ortusuyor()
    {
        // Ekran "30,00 TRY + 10,00 TRY/km" diyorsa, 20 km'de 230 TL çıkmalı. İkisi
        // ayrışırsa ekran yalan söylüyor demektir.
        var rate = ServiceRate.Create(
            "Şehir İçi Standart", RateCalculationMethod.PerMeter,
            baseFee: 3_000, perUnitFee: 1, perUnitType: "m");

        var quote = PricingEngine.Calculate(rate, new QuoteInput(DistanceMeters: 20_000, DropCount: 1));

        Assert.Multiple(() =>
        {
            Assert.That(Dto("PerMeter", 3_000, 1, "m").FeeSummary,
                Is.EqualTo("30,00 TRY + 10,00 TRY/km"));

            // 30 TL taban + 20 km × 10 TL
            Assert.That(quote.Total, Is.EqualTo(23_000));
        });
    }

    [Test]
    public void Sabit_ucrette_tek_tutar_yaziliyor()
    {
        Assert.That(Dto("FixedRate", 25_000).FeeSummary, Is.EqualTo("250,00 TRY"));
    }

    [Test]
    public void Durak_basina_ucret_yaziliyor()
    {
        Assert.That(Dto("PerDrop", 3_000, 1_500).FeeSummary,
            Is.EqualTo("30,00 TRY + 15,00 TRY/durak"));
    }

    [TestCase("MultiZoneDistance", "30,00 TRY + mesafe kademesi")]
    [TestCase("FreightMatrix", "30,00 TRY + navlun matrisi")]
    [TestCase("Parcel", "30,00 TRY + koli kademesi")]
    public void Kademeye_dayanan_yontemler_bunu_soyluyor(string method, string expected)
    {
        // Tutar kademe satırlarından geliyor; tek bir sayı yazmak yanıltırdı.
        Assert.That(Dto(method, 3_000).FeeSummary, Is.EqualTo(expected));
    }

    [Test]
    public void Koli_yonteminde_taban_ucret_gizlenmiyor()
    {
        // Önce "koli kademesi" yazılıyor, taban gizleniyordu. Oysa motor tabanı da
        // kesiyor (ParcelFeeTotal: baseFee + sum) — gizlemek, düzeltmeye çalışılan
        // hatanın aynısıydı.
        var rate = ServiceRate.Create("Koli", RateCalculationMethod.Parcel, baseFee: 50_00);

        var quote = PricingEngine.Calculate(
            rate,
            new QuoteInput(Parcels: [new ParcelWeight(Size: "small"), new ParcelWeight(Size: "large")]),
            parcelFees:
            [
                ServiceRateParcelFee.Create(rate.Id, fee: 20_00, size: "small"),
                ServiceRateParcelFee.Create(rate.Id, fee: 40_00, size: "large"),
            ]);

        Assert.Multiple(() =>
        {
            Assert.That(quote.Total, Is.EqualTo(110_00), "50 taban + 20 + 40");
            Assert.That(Dto("Parcel", 50_00).FeeSummary, Does.StartWith("50,00 TRY"));
        });
    }

    [Test]
    public void Taban_ucret_yoksa_tire_yaziliyor()
    {
        Assert.That(Dto("FixedRate", null).FeeSummary, Is.EqualTo("—"));
    }

    [Test]
    public void Kilometre_olarak_saklanan_ucret_cevrilmiyor()
    {
        // Yalnızca metre okunaksız olduğu için çevriliyor; km zaten okunur.
        Assert.That(Dto("PerMeter", 3_000, 1_000, "km").FeeSummary,
            Is.EqualTo("30,00 TRY + 10,00 TRY/km"));
    }
}
