using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Compliance;
using Rota.Domain.Compliance;

namespace Rota.Api.Endpoints;

/// <summary>
/// Sürücü çalışma-dinlenme süresi uçları (AETR / 561-2006).
/// </summary>
public sealed class DrivingHoursEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/driving-hours").WithTags("driving-hours")
            .RequireAuthorization();

        group.MapGet("/fleet", async (ISender sender, DateTime? asOf = null) =>
                TypedResults.Ok(await sender.Send(new GetFleetHoursQuery(asOf))))
            .RequireAuthorization(Permissions.FleetOpsListDriver)
            .Produces<IReadOnlyList<DriverHoursDto>>()
            .WithSummary("Tüm sürücülerin süre durumu — müdahale gerekenler başta");

        group.MapGet("/{driverId:guid}", async (Guid driverId, ISender sender, DateTime? asOf = null) =>
                await sender.Send(new GetDriverHoursQuery(driverId, asOf)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewDriver)
            .Produces<DrivingHoursDto>()
            .WithSummary("Bir sürücünün süre durumu ve ihlalleri");

        group.MapGet("/{driverId:guid}/records", async (
                Guid driverId, ISender sender, DateTime? from = null, DateTime? to = null) =>
                TypedResults.Ok(await sender.Send(new GetDutyRecordsQuery(
                    driverId, from ?? DateTime.UtcNow.AddDays(-7), to ?? DateTime.UtcNow))))
            .RequireAuthorization(Permissions.FleetOpsViewDriver)
            .Produces<IReadOnlyList<DutyRecordDto>>()
            .WithSummary("Çalışma çizelgesi");

        group.MapPost("/{driverId:guid}/start", async (
                Guid driverId, StartBody body, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(new StartActivityCommand(
                    driverId, body.Activity, body.At, body.VehicleId, body.ManifestId)) }))
            .RequireAuthorization(Permissions.FleetOpsUpdateDriver)
            .WithSummary("Faaliyet başlat (öncekini kapatır)");

        group.MapPost("/{driverId:guid}/close", async (Guid driverId, ISender sender) =>
                await sender.Send(new CloseActivityCommand(driverId))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateDriver)
            .WithSummary("Açık faaliyeti kapat");

        group.MapPost("/{driverId:guid}/records", async (
                Guid driverId, RecordBody body, ISender sender) =>
            {
                // Çakışma iş kuralı ihlali; 500 yerine düzeltilebilir bir hata olarak
                // dönmeli ki ekran gerekçeyi gösterebilsin.
                try
                {
                    var id = await sender.Send(new RecordDutyCommand(
                        driverId, body.Activity, body.StartedAt, body.EndedAt, body.Notes));

                    return Results.Ok(new { id });
                }
                catch (InvalidOperationException ex)
                {
                    return Results.UnprocessableEntity(new { error = ex.Message });
                }
            })
            .RequireAuthorization(Permissions.FleetOpsUpdateDriver)
            .WithSummary("Geçmişe dönük kayıt gir")
            .WithDescription("Mevcut kayıtla çakışan aralık reddedilir.");
    }

    public sealed record StartBody(
        DutyActivity Activity, DateTime? At = null, Guid? VehicleId = null, Guid? ManifestId = null);

    public sealed record RecordBody(
        DutyActivity Activity, DateTime StartedAt, DateTime EndedAt, string? Notes = null);
}
