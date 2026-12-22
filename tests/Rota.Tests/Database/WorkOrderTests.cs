using Rota.Application.Features.LoadPlans;
using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Tests.Database;

/// <summary>İş emri alanları: araç ve seferden öneri, planla saklama.</summary>
[TestFixture]
public sealed class WorkOrderTests : DatabaseTestBase
{
    private async Task<Guid> SeedAsync()
    {
        await using var db = NewContext();
        var vehicle = Vehicle.Create("Kamyon", "34 ISE 01");
        var driver = Driver.Create("Ali Kaya");
        var depot = Place.Create("Gebze Depo", new PlaceAddress(City: "Kocaeli", Country: "TR"));
        var customer = Place.Create("Münih Şube", new PlaceAddress(City: "Münih", Country: "DE"));
        db.Vehicles.Add(vehicle);
        db.Drivers.Add(driver);
        db.Places.AddRange(depot, customer);
        var manifest = Manifest.Create(driver.Id, vehicle.Id, stopCount: 2);
        db.Manifests.Add(manifest);
        db.ManifestStops.AddRange(
            ManifestStop.Create(manifest.Id, 1, placeId: depot.Id, stopType: "pickup"),
            ManifestStop.Create(manifest.Id, 2, placeId: customer.Id));
        var plan = LoadPlan.Create("Sefer", vehicle.Id, new Dimensions3D(13_600, 2_450, 2_700), 24_000,
            LoadPlanSource.Manifest, manifest.Id);
        db.LoadPlans.Add(plan);
        await db.SaveChangesAsync();
        return plan.Id;
    }

    private async Task<WorkOrderDto?> ReadAsync(Guid planId)
    {
        await using var db = NewContext();
        return await new GetWorkOrderHandler(db).Handle(new GetWorkOrderQuery(planId), default);
    }

    [Test]
    public async Task Unsaved_work_order_is_suggested_from_the_vehicle_and_the_manifest()
    {
        var result = await ReadAsync(await SeedAsync());

        Assert.Multiple(() =>
        {
            Assert.That(result!.IsSaved, Is.False);
            Assert.That(result.WorkOrder.Plate, Is.EqualTo("34 ISE 01"));
            Assert.That(result.WorkOrder.DriverName, Is.EqualTo("Ali Kaya"));
            Assert.That(result.WorkOrder.LoadingPlace, Is.EqualTo("Gebze Depo, Kocaeli"));
            Assert.That(result.WorkOrder.DeliveryCountry, Is.EqualTo("DE"));
        });
    }

    [Test]
    public async Task Saved_fields_stay_with_the_plan_and_clearing_returns_to_the_suggestion()
    {
        var planId = await SeedAsync();

        await using (var db = NewContext())
            Assert.That(await new SaveWorkOrderHandler(db).Handle(new SaveWorkOrderCommand(planId,
                new LoadPlanWorkOrder(Reference: " IE-7 ", LoadingDate: new DateOnly(2026, 12, 19), Plate: "06 XYZ 9")),
                default), Is.True);
        var saved = await ReadAsync(planId);

        await using (var db = NewContext())
            await new SaveWorkOrderHandler(db).Handle(new SaveWorkOrderCommand(planId, new LoadPlanWorkOrder(Notes: " ")), default);
        var cleared = await ReadAsync(planId);

        Assert.Multiple(() =>
        {
            Assert.That(saved!.IsSaved, Is.True);
            Assert.That(saved.WorkOrder.Reference, Is.EqualTo("IE-7"));
            Assert.That(saved.WorkOrder.LoadingDate, Is.EqualTo(new DateOnly(2026, 12, 19)));
            Assert.That(saved.WorkOrder.DriverName, Is.Null, "kayıt önerinin yerine geçer, birleşmez");
            Assert.That(cleared!.IsSaved, Is.False);
        });
    }

    [Test]
    public void Too_long_fields_are_refused()
    {
        var validator = new SaveWorkOrderValidator();
        Assert.Multiple(() =>
        {
            Assert.That(validator.Validate(new SaveWorkOrderCommand(Guid.NewGuid(), new(Plate: new string('x', 201)))).IsValid, Is.False);
            Assert.That(validator.Validate(new SaveWorkOrderCommand(Guid.NewGuid(), new(Notes: new string('x', 2_000)))).IsValid, Is.True);
        });
    }
}
