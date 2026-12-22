using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Rota.Tests.Packing;

/// <summary>Sabit parçalar: motor onlara dokunmaz, diğerlerini çevrelerine dizer.</summary>
[TestFixture]
public sealed class FixedItemPackingTests
{
    private static readonly CargoBaySpec Spec = new() { Bay = new Dimensions3D(6_000, 2_400, 2_400), MaxPayloadKg = 10_000 };

    private static IEnumerable<IBinPackingEngine> Engines()
    {
        yield return new ExtremePointBinPackingEngine();
        yield return new SimulatedAnnealingBinPackingEngine(new PackingSettings { MaxIterations = 30 }, NullLogger<SimulatedAnnealingBinPackingEngine>.Instance);
    }

    [TestCaseSource(nameof(Engines))]
    public async Task Fixed_items_stay_put_and_the_rest_fill_around_them(IBinPackingEngine engine)
    {
        var pinned = new PlacedItem(Guid.NewGuid(), "Makine", new Position3D(2_000, 0, 0),
            new Dimensions3D(1_200, 2_400, 2_000), 2_000, 0, StackingRule: StackingRule.NotStackable);
        var boxes = new CargoItemInput
        {
            Id = Guid.NewGuid(), Label = "Palet", Dimensions = new Dimensions3D(1_200, 800, 1_000),
            WeightKg = 200, Quantity = 8,
        };

        var result = await engine.PackAsync(new BinPackingRequest(Spec, [boxes], Fixed: [pinned]));

        var machine = result.PlacedItems.Single(p => p.CargoItemId == pinned.CargoItemId);
        Assert.Multiple(() =>
        {
            Assert.That(machine.Position, Is.EqualTo(pinned.Position));
            Assert.That(machine.PackingSequence, Is.Zero);
            Assert.That(result.PlacedItems, Has.Count.EqualTo(9));
            Assert.That(result.TotalWeightKg, Is.EqualTo(3_600));
            Assert.That(result.PlacedItems.Where(p => p != machine).All(p =>
                p.Position.X + p.OrientedDimensions.LengthMm <= 2_000 || p.Position.X >= 3_200), Is.True,
                "hiçbir palet makinenin içine ya da üstüne girmez");
        });
    }
}
