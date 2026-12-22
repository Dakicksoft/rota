using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

/// <summary>
/// Tavlama katmanı, extreme-point sezgiselinin üstüne kurulur: kısıtları yeniden uygulamaz,
/// yalnızca yerleştirme sırasını arar. Bu yüzden testler "kısıt bozulmadı" ve "sonuç en az
/// taban çözüm kadar iyi" ekseninde ilerler.
/// </summary>
[TestFixture]
public sealed class SimulatedAnnealingTests
{
    private readonly ExtremePointBinPackingEngine _baseline = new();

    private static SimulatedAnnealingBinPackingEngine Engine(int iterations = 60, int seed = 42) =>
        new(new PackingSettings { MaxIterations = iterations, TimeLimitMs = 3_000, Seed = seed },
            NullLogger<SimulatedAnnealingBinPackingEngine>.Instance);

    private static CargoBaySpec Bay(int l = 3_000, int w = 2_000, int h = 2_000, int payload = 10_000) => new()
    {
        Bay = new Dimensions3D(l, w, h),
        MaxPayloadKg = payload,
    };

    private static CargoItemInput Item(string label, int l, int w, int h, double weightKg = 50) => new()
    {
        Id = Guid.CreateVersion7(),
        Label = label,
        Dimensions = new Dimensions3D(l, w, h),
        WeightKg = weightKg,
        AllowedRotations = AllowedRotations.RotateXY,
    };

    /// <summary>Farklı ölçülerde karışık yük — sıralama değişince sonuç da değişir.</summary>
    private static CargoItemInput[] MixedLoad() =>
    [
        Item("Palet A", 1_200, 800, 1_000),
        Item("Palet B", 1_200, 800, 1_000),
        Item("Uzun kutu", 2_400, 600, 600),
        Item("Küp", 900, 900, 900),
        Item("Yassı", 1_800, 1_200, 400),
        Item("Dar", 600, 400, 1_600),
        Item("Küçük 1", 500, 500, 500),
        Item("Küçük 2", 500, 500, 500),
    ];

    private BinPackingResult Pack(IBinPackingEngine engine, CargoBaySpec bay, CargoItemInput[] items) =>
        engine.PackAsync(new BinPackingRequest(bay, items)).GetAwaiter().GetResult();

    [Test]
    public void Result_is_never_worse_than_the_baseline_heuristic()
    {
        var bay = Bay();
        var items = MixedLoad();

        var baseline = Pack(_baseline, bay, items);
        var annealed = Pack(Engine(), bay, items);

        Assert.Multiple(() =>
        {
            Assert.That(annealed.UnplacedItems.Count, Is.LessThanOrEqualTo(baseline.UnplacedItems.Count),
                "Tavlama katmanı daha fazla parça bırakmamalı.");
            Assert.That(annealed.PlacedItems.Count, Is.GreaterThanOrEqualTo(baseline.PlacedItems.Count));
        });
    }

    [Test]
    public void Same_seed_produces_the_same_plan()
    {
        var bay = Bay();
        var items = MixedLoad();

        var first = Pack(Engine(seed: 7), bay, items);
        var second = Pack(Engine(seed: 7), bay, items);

        // Aynı girdi + aynı tohum → aynı yerleşim. Plan yeniden hesaplandığında sürücünün
        // gördüğü düzenin değişmemesi operasyon açısından önemli.
        Assert.That(
            first.PlacedItems.Select(p => (p.Label, p.Position, p.OrientedDimensions)),
            Is.EqualTo(second.PlacedItems.Select(p => (p.Label, p.Position, p.OrientedDimensions))));
    }

    [Test]
    public void Placement_constraints_are_still_respected()
    {
        var bay = Bay();
        var result = Pack(Engine(), bay, MixedLoad());

        foreach (var (a, b) in result.PlacedItems
                     .SelectMany((a, i) => result.PlacedItems.Skip(i + 1).Select(b => (a, b))))
        {
            var overlaps =
                a.Position.X < b.Position.X + b.OrientedDimensions.LengthMm &&
                b.Position.X < a.Position.X + a.OrientedDimensions.LengthMm &&
                a.Position.Y < b.Position.Y + b.OrientedDimensions.WidthMm &&
                b.Position.Y < a.Position.Y + a.OrientedDimensions.WidthMm &&
                a.Position.Z < b.Position.Z + b.OrientedDimensions.HeightMm &&
                b.Position.Z < a.Position.Z + a.OrientedDimensions.HeightMm;

            Assert.That(overlaps, Is.False, $"{a.Label} ile {b.Label} çakışıyor.");
        }

        foreach (var p in result.PlacedItems)
        {
            Assert.That(p.Position.X + p.OrientedDimensions.LengthMm, Is.LessThanOrEqualTo(bay.Bay.LengthMm));
            Assert.That(p.Position.Y + p.OrientedDimensions.WidthMm, Is.LessThanOrEqualTo(bay.Bay.WidthMm));
            Assert.That(p.Position.Z + p.OrientedDimensions.HeightMm, Is.LessThanOrEqualTo(bay.Bay.HeightMm));
        }
    }

    [Test]
    public void Payload_limit_is_still_enforced()
    {
        var result = Pack(Engine(), Bay(payload: 200), MixedLoad());

        Assert.That(result.TotalWeightKg, Is.LessThanOrEqualTo(200),
            "Tavlama katmanı ağırlık sınırını delmemeli.");
    }

    [Test]
    public void Lifo_order_survives_the_optimisation()
    {
        var bay = new CargoBaySpec { Bay = new Dimensions3D(6_000, 1_000, 1_000), MaxPayloadKg = 10_000 };

        CargoItemInput Stop(string label, int sequence) => new()
        {
            Id = Guid.CreateVersion7(),
            Label = label,
            Dimensions = new Dimensions3D(1_000, 1_000, 1_000),
            WeightKg = 100,
            DeliverySequence = sequence,
            AllowedRotations = AllowedRotations.None,
        };

        var result = Pack(Engine(), bay, [Stop("1. durak", 1), Stop("2. durak", 2), Stop("3. durak", 3)]);

        double CenterX(PlacedItem p) => p.Position.X + p.OrientedDimensions.LengthMm / 2.0;

        var first = result.PlacedItems.First(p => p.Label == "1. durak");
        var third = result.PlacedItems.First(p => p.Label == "3. durak");

        Assert.That(CenterX(first), Is.GreaterThan(CenterX(third)),
            "İlk teslim kapıya yakın kalmalı — sıra optimizasyonda bozulmamalı.");
    }

    [Test]
    public void Single_item_skips_the_search()
    {
        var result = Pack(Engine(), Bay(), [Item("Tek", 1_000, 1_000, 1_000)]);

        Assert.That(result.PlacedItems, Has.Count.EqualTo(1));
    }

    [Test]
    public void Iteration_budget_is_respected()
    {
        // Çok düşük bütçeyle bile çalışmalı ve geçerli bir plan döndürmeli.
        var result = Pack(Engine(iterations: 1), Bay(), MixedLoad());

        Assert.That(result.PlacedItems, Is.Not.Empty);
    }
}
