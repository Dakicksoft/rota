using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Features.LoadPlans;
using Rota.Domain.Entities;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Database;

/// <summary>Araç karşılaştırması: aynı yük filodaki araçlarda ve kasa şablonlarında.</summary>
[TestFixture]
public sealed class VehicleComparisonTests : DatabaseTestBase
{
    private static SimulatedAnnealingBinPackingEngine Engine() =>
        new(new PackingSettings { MaxIterations = 20 }, NullLogger<SimulatedAnnealingBinPackingEngine>.Instance);

    private static ManualCargoInput Pallets(int quantity) =>
        new("Palet", 1_200, 800, 1_400, 400, quantity, StackingRule: StackingRule.NotStackable);

    [Test]
    public async Task Smallest_body_that_takes_everything_is_recommended()
    {
        await using (var db = NewContext())
        {
            var truck = Vehicle.Create("Kamyon", "34 TST 01");
            var preset = CargoBodyPresets.Find(CargoBodyType.Truck7_5t)!;
            truck.SetCargoBody(preset.Type, preset.CargoBay, preset.MaxPayloadKg,
                preset.MaxFrontAxleLoadKg, preset.MaxRearAxleLoadKg);
            db.Vehicles.Add(truck);
            await db.SaveChangesAsync();
        }

        VehicleComparisonDto? comparison;
        await using (var db = NewContext())
        {
            // 14 istiflenemez palet, 5,6 t: panelvana da 7,5 t kamyona da sığmaz; 12 t kamyona sığar.
            comparison = await new CompareVehiclesHandler(db, Engine())
                .Handle(new CompareVehiclesQuery(Items: [Pallets(14)]), default);
        }

        Assert.That(comparison, Is.Not.Null);
        var presets = comparison!.Presets;
        var recommended = presets.Single(p => p.Recommended);

        Assert.Multiple(() =>
        {
            Assert.That(comparison.UnitCount, Is.EqualTo(14));
            Assert.That(comparison.Fleet, Has.Count.EqualTo(1));
            Assert.That(comparison.Fleet[0].UnplacedCount, Is.Positive, "7,5 t kamyon bu yükü almaz");
            Assert.That(comparison.Fleet[0].Recommended, Is.False);

            Assert.That(recommended.BodyType, Is.EqualTo(CargoBodyType.Truck12t));
            Assert.That(presets.TakeWhile(p => p.UnplacedCount == 0).Select(p => p.BayLengthMm * (long)p.BayWidthMm * p.BayHeightMm),
                Is.Ordered, "sığanlar küçükten büyüğe");
            Assert.That(presets.SkipWhile(p => p.UnplacedCount == 0).All(p => p.UnplacedCount > 0), Is.True);
        });
    }

    [Test]
    public async Task Exactly_one_load_source_is_required()
    {
        var validator = new CompareVehiclesValidator();

        var none = await validator.ValidateAsync(new CompareVehiclesQuery());
        var two = await validator.ValidateAsync(new CompareVehiclesQuery(Items: [Pallets(1)], OrderId: Guid.NewGuid()));
        var one = await validator.ValidateAsync(new CompareVehiclesQuery(OrderId: Guid.NewGuid()));

        Assert.Multiple(() =>
        {
            Assert.That(none.IsValid, Is.False);
            Assert.That(two.IsValid, Is.False);
            Assert.That(one.IsValid, Is.True);
        });
    }
}
