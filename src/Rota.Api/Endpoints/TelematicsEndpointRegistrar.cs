using Rota.Api.Authentication;
using Rota.Api.Authorization;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;

namespace Rota.Api.Endpoints;

/// <summary>
/// Telematik alım uçları ve bakım planı.
///
/// <para>Alım uçları <c>/v1</c> altında ve <b>API anahtarıyla</b> korunuyor: araç takip
/// cihazı bir kullanıcı değil, makine istemcisidir ve cookie oturumu açamaz. Uçlar toplu
/// kabul ediyor çünkü cihazlar bağlantı koptuğunda veriyi biriktirip topluca gönderir.</para>
/// </summary>
public sealed class TelematicsEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        // ── Cihaz alım uçları (API anahtarı) ────────────────────────────────
        var ingest = routes.MapGroup("/v1").WithTags("telematics");

        ingest.MapPost("/positions", async (
                PositionBatch body, ITelematicsService service, CancellationToken ct) =>
            {
                var result = await service.IngestPositionsAsync(
                    body.Points.Select(p => new PositionPoint(
                        p.Plate, p.Latitude, p.Longitude, p.RecordedAt,
                        p.Speed, p.Heading, p.OdometerKm)).ToList(), ct);

                // Kısmi kabul 200 döner: cihaz doğru noktaları yeniden göndermemeli.
                return TypedResults.Ok(result);
            })
            .RequireAuthorization(p => p
                .AddAuthenticationSchemes(ApiKeyDefaults.Scheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.FleetOpsUpdateVehicle)))
            .Produces<IngestResult>()
            .WithSummary("Konum noktalarını toplu al")
            .WithDescription("Araç takip cihazları için. Plakayla eşleşir; bilinmeyen plaka reddedilir, tur durmaz.");

        ingest.MapPost("/temperature-readings", async (
                TemperatureBatch body, ITelematicsService service, CancellationToken ct) =>
                TypedResults.Ok(await service.IngestTemperaturesAsync(
                    body.Points.Select(p => new TemperaturePoint(
                        p.Plate, p.Celsius, p.RecordedAt, p.Compartment)).ToList(), ct)))
            .RequireAuthorization(p => p
                .AddAuthenticationSchemes(ApiKeyDefaults.Scheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.FleetOpsUpdateVehicle)))
            .Produces<IngestResult>()
            .WithSummary("Sıcaklık ölçümlerini toplu al")
            .WithDescription("Soğuk zincir kaydı. Sınırlar ölçüm anındaki seferden alınıp kayda yazılır.");

        // ── Konsol uçları ───────────────────────────────────────────────────
        var console = routes.MapGroup("/int/v1/fleet").WithTags("maintenance-plans").RequireAuthorization();

        console.MapGet("/temperature/{manifestId:guid}", async (
                Guid manifestId, ITelematicsService service, CancellationToken ct) =>
                TypedResults.Ok((await service.ManifestReadingsAsync(manifestId, ct))
                    .Select(r => new ReadingDto(
                        r.Id, r.VehicleId, r.Compartment, r.Celsius, r.RecordedAt,
                        r.Source, r.IsOutOfRange))
                    .ToList()))
            .RequireAuthorization(Permissions.FleetOpsListManifest)
            .Produces<List<ReadingDto>>()
            .WithSummary("Seferin sıcaklık kaydı — sözleşmesel kanıt");

        console.MapGet("/maintenance-plans", async (
                IMaintenancePlanService service, CancellationToken ct, Guid? vehicleId = null) =>
                TypedResults.Ok((await service.ListAsync(vehicleId, ct))
                    .Select(p => new PlanDto(
                        p.Id, p.VehicleId, p.Name, p.IntervalKm, p.IntervalDays,
                        p.LastServiceKm, p.LastServiceOn, p.DueAtKm, p.DueOn, p.IsActive))
                    .ToList()))
            .RequireAuthorization(Permissions.FleetOpsListMaintenance)
            .Produces<List<PlanDto>>()
            .WithSummary("Bakım planları");

        console.MapGet("/maintenance-plans/due", async (
                IMaintenancePlanService service, CancellationToken ct) =>
                TypedResults.Ok(await service.DueAsync(ct)))
            .RequireAuthorization(Permissions.FleetOpsListMaintenance)
            .Produces<IReadOnlyList<MaintenanceDueItem>>()
            .WithSummary("Vadesi gelen ve yaklaşan bakımlar");

        console.MapPost("/maintenance-plans", async (
                PlanBody body, IMaintenancePlanService service, CancellationToken ct) =>
            {
                var plan = await service.CreateAsync(
                    body.VehicleId, body.Name, body.IntervalKm, body.IntervalDays,
                    body.LastServiceKm, body.LastServiceOn, ct);

                return Results.Ok(new { id = plan.Id });
            })
            .RequireAuthorization(Permissions.FleetOpsManageMaintenance)
            .WithSummary("Periyodik bakım planı tanımla");

        console.MapPost("/maintenance-plans/{id:guid}/service", async (
                Guid id, ServiceBody body, IMaintenancePlanService service, CancellationToken ct) =>
                await service.RecordServiceAsync(id, body.AtKm, body.On, ct)
                    ? Results.NoContent()
                    : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsManageMaintenance)
            .WithSummary("Bakımı yapıldı olarak işaretle");
    }

    public sealed record PositionBody(
        string Plate, double Latitude, double Longitude, DateTime RecordedAt,
        double? Speed = null, double? Heading = null, int? OdometerKm = null);

    public sealed record PositionBatch(List<PositionBody> Points);

    public sealed record TemperatureBody(
        string Plate, decimal Celsius, DateTime RecordedAt, int Compartment = 1);

    public sealed record TemperatureBatch(List<TemperatureBody> Points);

    public sealed record ReadingDto(
        Guid Id, Guid VehicleId, int Compartment, decimal Celsius, DateTime RecordedAt,
        string Source, bool IsOutOfRange);

    public sealed record PlanDto(
        Guid Id, Guid VehicleId, string Name, int IntervalKm, int IntervalDays,
        int LastServiceKm, DateOnly? LastServiceOn, int? DueAtKm, DateOnly? DueOn, bool IsActive);

    public sealed record PlanBody(
        Guid VehicleId, string Name, int IntervalKm = 0, int IntervalDays = 0,
        int LastServiceKm = 0, DateOnly? LastServiceOn = null);

    public sealed record ServiceBody(int AtKm, DateOnly? On = null);
}
