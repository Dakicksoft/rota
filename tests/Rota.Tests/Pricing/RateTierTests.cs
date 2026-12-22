using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Pricing;

namespace Rota.Tests.Pricing;

/// <summary>
/// Kademeli fiyatlandırma: mesafe/bölge kademesi ve koli kademesi.
///
/// <para>Bu iki yöntem tutarı ayrı satır tablolarından alıyor (<see cref="ServiceRateFee"/>,
/// <see cref="ServiceRateParcelFee"/>) ve ekranda hiç düzenlenemiyordu. Editör eklenirken
/// asıl mesele davranışın <b>sessiz</b> tuzaklarıydı: uymayan mesafe, çakışan aralık, eksik
/// varsayılan. Hepsi fiyatı hatasız ama yanlış çıkarıyor.</para>
/// </summary>
[TestFixture]
public sealed class RateTierTests
{
    private static ServiceRate Zoned(long baseKurus = 50_00) =>
        ServiceRate.Create("Kademeli", RateCalculationMethod.MultiZoneDistance,
            baseFee: baseKurus, perUnitType: "km");

    private static ServiceRateFee Tier(Guid rateId, long fee, double? min, double? max,
        int priority = 0, bool fallback = false) =>
        ServiceRateFee.Create(rateId, fee, min, max, priority: priority, isFallback: fallback);

    // ── Mesafe kademesi ─────────────────────────────────────────────────────

    [Test]
    public void Mesafe_dustugu_kademeden_fiyatlaniyor()
    {
        var rate = Zoned();
        List<ServiceRateFee> tiers =
        [
            Tier(rate.Id, 20_00, 0, 10),
            Tier(rate.Id, 45_00, 10.01, 50),
        ];

        var yakin = PricingEngine.Calculate(rate, new QuoteInput(DistanceMeters: 5_000), tiers);
        var uzak = PricingEngine.Calculate(rate, new QuoteInput(DistanceMeters: 30_000), tiers);

        Assert.Multiple(() =>
        {
            Assert.That(yakin.Total, Is.EqualTo(70_00), "50 taban + 20 kademe");
            Assert.That(uzak.Total, Is.EqualTo(95_00), "50 taban + 45 kademe");
        });
    }

    [Test]
    public void Hicbir_kademeye_uymayan_mesafe_taban_ucrete_dusuyor()
    {
        // Diyalog bunu uyarı olarak gösteriyor: kullanıcı kapsadığını sandığı mesafede
        // eksik fatura keserdi.
        var rate = Zoned();
        List<ServiceRateFee> tiers = [Tier(rate.Id, 20_00, 0, 10)];

        var quote = PricingEngine.Calculate(rate, new QuoteInput(DistanceMeters: 100_000), tiers);

        Assert.That(quote.Total, Is.EqualTo(50_00), "yalnızca taban");
    }

    [Test]
    public void Varsayilan_kademe_uymayan_mesafeyi_yakaliyor()
    {
        var rate = Zoned();
        List<ServiceRateFee> tiers =
        [
            Tier(rate.Id, 20_00, 0, 10),
            Tier(rate.Id, 90_00, null, null, fallback: true),
        ];

        var quote = PricingEngine.Calculate(rate, new QuoteInput(DistanceMeters: 100_000), tiers);

        Assert.That(quote.Total, Is.EqualTo(140_00), "50 taban + 90 varsayılan");
    }

    [Test]
    public void Sinirlar_iki_uctan_da_dahil()
    {
        // 0–10 ve 10–20 kademeleri 10 km'de ikisi birden uyar; diyalog çakışmayı
        // uyarıyor, burada davranış sabitleniyor.
        var rate = Zoned();
        List<ServiceRateFee> tiers = [Tier(rate.Id, 20_00, 0, 10)];

        var tamSinirda = PricingEngine.Calculate(rate, new QuoteInput(DistanceMeters: 10_000), tiers);

        Assert.That(tamSinirda.Total, Is.EqualTo(70_00), "10 km üst sınıra dahil");
    }

    [Test]
    public void Cakisan_araliklarda_yuksek_oncelik_kazaniyor()
    {
        var rate = Zoned();
        List<ServiceRateFee> tiers =
        [
            Tier(rate.Id, 20_00, 0, 20, priority: 0),
            Tier(rate.Id, 35_00, 5, 15, priority: 10),
        ];

        var quote = PricingEngine.Calculate(rate, new QuoteInput(DistanceMeters: 10_000), tiers);

        Assert.That(quote.Total, Is.EqualTo(85_00), "öncelikli kademe seçilmeli");
    }

    [Test]
    public void Kademe_yoksa_taban_ucret_kesiliyor()
    {
        var rate = Zoned();

        Assert.That(PricingEngine.Calculate(rate, new QuoteInput(DistanceMeters: 10_000)).Total,
            Is.EqualTo(50_00));
    }

    // ── Koli kademesi ───────────────────────────────────────────────────────

    private static ServiceRate Parcelled(long baseKurus = 50_00) =>
        ServiceRate.Create("Koli", RateCalculationMethod.Parcel, baseFee: baseKurus);

    [Test]
    public void Her_koli_kendi_kademesiyle_toplaniyor()
    {
        var rate = Parcelled();
        List<ServiceRateParcelFee> tiers =
        [
            ServiceRateParcelFee.Create(rate.Id, 20_00, size: "small"),
            ServiceRateParcelFee.Create(rate.Id, 40_00, size: "large"),
        ];

        var quote = PricingEngine.Calculate(rate,
            new QuoteInput(Parcels: [new ParcelWeight(Size: "small"), new ParcelWeight(Size: "large")]),
            parcelFees: tiers);

        Assert.That(quote.Total, Is.EqualTo(110_00), "50 taban + 20 + 40");
    }

    [Test]
    public void Agirlik_en_dar_uyan_kademeden_fiyatlaniyor()
    {
        var rate = Parcelled(0);
        List<ServiceRateParcelFee> tiers =
        [
            ServiceRateParcelFee.Create(rate.Id, 10_00, maxWeight: 5, weightUnit: "kg"),
            ServiceRateParcelFee.Create(rate.Id, 30_00, maxWeight: 20, weightUnit: "kg"),
        ];

        var quote = PricingEngine.Calculate(rate,
            new QuoteInput(Parcels: [new ParcelWeight(Weight: 3)]), parcelFees: tiers);

        Assert.That(quote.Total, Is.EqualTo(10_00), "3 kg, 5 kg kademesine girmeli");
    }

    [Test]
    public void Koli_bilgisi_yoksa_yalnizca_taban_kesiliyor()
    {
        // Kademeli tarifede koli girilmezse fiyat sessizce tabana düşüyor.
        var rate = Parcelled();
        List<ServiceRateParcelFee> tiers = [ServiceRateParcelFee.Create(rate.Id, 20_00, size: "small")];

        var quote = PricingEngine.Calculate(rate, new QuoteInput(Parcels: null), parcelFees: tiers);

        Assert.That(quote.Total, Is.EqualTo(50_00));
    }

    [Test]
    public void Boyut_agirliktan_once_geliyor()
    {
        var rate = Parcelled(0);
        List<ServiceRateParcelFee> tiers =
        [
            ServiceRateParcelFee.Create(rate.Id, 99_00, size: "large"),
            ServiceRateParcelFee.Create(rate.Id, 10_00, maxWeight: 100, weightUnit: "kg"),
        ];

        var quote = PricingEngine.Calculate(rate,
            new QuoteInput(Parcels: [new ParcelWeight(Weight: 2, Size: "large")]), parcelFees: tiers);

        Assert.That(quote.Total, Is.EqualTo(99_00), "boyut eşleşmesi öncelikli");
    }
}
