using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

/// <summary>
/// Rakip karşılaştırmasındaki sevkiyat: 4 durak,
/// 8 kalem, 108 parça, karışık ölçü ve ağırlık. Küçük, tek tip test yükleri motorun LIFO ve istif
/// hatalarını gizliyordu; bu senaryo onları ortaya çıkaran gerçekçi yüktür. Eşikler, düzeltmeden
/// sonra ölçülen değerlerdir — motor değişikliği bunların altına düşmemeli.
/// </summary>
[TestFixture]
public sealed class BenchmarkScenarioTests
{
    internal static readonly CargoBaySpec HighCube40 = new()
    {
        Bay = new Dimensions3D(12_030, 2_340, 2_690),
        MaxPayloadKg = 26_460,
    };

    internal static readonly CargoBaySpec DryVan40 = new()
    {
        Bay = new Dimensions3D(12_030, 2_340, 2_390),
        MaxPayloadKg = 26_700,
    };

    internal static List<CargoItemInput> Build(bool withStops) =>
    new List<CargoItemInput>
    {
        Line("Palet Kutu A", 1_200, 800, 1_000, 320, 8, 1),
        Line("Koli 60x40", 600, 400, 400, 22, 24, 1, maxStackCount: 5),
        Line("Makine Sandığı", 1_600, 1_200, 1_100, 780, 4, 2, StackingRule.NotStackable),
        Line("Kasa Orta", 1_000, 800, 700, 130, 12, 2),
        Line("Uzun Profil Kutusu", 2_200, 600, 550, 260, 6, 3),
        Line("Kübik Koli", 450, 450, 450, 15, 30, 3),
        Line("Big Bag Palet", 1_100, 1_100, 1_300, 900, 6, 4, rotations: AllowedRotations.None, maxStackCount: 2),
        Line("Kasa Küçük", 800, 600, 500, 60, 18, 4),
    }
    .Select(i => withStops ? i : i with { DeliverySequence = null })
    .ToList();

    private static CargoItemInput Line(
        string label, int l, int w, int h, double kg, int qty, int stop,
        StackingRule rule = StackingRule.Stackable, AllowedRotations rotations = AllowedRotations.RotateXY,
        int? maxStackCount = null) => new()
    {
        Id = Guid.CreateVersion7(),
        Label = label,
        Dimensions = new Dimensions3D(l, w, h),
        WeightKg = kg,
        Quantity = qty,
        StackingRule = rule,
        AllowedRotations = rotations,
        MaxStackCount = maxStackCount,
        DeliverySequence = stop,
    };

    private static SimulatedAnnealingBinPackingEngine Annealing() =>
        new(new PackingSettings(), NullLogger<SimulatedAnnealingBinPackingEngine>.Instance);

    /// <summary>Sonraki durağın yükü önünde (aynı şeritte, kapı tarafında) ya da üstünde duran yük sayısı.</summary>
    private static int BlockedCount(IReadOnlyList<PlacedItem> placed)
    {
        static bool Lap(int a, int al, int b, int bl) => Math.Min(a + al, b + bl) - Math.Max(a, b) > 0;
        static bool SameLane(PlacedItem a, PlacedItem b) =>
            Lap(a.Position.Y, a.OrientedDimensions.WidthMm, b.Position.Y, b.OrientedDimensions.WidthMm);
        static bool InFront(PlacedItem a, PlacedItem b) =>
            a.Position.X >= b.Position.X + b.OrientedDimensions.LengthMm
            && Lap(a.Position.Z, a.OrientedDimensions.HeightMm, b.Position.Z, b.OrientedDimensions.HeightMm);
        static bool OnTop(PlacedItem a, PlacedItem b) =>
            a.Position.Z >= b.Position.Z + b.OrientedDimensions.HeightMm
            && Lap(a.Position.X, a.OrientedDimensions.LengthMm, b.Position.X, b.OrientedDimensions.LengthMm);
        static bool InWay(PlacedItem a, PlacedItem b) => SameLane(a, b) && (InFront(a, b) || OnTop(a, b));

        return placed.Count(b => placed.Any(a => a.DeliverySequence > b.DeliverySequence && InWay(a, b)));
    }

    [Test]
    public async Task Multi_stop_plan_blocks_no_earlier_delivery()
    {
        var result = await new ExtremePointBinPackingEngine()
            .PackAsync(new BinPackingRequest(HighCube40, Build(withStops: true)));

        Assert.Multiple(() =>
        {
            Assert.That(BlockedCount(result.PlacedItems), Is.Zero, "ara durakta yük kaldırmak gerekmemeli");
            Assert.That(result.PlacedItems, Has.Count.GreaterThanOrEqualTo(106));
        });
    }

    [Test]
    public async Task No_item_rests_on_a_clearly_lighter_one()
    {
        var result = await new ExtremePointBinPackingEngine()
            .PackAsync(new BinPackingRequest(HighCube40, Build(withStops: true)));
        var placed = result.PlacedItems;

        var heavyOnLight = placed.Where(top => top.Position.Z > 0).Count(top => placed.Any(b =>
            b.Position.Z + b.OrientedDimensions.HeightMm == top.Position.Z
            && b.Position.X < top.Position.X + top.OrientedDimensions.LengthMm
            && top.Position.X < b.Position.X + b.OrientedDimensions.LengthMm
            && b.Position.Y < top.Position.Y + top.OrientedDimensions.WidthMm
            && top.Position.Y < b.Position.Y + b.OrientedDimensions.WidthMm
            && top.WeightKg > b.WeightKg * 1.1 + 0.5));

        Assert.That(heavyOnLight, Is.Zero);
    }

    [Test]
    public async Task Annealing_improves_on_the_deterministic_variants()
    {
        // Önceki sürümde tavlama, iç motorun yeniden sıralaması yüzünden hiçbir planı
        // değiştiremiyordu. Bu yükte sıra araması gerçekten fark yaratır.
        var request = new BinPackingRequest(DryVan40, Build(withStops: false));

        var baseline = await new ExtremePointBinPackingEngine().PackAsync(request);
        var annealed = await Annealing().PackAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(annealed.UnplacedItems, Has.Count.LessThan(baseline.UnplacedItems.Count));
            Assert.That(annealed.UnplacedItems, Is.Empty);
        });
    }

    [Test]
    public async Task Annealing_fits_the_whole_multi_stop_load_without_blocking_a_delivery()
    {
        // Rakip demo aynı yükte 107/108 yerleştiriyor. Bütçe iterasyondur, süre değil: sonuç her
        // makinede aynıdır.
        var result = await Annealing().PackAsync(new BinPackingRequest(HighCube40, Build(withStops: true)));

        Assert.Multiple(() =>
        {
            Assert.That(result.UnplacedItems, Is.Empty);
            Assert.That(BlockedCount(result.PlacedItems), Is.Zero);
        });
    }

    [Test]
    public async Task Annealing_is_deterministic()
    {
        var request = new BinPackingRequest(DryVan40, Build(withStops: true));

        var first = await Annealing().PackAsync(request);
        var second = await Annealing().PackAsync(request);

        Assert.That(second.PlacedItems.Select(p => (p.Position, p.OrientedDimensions)),
            Is.EqualTo(first.PlacedItems.Select(p => (p.Position, p.OrientedDimensions))));
    }
}
