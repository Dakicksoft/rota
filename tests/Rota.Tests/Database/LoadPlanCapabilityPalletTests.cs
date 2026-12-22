using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Rota.Application;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Packing;
using Rota.Infrastructure.Ai;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Database;

/// <summary>Yapay zekâ yeteneği <c>load.plan</c>: paletleme argümanları.</summary>
[TestFixture]
public sealed class LoadPlanCapabilityPalletTests : DatabaseTestBase
{
    private async Task<(Guid OrderId, Guid VehicleId)> SeedAsync()
    {
        await using var db = NewContext();
        var vehicle = Vehicle.Create("Tır", "34 YZP 01");
        vehicle.ApplyBodyPreset(CargoBodyType.SemiTrailerStandard);
        var payload = Payload.Create();
        var order = Order.Create(payload.Id);
        db.AddRange(vehicle, payload, order);
        for (var n = 0; n < 40; n++)
            db.Parcels.Add(Parcel.Create(payload.Id, "Koli", weight: 10, weightUnit: "kg",
                length: 40, width: 40, height: 40, dimensionsUnit: "cm"));
        await db.SaveChangesAsync();
        return (order.Id, vehicle.Id);
    }

    private static string Arguments(Guid orderId, Guid vehicleId, string extra) =>
        $$"""{"source":"order","sourceId":"{{orderId}}","vehicleId":"{{vehicleId}}"{{extra}}}""";

    [Test]
    public async Task Requested_pallets_are_previewed_and_planned()
    {
        var (orderId, vehicleId) = await SeedAsync();
        var json = Arguments(orderId, vehicleId, ",\"pallet\":\"eur1\",\"palletMaxHeightCm\":140");

        await using var db = NewContext();
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IApplicationDbContext>(db)
            .AddSingleton<IBinPackingEngine>(new ExtremePointBinPackingEngine())
            .AddApplication()
            .BuildServiceProvider();
        var capability = new CreateLoadPlanCapability(db, provider.GetRequiredService<ISender>());

        var preview = await capability.PreviewAsync(json);
        var result = await capability.ApplyAsync(json);

        var plan = db.LoadPlans.Single();
        Assert.Multiple(() =>
        {
            Assert.That(preview.Summary, Does.Contain("EUR 1").And.Contain("140 cm"));
            Assert.That(result.Success, Is.True);
            Assert.That(result.Summary, Does.Contain("palet (EUR 1"));
            Assert.That(plan.Pallets, Is.Not.Empty);
            Assert.That(plan.Pallets!.All(p => p.Type.Code == "EUR1" && p.HeightMm <= 1_400));
        });
    }

    [Test]
    public async Task Unknown_pallet_type_is_refused_before_approval()
    {
        var (orderId, vehicleId) = await SeedAsync();
        await using var db = NewContext();
        var capability = new CreateLoadPlanCapability(db, null!);

        var unknown = await capability.PreviewAsync(Arguments(orderId, vehicleId, ",\"pallet\":\"EUR9\""));
        var none = await capability.PreviewAsync(Arguments(orderId, vehicleId, ""));

        Assert.Multiple(() =>
        {
            Assert.That(unknown.Summary, Does.Contain("EUR9"));
            Assert.That(none.Summary, Does.Not.Contain("palet"));
        });
    }
}
