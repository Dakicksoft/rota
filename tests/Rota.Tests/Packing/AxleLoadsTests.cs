using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

/// <summary>Gerçek aks geometrisiyle moment dengesi, çekici paylaşımı ve dingil bölgeleri.</summary>
[TestFixture]
public sealed class AxleLoadsTests
{
    private static readonly Dimensions3D Bay = new(13_600, 2_450, 2_700);

    private static PlacedItem Block(int x, int length, double kg) =>
        new(Guid.NewGuid(), "Yük", new Position3D(x, 0, 0), new Dimensions3D(length, 2_400, 1_000), kg, 0);

    private static CargoBaySpec Spec(AxleProfile? axles, int? maxFront = null, int? maxRear = null) => new()
    {
        Bay = Bay, MaxPayloadKg = 24_000, MaxFrontAxleLoadKg = maxFront, MaxRearAxleLoadKg = maxRear, Axles = axles,
    };

    [Test]
    public void Load_over_the_rear_axles_puts_nothing_on_the_kingpin()
    {
        var axles = new AxleProfile { FrontSupportMm = 1_600, RearSupportMm = 9_600 };

        var (front, rear) = AxleLoads.Reactions(axles, [Block(9_000, 1_200, 5_000)]);

        Assert.Multiple(() =>
        {
            Assert.That(front, Is.EqualTo(0).Within(0.001));
            Assert.That(rear, Is.EqualTo(5_000).Within(0.001));
        });
    }

    [Test]
    public void Load_behind_the_rear_axle_lifts_the_front()
    {
        var axles = new AxleProfile { FrontSupportMm = 0, RearSupportMm = 4_000, FrontTareKg = 300, RearTareKg = 800 };

        // Merkez arka aksın 1 m arkasında: 2.000 kg × 1/4 = 500 kg ön aksı kaldırır; dara 300 kg.
        var report = AxleLoads.Compute(Spec(axles), [Block(4_500, 1_000, 2_000)])!;

        var front = report.Points.Single(p => p.Key == "front");
        Assert.Multiple(() =>
        {
            Assert.That(front.LoadKg, Is.EqualTo(-500));
            Assert.That(front.GrossKg, Is.EqualTo(-200));
            Assert.That(front.IsOver, Is.True, "havaya kalkan ön mesnet sınır dışıdır");
            Assert.That(report.IsValid, Is.False);
        });
    }

    [Test]
    public void Kingpin_load_is_shared_between_the_tractor_axles_and_sums_to_the_gross_weight()
    {
        var axles = CargoBodyPresets.Find(CargoBodyType.SemiTrailerStandard)!.Axles!;

        var report = AxleLoads.Compute(Spec(axles, 8_000, 18_000), [Block(0, 13_600, 24_000)])!;

        double Gross(string key) => report.Points.Single(p => p.Key == key).GrossKg;
        Assert.Multiple(() =>
        {
            Assert.That(Gross("tractorFront") + Gross("tractorRear") + Gross("rear"), Is.EqualTo(Gross("total")).Within(0.5));
            Assert.That(Gross("total"), Is.EqualTo(24_000 + 6_500 + 7_600).Within(0.5));
            Assert.That(report.IsValid, Is.True, "tam ve eşit yayılmış yük tipik tırda sınır içindedir");
        });
    }

    [Test]
    public void Short_heavy_load_at_the_nose_suggests_the_smallest_shift_that_fits()
    {
        var axles = CargoBodyPresets.Find(CargoBodyType.SemiTrailerStandard)!.Axles!;
        var spec = Spec(axles, 8_000, 18_000);

        var report = AxleLoads.Compute(spec, [Block(0, 6_000, 20_000)])!;

        Assert.That(report.IsValid, Is.False);
        Assert.That(report.SuggestedShiftMm, Is.Not.Null);
        var shift = report.SuggestedShiftMm!.Value;
        Assert.Multiple(() =>
        {
            Assert.That(AxleLoads.Compute(spec, [Block(shift, 6_000, 20_000)])!.IsValid, Is.True);
            Assert.That(AxleLoads.Compute(spec, [Block(shift - 100, 6_000, 20_000)])!.IsValid, Is.False);
        });
    }

    [Test]
    public async Task Engine_moves_a_heavy_block_back_instead_of_spreading_it_out()
    {
        var axles = CargoBodyPresets.Find(CargoBodyType.SemiTrailerStandard)!.Axles!;
        var pallets = new CargoItemInput
        {
            Id = Guid.NewGuid(), Label = "Palet", Dimensions = new Dimensions3D(1_200, 800, 1_000),
            WeightKg = 1_400, Quantity = 14, StackingRule = StackingRule.NotStackable,
        };

        var result = await new ExtremePointBinPackingEngine().PackAsync(
            new BinPackingRequest(Spec(axles, 8_000, 18_000), [pallets]));

        var front = result.PlacedItems.Min(p => p.Position.X);
        var back = result.PlacedItems.Max(p => p.Position.X + p.OrientedDimensions.LengthMm);
        Assert.Multiple(() =>
        {
            Assert.That(result.UnplacedItems, Is.Empty);
            Assert.That(result.IsAxleBalanceValid, Is.True);
            Assert.That(front, Is.GreaterThan(0), "blok burundan geri çekilir");
            Assert.That(back - front, Is.LessThanOrEqualTo(6_000), "blok sıkı kalır");
        });
    }

    [Test]
    public void Zones_split_an_item_by_the_length_it_covers()
    {
        var axles = new AxleProfile
        {
            FrontSupportMm = 1_600, RearSupportMm = 9_300,
            Zones = [new AxleZone(4_000, 1_000), new AxleZone(9_600, 20_000)],
        };

        var report = AxleLoads.Compute(Spec(axles), [Block(3_000, 4_000, 6_000)])!;

        Assert.Multiple(() =>
        {
            Assert.That(report.Zones.Select(z => z.LoadKg), Is.EqualTo(new[] { 1_500d, 4_500d }));
            Assert.That(report.Zones.Select(z => z.IsOver), Is.EqualTo(new[] { true, false }));
            Assert.That(report.IsValid, Is.False);
        });
    }

    [Test]
    public void Zone_lengths_must_add_up_to_the_bay()
    {
        var axles = new AxleProfile { FrontSupportMm = 1_600, RearSupportMm = 9_300, Zones = [new AxleZone(5_000, 9_000)] };

        Assert.Multiple(() =>
        {
            Assert.That(axles.Validate(13_600), Does.Contain("kasa boyuna"));
            Assert.That((axles with { Zones = [] }).Validate(13_600), Is.Null);
            Assert.That((axles with { Zones = [], RearSupportMm = 2_000 }).Validate(13_600), Is.Not.Null);
        });
    }

    [Test]
    public void Every_preset_profile_is_valid_and_carries_its_full_payload_when_spread_evenly()
    {
        foreach (var preset in CargoBodyPresets.All.Where(p => p.Axles is not null))
        {
            var spec = new CargoBaySpec
            {
                Bay = preset.CargoBay, MaxPayloadKg = preset.MaxPayloadKg,
                MaxFrontAxleLoadKg = preset.MaxFrontAxleLoadKg, MaxRearAxleLoadKg = preset.MaxRearAxleLoadKg,
                Axles = preset.Axles,
            };
            var full = new PlacedItem(Guid.NewGuid(), "Tam yük", new Position3D(0, 0, 0), preset.CargoBay, preset.MaxPayloadKg, 0);

            Assert.That(preset.Axles!.Validate(preset.CargoBay.LengthMm), Is.Null, preset.Name);
            Assert.That(AxleLoads.Compute(spec, [full])!.IsValid, Is.True, preset.Name);
        }
    }

    [Test]
    public void Without_a_profile_the_simple_lever_model_still_applies()
    {
        var (front, rear, valid) = PlacementRules.ComputeAxleBalance(Spec(null), [Block(0, 13_600, 10_000)]);

        Assert.That((front, rear, valid), Is.EqualTo((5_000d, 5_000d, true)));
    }
}
