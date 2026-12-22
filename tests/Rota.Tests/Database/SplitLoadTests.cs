using Rota.Application.Features.LoadPlans;
using Rota.Domain.Entities;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Database;

/// <summary>Yükün birden çok araca bölünmesi.</summary>
[TestFixture]
public sealed class SplitLoadTests : DatabaseTestBase
{
    private async Task<List<Guid>> SeedFleetAsync(params CargoBodyType[] types)
    {
        await using var db = NewContext();
        var vehicles = types.Select((type, n) =>
        {
            var vehicle = Vehicle.Create($"Araç {n + 1}", $"34 BOL {n + 1:00}");
            vehicle.ApplyBodyPreset(type);
            return vehicle;
        }).ToList();
        db.Vehicles.AddRange(vehicles);
        await db.SaveChangesAsync();
        return vehicles.Select(v => v.Id).ToList();
    }

    private static ManualCargoInput Pallets(int quantity, string? group = null, int? stop = null) =>
        new("Palet", 1_200, 800, 1_400, 300, quantity, StackingRule: StackingRule.NotStackable,
            Group: group, DeliverySequence: stop);

    private async Task<SplitLoadResult?> SplitAsync(SplitLoadCommand command)
    {
        await using var db = NewContext();
        return await new SplitLoadHandler(db, new ExtremePointBinPackingEngine()).Handle(command, default);
    }

    [Test]
    public async Task Load_is_divided_without_losing_or_repeating_an_item()
    {
        await SeedFleetAsync(CargoBodyType.SemiTrailerStandard, CargoBodyType.SemiTrailerStandard, CargoBodyType.Truck7_5t);

        var result = await SplitAsync(new SplitLoadCommand(Items: [Pallets(45)]));

        Assert.That(result, Is.Not.Null);
        await using var db = NewContext();
        var plans = db.LoadPlans.ToList();
        var siblings = await new GetSplitPlansHandler(db)
            .Handle(new GetSplitPlansQuery(plans[0].SplitGroupId!.Value), default);

        Assert.Multiple(() =>
        {
            Assert.That(result!.LeftBehindCount, Is.Zero);
            Assert.That(result.Plans.Sum(p => p.ItemCount), Is.EqualTo(45));
            Assert.That(db.LoadPlanItems.Count(), Is.EqualTo(45));
            Assert.That(plans.Select(p => p.SplitGroupId).Distinct().Count(), Is.EqualTo(1));
            Assert.That(plans.Select(p => p.VehicleId), Is.Unique);
            Assert.That(siblings.Select(s => s.PlanId), Is.EqualTo(result.Plans.Select(p => p.PlanId)));
        });
    }

    [Test]
    public async Task One_vehicle_is_enough_when_everything_fits()
    {
        var ids = await SeedFleetAsync(CargoBodyType.SemiTrailerStandard, CargoBodyType.Truck7_5t);

        var result = await SplitAsync(new SplitLoadCommand(Items: [Pallets(4)]));

        await using var db = NewContext();
        Assert.Multiple(() =>
        {
            Assert.That(result!.Plans, Has.Count.EqualTo(1));
            Assert.That(db.LoadPlans.Single().VehicleId, Is.EqualTo(ids[1]), "sığdığı en küçük araç");
            Assert.That(db.LoadPlans.Single().SplitGroupId, Is.Null);
        });
    }

    [Test]
    public async Task Orders_stay_in_one_vehicle_when_asked()
    {
        await SeedFleetAsync(CargoBodyType.SemiTrailerStandard, CargoBodyType.SemiTrailerStandard);
        var items = new[] { Pallets(15, "A", 1), Pallets(15, "B", 2), Pallets(15, "C", 3) };

        var result = await SplitAsync(new SplitLoadCommand(Items: items, KeepOrdersTogether: true));

        await using var db = NewContext();
        var perOrder = db.LoadPlanItems.AsEnumerable().GroupBy(i => i.OrderId)
            .Select(g => g.Select(i => i.LoadPlanId).Distinct().Count());
        Assert.Multiple(() =>
        {
            Assert.That(result!.LeftBehindCount, Is.Zero);
            Assert.That(perOrder, Is.All.EqualTo(1));
        });
    }

    [Test]
    public async Task What_no_vehicle_takes_is_listed_on_the_last_plan()
    {
        var ids = await SeedFleetAsync(CargoBodyType.Truck7_5t, CargoBodyType.SemiTrailerStandard);

        var result = await SplitAsync(new SplitLoadCommand(Items: [Pallets(60)], VehicleIds: ids));

        await using var db = NewContext();
        Assert.Multiple(() =>
        {
            Assert.That(result!.LeftBehindCount, Is.Positive);
            Assert.That(result.Plans.Sum(p => p.ItemCount) + result.LeftBehindCount, Is.EqualTo(60));
            Assert.That(result.Plans[^1].UnplacedCount, Is.EqualTo(result.LeftBehindCount));
            Assert.That(result.Plans.SkipLast(1).All(p => p.UnplacedCount == 0));
        });
    }

    [Test]
    public async Task Palletized_boxes_are_divided_with_their_pallets()
    {
        await SeedFleetAsync(CargoBodyType.Truck7_5t, CargoBodyType.Truck7_5t, CargoBodyType.Truck7_5t);
        var boxes = new ManualCargoInput("Koli", 600, 400, 400, 8, 400);

        var result = await SplitAsync(new SplitLoadCommand(Items: [boxes],
            Palletizing: new PalletizingOptions { TypeCode = "EUR1", MaxHeightMm = 1_400 }));

        await using var db = NewContext();
        var plans = db.LoadPlans.ToList();
        var onPallets = plans.Sum(p => p.Pallets?.Sum(x => x.Items.Count) ?? 0);
        var loose = db.LoadPlanItems.Count(i => i.PalletNumber == null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.Plans, Has.Count.GreaterThan(1));
            Assert.That(onPallets + loose + result.LeftBehindCount, Is.EqualTo(400));
            foreach (var plan in plans)
                Assert.That(db.LoadPlanItems.Where(i => i.LoadPlanId == plan.Id && i.PalletNumber != null)
                        .Select(i => i.PalletNumber!.Value).OrderBy(n => n).ToList(),
                    Is.EqualTo(Enumerable.Range(1, plan.Pallets!.Count)), "palet numaraları araçta 1'den başlar");
        });
    }
}
