using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Pricing;

namespace Rota.Tests.Pricing;

[TestFixture]
public sealed class PricingEngineTests
{
    private static ServiceRate Rate(RateCalculationMethod method, long? baseFee = null, long? perUnit = null, string? unit = "km")
        => ServiceRate.Create("Test", method, baseFee, perUnit, unit);

    [Test]
    public void FixedRate_returns_base_fee()
    {
        var q = PricingEngine.Calculate(Rate(RateCalculationMethod.FixedRate, baseFee: 5000), new QuoteInput());
        Assert.That(q.Total, Is.EqualTo(5000));
    }

    [Test]
    public void PerMeter_adds_distance_fee_in_km()
    {
        // taban 2000 kuruş + 100 kuruş/km × 10km (10000 m) = 3000
        var q = PricingEngine.Calculate(
            Rate(RateCalculationMethod.PerMeter, baseFee: 2000, perUnit: 100, unit: "km"),
            new QuoteInput(DistanceMeters: 10_000));
        Assert.That(q.Total, Is.EqualTo(3000));
    }

    [Test]
    public void PerDrop_multiplies_by_drop_count()
    {
        // taban 1000 + 500/durak × 3 = 2500
        var q = PricingEngine.Calculate(
            Rate(RateCalculationMethod.PerDrop, baseFee: 1000, perUnit: 500),
            new QuoteInput(DropCount: 3));
        Assert.That(q.Total, Is.EqualTo(2500));
    }

    [Test]
    public void MultiZone_picks_matching_distance_tier_else_fallback()
    {
        var rate = Rate(RateCalculationMethod.MultiZoneDistance, baseFee: 1000);
        var fees = new[]
        {
            ServiceRateFee.Create(rate.Id, 2000, min: 0, max: 5),
            ServiceRateFee.Create(rate.Id, 4000, min: 5, max: 20),
            ServiceRateFee.Create(rate.Id, 9000, isFallback: true),
        };

        Assert.Multiple(() =>
        {
            // 10 km → ikinci kademe (4000) + taban 1000 = 5000
            Assert.That(PricingEngine.Calculate(rate, new QuoteInput(DistanceMeters: 10_000), fees).Total, Is.EqualTo(5000));
            // 50 km → kademe yok → fallback 9000 + 1000 = 10000
            Assert.That(PricingEngine.Calculate(rate, new QuoteInput(DistanceMeters: 50_000), fees).Total, Is.EqualTo(10_000));
        });
    }

    [Test]
    public void Parcel_sums_matching_weight_tiers()
    {
        var rate = Rate(RateCalculationMethod.Parcel, baseFee: 500);
        var parcelFees = new[]
        {
            ServiceRateParcelFee.Create(rate.Id, 300, maxWeight: 5),
            ServiceRateParcelFee.Create(rate.Id, 700, maxWeight: 20),
        };
        var input = new QuoteInput(Parcels: [new ParcelWeight(Weight: 3), new ParcelWeight(Weight: 15)]);

        // taban 500 + 300 (3kg) + 700 (15kg) = 1500
        Assert.That(PricingEngine.Calculate(rate, input, parcelFees: parcelFees).Total, Is.EqualTo(1500));
    }

    [Test]
    public void Cod_flat_and_percent_are_added_as_lines()
    {
        var flat = Rate(RateCalculationMethod.FixedRate, baseFee: 1000);
        flat.ConfigureCod("flat", flatFee: 250, percent: null);
        var qFlat = PricingEngine.Calculate(flat, new QuoteInput(CodAmount: 10_000));
        Assert.That(qFlat.Total, Is.EqualTo(1250));

        var pct = Rate(RateCalculationMethod.FixedRate, baseFee: 1000);
        pct.ConfigureCod("percent", flatFee: null, percent: 2.0); // %2 × 10000 = 200
        var qPct = PricingEngine.Calculate(pct, new QuoteInput(CodAmount: 10_000));
        Assert.That(qPct.Total, Is.EqualTo(1200));
    }

    [Test]
    public void Peak_percent_applies_within_window()
    {
        var rate = Rate(RateCalculationMethod.FixedRate, baseFee: 1000);
        rate.ConfigurePeakHours("percent", flatFee: null, percent: 50, start: new TimeOnly(17, 0), end: new TimeOnly(20, 0));

        var inWindow = new QuoteInput(At: new DateTime(2026, 1, 1, 18, 0, 0, DateTimeKind.Utc));
        var outWindow = new QuoteInput(At: new DateTime(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc));

        Assert.Multiple(() =>
        {
            Assert.That(PricingEngine.Calculate(rate, inWindow).Total, Is.EqualTo(1500));  // +%50
            Assert.That(PricingEngine.Calculate(rate, outWindow).Total, Is.EqualTo(1000)); // pencere dışı
        });
    }

    [Test]
    public void Breakdown_lists_each_fee_line()
    {
        var rate = Rate(RateCalculationMethod.FixedRate, baseFee: 1000);
        rate.ConfigureCod("flat", 250, null);
        var q = PricingEngine.Calculate(rate, new QuoteInput(CodAmount: 5000));
        Assert.Multiple(() =>
        {
            Assert.That(q.Lines.Select(l => l.Code), Does.Contain("BASE").And.Contain("COD"));
            Assert.That(q.Currency, Is.EqualTo("TRY"));
        });
    }
}
