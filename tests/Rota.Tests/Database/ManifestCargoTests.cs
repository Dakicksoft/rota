using Rota.Application.Features.LoadPlans;
using Rota.Domain.Entities;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Database;

/// <summary>Seferden plan: sipariş seçimi ve bu plana özel teslim sırası.</summary>
[TestFixture]
public sealed class ManifestCargoTests : DatabaseTestBase
{
    private async Task<(Guid ManifestId, List<Guid> OrderIds)> SeedAsync()
    {
        await using var db = NewContext();
        var vehicle = Vehicle.Create("34 SEF 01");
        vehicle.ApplyBodyPreset(CargoBodyType.SemiTrailerStandard);
        db.Vehicles.Add(vehicle);

        var orders = new List<Order>();
        for (var n = 1; n <= 3; n++)
        {
            var payload = Payload.Create();
            db.Payloads.Add(payload);
            var order = Order.Create(payload.Id);
            db.Orders.Add(order);
            orders.Add(order);
            for (var p = 0; p < n; p++)
                db.Parcels.Add(Parcel.Create(payload.Id, $"Sandık {n}", weight: 100, weightUnit: "kg",
                    length: 120, width: 80, height: 100, dimensionsUnit: "cm"));
        }
        db.Parcels.Add(Parcel.Create(orders[0].PayloadId, "Ölçüsüz", weight: 5));

        var manifest = Manifest.Create(null, vehicle.Id, stopCount: 4);
        db.Manifests.Add(manifest);
        // İlk durak alım; sipariş kimliği taşımaz.
        db.ManifestStops.Add(ManifestStop.Create(manifest.Id, 1, stopType: "pickup"));
        for (var n = 0; n < 3; n++) db.ManifestStops.Add(ManifestStop.Create(manifest.Id, n + 2, orders[n].Id));
        await db.SaveChangesAsync();

        return (manifest.Id, orders.Select(o => o.Id).ToList());
    }

    [Test]
    public async Task Cargo_lists_orders_in_stop_order_with_measured_parcels()
    {
        var (manifestId, orders) = await SeedAsync();
        await using var db = NewContext();

        var rows = await new GetManifestCargoHandler(db).Handle(new GetManifestCargoQuery(manifestId), default);

        Assert.Multiple(() =>
        {
            Assert.That(rows.Select(r => r.OrderId), Is.EqualTo(orders));
            Assert.That(rows[0].ParcelCount, Is.EqualTo(2));
            Assert.That(rows[0].MeasuredCount, Is.EqualTo(1));
            Assert.That(rows[2].WeightKg, Is.EqualTo(300));
        });
    }

    [Test]
    public async Task Only_chosen_orders_are_planned_in_the_chosen_sequence()
    {
        var (manifestId, orders) = await SeedAsync();

        Guid? planId;
        await using (var db = NewContext())
            planId = await new CreateLoadPlanFromManifestHandler(db, new ExtremePointBinPackingEngine()).Handle(
                new CreateLoadPlanFromManifestCommand(manifestId,
                    Orders: [new(orders[2], 1), new(orders[0], 2)]), default);

        await using (var db = NewContext())
        {
            var detail = await new GetLoadPlanHandler(db).Handle(new GetLoadPlanQuery(planId!.Value), default);
            Assert.Multiple(() =>
            {
                Assert.That(detail!.Items.Select(i => i.OrderId).Distinct(), Is.EquivalentTo(new Guid?[] { orders[2], orders[0] }));
                Assert.That(detail.Items.Where(i => i.OrderId == orders[2]).All(i => i.DeliverySequence == 1));
                Assert.That(detail.Items.Where(i => i.OrderId == orders[0]).All(i => i.DeliverySequence == 2));
                Assert.That(db.ManifestStops.Single(s => s.OrderId == orders[2]).Sequence, Is.EqualTo(4), "sefer değişmez");
            });
        }
    }

    [Test]
    public async Task An_order_outside_the_manifest_is_refused()
    {
        var (manifestId, orders) = await SeedAsync();
        await using var db = NewContext();

        var planId = await new CreateLoadPlanFromManifestHandler(db, new ExtremePointBinPackingEngine()).Handle(
            new CreateLoadPlanFromManifestCommand(manifestId,
                Orders: [new(orders[0], 1), new(Guid.NewGuid(), 2)]), default);

        Assert.That(planId, Is.Null);
    }
}
