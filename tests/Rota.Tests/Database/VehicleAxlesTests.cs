using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.LoadPlans;
using Rota.Domain.Entities;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Database;

/// <summary>Aks geometrisi araçta saklanır, plana dondurulur ve plan detayında raporlanır.</summary>
[TestFixture]
public sealed class VehicleAxlesTests : DatabaseTestBase
{
    [Test]
    public async Task Profile_is_saved_frozen_into_the_plan_and_reported()
    {
        Guid vehicleId;
        await using (var db = NewContext())
        {
            var vehicle = Vehicle.Create("34 AKS 01");
            vehicle.ApplyBodyPreset(CargoBodyType.SemiTrailerStandard);
            db.Vehicles.Add(vehicle);
            await db.SaveChangesAsync();
            vehicleId = vehicle.Id;
        }

        var profile = CargoBodyPresets.Find(CargoBodyType.SemiTrailerStandard)!.Axles! with
        {
            Zones = [new AxleZone(6_800, 12_000), new AxleZone(6_800, 12_000)],
        };
        await using (var db = NewContext())
        {
            var saved = await new SetVehicleAxlesHandler(db)
                .Handle(new SetVehicleAxlesCommand(vehicleId, 8_000, 18_000, profile), default);
            Assert.That(saved, Is.EqualTo(new VehicleAxlesResult(true)));
        }

        Guid? planId;
        await using (var db = NewContext())
        {
            Assert.That((await db.Vehicles.AsNoTracking().SingleAsync(v => v.Id == vehicleId)).AxleProfile, Is.EqualTo(profile));
            planId = await LoadPlanBuilder.BuildAndSaveAsync(
                db, new ExtremePointBinPackingEngine(), vehicleId, "Aks", LoadPlanSource.Manual, null,
                LoadPlanBuilder.FromManual([new ManualCargoInput("Palet", 1_200, 800, 1_000, 800, Quantity: 6)]),
                null, null, default);
        }

        // Araç sonradan değişse de plan kendi geometrisiyle okunur.
        await using (var db = NewContext())
            await new SetVehicleAxlesHandler(db).Handle(new SetVehicleAxlesCommand(vehicleId, 8_000, 18_000, null), default);

        await using (var db = NewContext())
        {
            var detail = await new GetLoadPlanHandler(db).Handle(new GetLoadPlanQuery(planId!.Value), default);

            Assert.That(detail!.Axles, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(detail.Axles!.Points.Single(p => p.Key == "total").LoadKg, Is.EqualTo(4_800));
                Assert.That(detail.Axles.Zones.Sum(z => z.LoadKg), Is.EqualTo(4_800).Within(0.5));
                Assert.That(detail.Plan.FrontAxleLoadKg, Is.EqualTo(detail.Axles.Points.Single(p => p.Key == "front").LoadKg));
            });
        }
    }

    [Test]
    public async Task Invalid_profile_is_rejected_and_nothing_is_saved()
    {
        Guid vehicleId;
        await using (var db = NewContext())
        {
            var vehicle = Vehicle.Create("34 AKS 02");
            vehicle.ApplyBodyPreset(CargoBodyType.Truck12t);
            db.Vehicles.Add(vehicle);
            await db.SaveChangesAsync();
            vehicleId = vehicle.Id;
        }

        await using (var db = NewContext())
        {
            var result = await new SetVehicleAxlesHandler(db).Handle(new SetVehicleAxlesCommand(
                vehicleId, 3_500, 5_700, new AxleProfile { FrontSupportMm = 4_000, RearSupportMm = 3_000 }), default);
            Assert.That(result.Error, Is.Not.Null);
        }

        await using (var db = NewContext())
            Assert.That((await db.Vehicles.AsNoTracking().SingleAsync(v => v.Id == vehicleId)).AxleProfile,
                Is.EqualTo(CargoBodyPresets.Find(CargoBodyType.Truck12t)!.Axles));
    }
}
