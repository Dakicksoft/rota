using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

/// <summary>Kolilerin palete dizilmesi: sınırlar, paylaşım, palet istifi ve otomatik tip seçimi.</summary>
[TestFixture]
public sealed class PalletizerTests
{
    private static readonly IBinPackingEngine Engine =
        new SimulatedAnnealingBinPackingEngine(new PackingSettings(), NullLogger<SimulatedAnnealingBinPackingEngine>.Instance);

    private static readonly CargoBaySpec Trailer = new()
    {
        Bay = new Dimensions3D(13_600, 2_450, 2_700), MaxPayloadKg = 24_000,
    };

    private static readonly PalletType Eur1 = PalletStandards.Find("EUR1")!;

    private static CargoItemInput Box(
        int quantity, int l = 400, int w = 300, int h = 300, double kg = 10, int? stop = null, Guid? order = null,
        StackingRule rule = StackingRule.Stackable) => new()
    {
        Id = Guid.NewGuid(), Label = $"Koli {l}×{w}×{h}", Dimensions = new Dimensions3D(l, w, h), WeightKg = kg,
        Quantity = quantity, DeliverySequence = stop, OrderId = order, StackingRule = rule,
    };

    private static Task<PalletizedLoad> BuildAsync(PalletizingOptions options, params CargoItemInput[] items) =>
        Palletizer.BuildAsync(
            Engine, items, options.FixedType ?? Eur1, options.Normalized(), PackingOptions.Default, Trailer, quick: true, default);

    private static PalletizingOptions Options(
        int maxHeight = 1_344, int? maxLoad = null, int overhang = 0, PalletSharing sharing = PalletSharing.ByStop,
        int tiers = 1, string type = "EUR1") => new()
    {
        TypeCode = type, MaxHeightMm = maxHeight, MaxLoadKg = maxLoad, OverhangMm = overhang, Sharing = sharing, StackTiers = tiers,
    };

    private static void AssertSound(PalletizedLoad load)
    {
        foreach (var pallet in load.Pallets)
        {
            Assert.That(pallet.Items.Max(i => i.Z + i.HeightMm), Is.EqualTo(pallet.HeightMm), pallet.Code);
            Assert.That(pallet.Items.Min(i => i.Z), Is.EqualTo(pallet.Type.HeightMm), pallet.Code);
            Assert.That(pallet.GrossKg, Is.EqualTo(pallet.Items.Sum(i => i.WeightKg) + pallet.Type.TareKg).Within(0.1));
            foreach (var (a, index) in pallet.Items.Select((i, n) => (i, n)))
            {
                Assert.That(a.X >= 0 && a.Y >= 0 && a.X + a.LengthMm <= pallet.LengthMm && a.Y + a.WidthMm <= pallet.WidthMm);
                foreach (var b in pallet.Items.Skip(index + 1))
                    Assert.That(
                        a.X + a.LengthMm <= b.X || b.X + b.LengthMm <= a.X || a.Y + a.WidthMm <= b.Y
                        || b.Y + b.WidthMm <= a.Y || a.Z + a.HeightMm <= b.Z || b.Z + b.HeightMm <= a.Z,
                        $"{pallet.Code} içinde çakışma");
            }
        }
    }

    [Test]
    public async Task Identical_boxes_fill_identical_full_pallets()
    {
        // 1200×800 tabanda 400×300 koliden 8, 1.200 mm yükte 4 kat: palet başına 32.
        var load = await BuildAsync(Options(), Box(70));

        AssertSound(load);
        Assert.That(load.Pallets.Select(p => p.Items.Count), Is.EqualTo(new[] { 32, 32, 6 }));
        Assert.That(load.Pallets[0].FillPercent, Is.EqualTo(100));
        Assert.That(load.Loose, Is.Empty);
    }

    [TestCase(400, 300, 8)]
    [TestCase(600, 400, 4)]
    [TestCase(500, 300, 6)]   // dört blok: tek yönde 4 ya da 5
    [TestCase(380, 260, 9)]
    public async Task Uniform_layer_uses_both_directions(int length, int width, int perLayer)
    {
        var load = await BuildAsync(Options(maxHeight: 444), Box(perLayer, length, width, 300));

        AssertSound(load);
        Assert.That(load.Pallets.Select(p => p.Items.Count), Is.EqualTo(new[] { perLayer }));
    }

    [Test]
    public void Pattern_never_overlaps_or_leaves_the_pallet()
    {
        var spec = new CargoBaySpec { Bay = new Dimensions3D(1_200, 800, 300), MaxPayloadKg = 1_500 };
        for (var l = 150; l <= 800; l += 35)
        for (var w = 100; w <= l; w += 35)
        {
            var layer = PalletPattern.Fill(Box(1, l, w, 300, 1), 1_000, spec);
            Assert.That(layer.All(p => PlacementRules.FitsWithinBay(p.Position, p.OrientedDimensions, spec.Bay)), $"{l}×{w}");
            for (var i = 0; i < layer.Count; i++)
                Assert.That(
                    PlacementRules.Overlaps(layer[i].Position, layer[i].OrientedDimensions, layer.Skip(i + 1).ToList(), 0),
                    Is.False, $"{l}×{w}");
        }
    }

    [Test]
    public async Task Weight_and_height_limits_cap_every_pallet()
    {
        var byWeight = await BuildAsync(Options(maxLoad: 200), Box(50));
        var byHeight = await BuildAsync(Options(maxHeight: 800), Box(50));

        Assert.Multiple(() =>
        {
            Assert.That(byWeight.Pallets.All(p => p.LoadKg <= 200));
            Assert.That(byWeight.Pallets, Has.Count.EqualTo(3));
            Assert.That(byHeight.Pallets.All(p => p.HeightMm <= 800));
            Assert.That(byHeight.Pallets.Sum(p => p.Items.Count), Is.EqualTo(50));
        });
    }

    [Test]
    public async Task Every_box_keeps_its_source_parcel_even_when_kinds_are_merged()
    {
        var parcels = Enumerable.Range(0, 40).Select(_ => Box(1) with { ParcelId = Guid.NewGuid() }).ToArray();

        var load = await BuildAsync(Options(), parcels);

        Assert.That(
            load.Pallets.SelectMany(p => p.Items).Select(i => i.ParcelId),
            Is.EquivalentTo(parcels.Select(p => p.ParcelId)));
    }

    [Test]
    public async Task Sharing_decides_which_boxes_meet_on_a_pallet()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        CargoItemInput[] items = [Box(4, stop: 1, order: first), Box(4, stop: 1, order: second), Box(4, stop: 2, order: second)];

        var byOrder = await BuildAsync(Options(sharing: PalletSharing.ByOrder), items);
        var byStop = await BuildAsync(Options(sharing: PalletSharing.ByStop), items);
        var mixed = await BuildAsync(Options(sharing: PalletSharing.Mixed), items);

        Assert.Multiple(() =>
        {
            Assert.That(byOrder.Pallets, Has.Count.EqualTo(3));
            Assert.That(byOrder.Pallets.All(p => p.OrderId is not null));
            Assert.That(byStop.Pallets.Select(p => p.DeliverySequence), Is.EqualTo(new int?[] { 1, 2 }));
            Assert.That(mixed.Pallets, Has.Count.EqualTo(1));
            Assert.That(mixed.Pallets[0].DeliverySequence, Is.EqualTo(1), "karışık palet en erken durağa göre yüklenir");
        });
    }

    [Test]
    public async Task Overhang_lets_wider_boxes_on_and_is_split_evenly()
    {
        // 420×280: taşmasız boyda 2, 30 mm payla 3 koli.
        var without = await BuildAsync(Options(maxHeight: 450), Box(9, 420, 280));
        var with = await BuildAsync(Options(maxHeight: 450, overhang: 30), Box(9, 420, 280));

        AssertSound(with);
        Assert.Multiple(() =>
        {
            Assert.That(with.Pallets[0].Items, Has.Count.GreaterThan(without.Pallets[0].Items.Count));
            Assert.That(with.Pallets[0].LengthMm, Is.InRange(1_201, 1_260));
        });
    }

    [Test]
    public async Task Box_that_fits_no_pallet_travels_loose()
    {
        var load = await BuildAsync(Options(), Box(8), Box(2, 2_400, 300, 300));

        Assert.Multiple(() =>
        {
            Assert.That(load.LooseCount, Is.EqualTo(2));
            Assert.That(load.Pallets, Has.Count.EqualTo(1));
            Assert.That(load.ToCargo(), Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task Two_tiers_stack_flat_pallets_but_never_three_high()
    {
        var options = Options(maxHeight: 750, tiers: 2).Normalized();
        var low = Trailer with { Bay = new Dimensions3D(2_400, 900, 2_700) };

        var choice = await Palletizer.PlanAsync(
            Engine, [Box(16 * 6)], options, PackingOptions.Default, low, default);

        // Kasada iki palet yeri var ve yükseklik üç kata yeter; kat sınırı dörtte durdurur.
        Assert.Multiple(() =>
        {
            Assert.That(choice.Load.Pallets, Has.Count.GreaterThan(4));
            Assert.That(choice.Result.PlacedItems, Has.Count.EqualTo(4));
            Assert.That(choice.Result.PlacedItems.Select(p => p.Position.Z).Distinct().Count(), Is.EqualTo(2));
            Assert.That(choice.LeftBehindUnits, Is.EqualTo(96 - choice.Result.PlacedItems
                .Sum(p => choice.Load.Pallets.Single(x => x.Code == p.Sku).Items.Count)));
        });
    }

    [Test]
    public async Task Fragile_top_layer_is_not_stacked_on()
    {
        var load = await BuildAsync(Options(maxHeight: 750, tiers: 2), Box(16, rule: StackingRule.NotStackable));

        Assert.That(load.Pallets.Any(p => p.CanCarryPallet), Is.False);
        Assert.That(load.ToCargo().All(c => c.StackingRule == StackingRule.NotStackable));
    }

    [Test]
    public async Task Automatic_choice_is_deterministic_and_matches_the_comparison()
    {
        var options = new PalletizingOptions { MaxHeightMm = 1_500 }.Normalized();
        CargoItemInput[] items = [Box(90, 600, 400, 350, 14), Box(60, 400, 300, 250, 8), Box(40, 500, 350, 300, 11)];

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var rows = await Palletizer.CompareAsync(Engine, items, options, PackingOptions.Default, Trailer, default);
        TestContext.Out.WriteLine($"{watch.ElapsedMilliseconds} ms");
        var chosen = await Palletizer.PlanAsync(Engine, items, options, PackingOptions.Default, Trailer, default);

        foreach (var row in rows)
            TestContext.Out.WriteLine(
                $"{row.Load.Type.Code,-5} palet {row.Load.Pallets.Count,3}  kalan {row.LeftBehindUnits,3}  LDM {row.LoadingMetres}");
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Count.EqualTo(PalletStandards.All.Count));
            Assert.That(rows.Take(3).All(r => r.IsDeep));
            Assert.That(chosen.Load.Type, Is.EqualTo(rows[0].Load.Type));
            Assert.That(chosen.Load.Pallets.Select(p => p.Items.Count), Is.EqualTo(rows[0].Load.Pallets.Select(p => p.Items.Count)));
            Assert.That(rows[0].Load.Pallets.Sum(p => p.Items.Count) + rows[0].Load.LooseCount, Is.EqualTo(190));
        });
        AssertSound(chosen.Load);
    }

    [Test]
    public void Options_are_clamped_and_unknown_types_fall_back_to_automatic()
    {
        var options = new PalletizingOptions { TypeCode = "XYZ", OverhangMm = 500, StackTiers = 9, MaxLoadKg = -1 }.Normalized();

        Assert.That((options.TypeCode, options.OverhangMm, options.StackTiers, options.MaxLoadKg), Is.EqualTo(("Auto", 50, 2, (int?)null)));
    }
}
