using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.LoadPlans;
using Rota.Domain.Entities;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Database;

/// <summary>Paletli plan: paletler planla saklanır, araçtaki kutular onlara bağlanır.</summary>
[TestFixture]
public sealed class PalletizedPlanTests : DatabaseTestBase
{
    private static readonly ManualCargoInput[] Boxes =
    [
        new("Küçük koli", 400, 300, 300, 10, Quantity: 40, DeliverySequence: 1),
        new("Büyük koli", 600, 400, 400, 18, Quantity: 30, DeliverySequence: 2),
        new("Uzun boru", 3_000, 200, 200, 25, DeliverySequence: 2),
    ];

    private async Task<Guid> SeedVehicleAsync()
    {
        await using var db = NewContext();
        var vehicle = Vehicle.Create("34 PLT 01");
        vehicle.ApplyBodyPreset(CargoBodyType.SemiTrailerStandard);
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle.Id;
    }

    [Test]
    public async Task Pallets_are_stored_with_the_plan_and_linked_to_the_vehicle_items()
    {
        var vehicleId = await SeedVehicleAsync();

        Guid? planId;
        await using (var db = NewContext())
            planId = await new CreateManualLoadPlanHandler(db, new ExtremePointBinPackingEngine()).Handle(
                new CreateManualLoadPlanCommand(vehicleId, "Paletli", Boxes,
                    Palletizing: new PalletizingOptions { TypeCode = "EUR1", MaxHeightMm = 1_500 }), default);

        await using (var db = NewContext())
        {
            var detail = await new GetLoadPlanHandler(db).Handle(new GetLoadPlanQuery(planId!.Value), default);
            var pallets = detail!.Pallets!;
            var palletItems = detail.Items.Where(i => i.PalletNumber is not null).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(pallets.Sum(p => p.Items.Count), Is.EqualTo(70));
                Assert.That(palletItems.Select(i => i.PalletNumber), Is.EquivalentTo(pallets.Select(p => (int?)p.Number)));
                Assert.That(detail.Items.Single(i => i.PalletNumber is null).Label, Is.EqualTo("Uzun boru"));
                Assert.That(pallets.All(p => p.Items.Select(i => i.DeliverySequence).Distinct().Count() == 1));
                Assert.That(detail.Plan.TotalWeightKg,
                    Is.EqualTo(40 * 10 + 30 * 18 + 25 + pallets.Count * 25).Within(0.5), "palet darası ağırlığa girer");
            });
        }

        // Elle düzenleme bağı koparmaz.
        await using (var db = NewContext())
        {
            var result = await new ReplanAroundPinnedHandler(db, new ExtremePointBinPackingEngine())
                .Handle(new ReplanAroundPinnedCommand(planId.Value), default);
            Assert.That(result!.Success, Is.True, string.Join(", ", result.Errors));
            Assert.That(result.Plan!.Items.Count(i => i.PalletNumber is not null), Is.EqualTo(result.Plan.Pallets!.Count));
        }
    }

    [Test]
    public async Task Plan_without_palletizing_has_no_pallets()
    {
        var vehicleId = await SeedVehicleAsync();
        await using var db = NewContext();
        var planId = await new CreateManualLoadPlanHandler(db, new ExtremePointBinPackingEngine())
            .Handle(new CreateManualLoadPlanCommand(vehicleId, "Paletsiz", Boxes), default);

        Assert.That((await db.LoadPlans.AsNoTracking().SingleAsync(p => p.Id == planId)).Pallets, Is.Null);
    }

    [Test]
    public async Task Comparison_lists_every_standard_and_recommends_one()
    {
        var vehicleId = await SeedVehicleAsync();
        await using var db = NewContext();

        var rows = await new ComparePalletsHandler(db, new ExtremePointBinPackingEngine())
            .Handle(new ComparePalletsQuery(vehicleId, new PalletizingOptions(), Boxes), default);

        Assert.Multiple(() =>
        {
            Assert.That(rows!.Select(r => r.Code), Is.EquivalentTo(PalletStandards.All.Select(p => p.Code)));
            Assert.That(rows!.Count(r => r.Recommended), Is.EqualTo(1));
            Assert.That(rows![0].Recommended, Is.True);
        });
    }
}
