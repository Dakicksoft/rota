using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

/// <summary>Plan seçenekleri: boşluk, destek oranı, yükleme kipi ve rota katılığı.</summary>
[TestFixture]
public sealed class PackingOptionsTests
{
    private static readonly CargoBaySpec SmallBay = new()
    {
        Bay = new Dimensions3D(3_000, 2_000, 2_000),
        MaxPayloadKg = 10_000,
    };

    private static CargoItemInput Box(int l, int w, int h, int qty = 1, int? stop = null) => new()
    {
        Id = Guid.CreateVersion7(),
        Label = "kutu",
        Dimensions = new Dimensions3D(l, w, h),
        WeightKg = 50,
        Quantity = qty,
        DeliverySequence = stop,
    };

    private static Task<BinPackingResult> Pack(CargoBaySpec spec, List<CargoItemInput> items, PackingOptions options) =>
        new ExtremePointBinPackingEngine().PackAsync(new BinPackingRequest(spec, items, Options: options));

    [Test]
    public async Task Gap_is_left_between_side_by_side_items()
    {
        var result = await Pack(SmallBay, [Box(1_000, 800, 500, qty: 4)], new PackingOptions { GapMm = 50 });
        var placed = result.PlacedItems;

        Assert.That(placed, Has.Count.EqualTo(4));
        foreach (var a in placed)
        foreach (var b in placed.Where(b => b != a && b.Position.Z == a.Position.Z))
        {
            var dx = Math.Max(b.Position.X - (a.Position.X + a.OrientedDimensions.LengthMm),
                a.Position.X - (b.Position.X + b.OrientedDimensions.LengthMm));
            var dy = Math.Max(b.Position.Y - (a.Position.Y + a.OrientedDimensions.WidthMm),
                a.Position.Y - (b.Position.Y + b.OrientedDimensions.WidthMm));
            Assert.That(Math.Max(dx, dy), Is.GreaterThanOrEqualTo(50), "yan yana parçalar arasında boşluk kalmalı");
        }
    }

    [Test]
    public void Lower_support_ratio_accepts_a_wider_overhang()
    {
        var below = new PlacedItem(Guid.NewGuid(), "alt", new Position3D(0, 0, 0), new Dimensions3D(1_000, 1_000, 500), 100, 0);
        // Üstteki parçanın tabanının %60'ı alttakine oturuyor.
        var top = new Dimensions3D(1_000, 1_000, 500);
        var pos = new Position3D(400, 0, 500);

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.HasSupport(pos, top, [below]), Is.False, "varsayılan %90");
            Assert.That(PlacementRules.HasSupport(pos, top, [below], 0.6), Is.True);
        });
    }

    [Test]
    public void Out_of_range_options_are_clamped()
    {
        var options = new PackingOptions { MinSupportRatio = 0.1, GapMm = 5_000 }.Normalized();

        Assert.Multiple(() =>
        {
            Assert.That(options.MinSupportRatio, Is.EqualTo(PackingOptions.LowestMinSupportRatio));
            Assert.That(options.GapMm, Is.EqualTo(PackingOptions.MaxGapMm));
        });
    }

    [Test]
    public async Task Max_fill_ignores_stops_but_keeps_them_on_the_items()
    {
        var items = BenchmarkScenarioTests.Build(withStops: true);

        var route = await Pack(BenchmarkScenarioTests.DryVan40, items, PackingOptions.Default);
        var fill = await Pack(BenchmarkScenarioTests.DryVan40, items, new PackingOptions { Mode = LoadingMode.MaxFill });

        Assert.Multiple(() =>
        {
            Assert.That(fill.PlacedItems.Count, Is.GreaterThanOrEqualTo(route.PlacedItems.Count));
            Assert.That(fill.PlacedItems.All(p => p.DeliverySequence is not null), Is.True,
                "durak bilgisi yükleyici için parçada kalmalı");
        });
    }

    [Test]
    public async Task Soft_route_places_at_least_as_much_and_reports_what_it_blocks()
    {
        var items = BenchmarkScenarioTests.Build(withStops: true);
        var spec = BenchmarkScenarioTests.HighCube40;

        var strict = await Pack(spec, items, PackingOptions.Default);
        var soft = await Pack(spec, items, new PackingOptions { RouteStrictness = RouteStrictness.Soft });

        TestContext.Out.WriteLine(
            $"katı {strict.PlacedItems.Count} (engellenen {PlacementRules.CountBlockedDeliveries(strict.PlacedItems)}), "
            + $"esnek {soft.PlacedItems.Count} (engellenen {PlacementRules.CountBlockedDeliveries(soft.PlacedItems)})");

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.CountBlockedDeliveries(strict.PlacedItems), Is.Zero);
            Assert.That(soft.PlacedItems.Count, Is.GreaterThanOrEqualTo(strict.PlacedItems.Count));
            // Birkaç parça uğruna onlarca teslimi bozan plan seçilmemeli.
            Assert.That(PlacementRules.CountBlockedDeliveries(soft.PlacedItems),
                Is.LessThanOrEqualTo(10 * (soft.PlacedItems.Count - strict.PlacedItems.Count)));
        });
    }

    [Test]
    public async Task Soft_route_loads_what_the_strict_rule_leaves_behind()
    {
        // Tek sütunluk kasa: son durağın hafif yükü önce zemine girer, ilk durağın ağır yükü
        // onun üstüne konamaz (ağır hafifin üstünde). Katı kipte ağır yük kalır; esnek kipte ağır
        // yük alta, hafif yük üste gelir — sıra bir teslimde bozulur.
        var column = new CargoBaySpec { Bay = new Dimensions3D(1_000, 1_000, 2_000), MaxPayloadKg = 5_000 };
        List<CargoItemInput> items =
        [
            Box(1_000, 1_000, 1_000, stop: 2) with { WeightKg = 50 },
            Box(1_000, 1_000, 1_000, stop: 1) with { WeightKg = 300 },
        ];

        var strict = await Pack(column, items, PackingOptions.Default);
        var soft = await Pack(column, items, new PackingOptions { RouteStrictness = RouteStrictness.Soft });

        Assert.Multiple(() =>
        {
            Assert.That(strict.UnplacedItems, Has.Count.EqualTo(1));
            Assert.That(soft.UnplacedItems, Is.Empty);
            Assert.That(PlacementRules.CountBlockedDeliveries(soft.PlacedItems), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Order_blocks_keep_each_order_contiguous_in_loading_sequence()
    {
        var orderA = Guid.NewGuid();
        var orderB = Guid.NewGuid();
        var items = new List<CargoItemInput>
        {
            Box(600, 400, 400, qty: 3, stop: 1) with { OrderId = orderA },
            Box(800, 600, 500, qty: 3, stop: 1) with { OrderId = orderB },
            Box(500, 500, 500, qty: 2, stop: 1) with { OrderId = orderA },
        };

        var result = await Pack(SmallBay, items, new PackingOptions { Mode = LoadingMode.OrderBlocks });
        var sequence = result.PlacedItems.OrderBy(p => p.PackingSequence).Select(p => p.OrderId).ToList();

        // Sipariş değişimi en fazla bir kez olur: A…A B…B ya da B…B A…A.
        var switches = sequence.Zip(sequence.Skip(1)).Count(pair => pair.First != pair.Second);
        Assert.That(switches, Is.EqualTo(1));
    }
}
