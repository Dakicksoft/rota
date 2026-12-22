using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Çekici–dorse eşleşmesi ve dorse envanteri uçları.
/// </summary>
public sealed class CouplingEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/fleet/trailers").WithTags("trailers").RequireAuthorization();

        group.MapGet("/", async (ICouplingService service, CancellationToken ct, bool availableOnly = false) =>
                TypedResults.Ok(await service.TrailersAsync(availableOnly, ct)))
            .RequireAuthorization(Permissions.FleetOpsListVehicle)
            .Produces<IReadOnlyList<TrailerStatus>>()
            .WithSummary("Dorse envanteri — boştaki ve bağlı dorseler, belge uyarılarıyla");

        group.MapGet("/tractors/{tractorId:guid}/current", async (
                Guid tractorId, ICouplingService service, CancellationToken ct) =>
                await service.CurrentTrailerAsync(tractorId, ct) is { } trailer
                    ? Results.Ok(new { trailer.Id, trailer.Name, trailer.PlateNumber })
                    : Results.NoContent())
            .RequireAuthorization(Permissions.FleetOpsListVehicle)
            .WithSummary("Çekicinin o an bağlı dorsesi");

        group.MapPost("/attach", async (AttachBody body, ICouplingService service, CancellationToken ct) =>
            {
                var result = await service.AttachAsync(
                    body.TractorId, body.TrailerId, body.ManifestId, body.Notes, ct);

                return result.Success
                    ? Results.Ok(new { id = result.CouplingId })
                    : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsUpdateVehicle)
            .WithSummary("Çekiciye dorse bağla (hook)");

        group.MapPost("/tractors/{tractorId:guid}/detach", async (
                Guid tractorId, ReasonBody? body, ICouplingService service, CancellationToken ct) =>
            {
                var result = await service.DetachAsync(tractorId, body?.Reason, ct);
                return result.Success ? Results.NoContent() : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsUpdateVehicle)
            .WithSummary("Çekiciden dorseyi ayır (drop)");

        group.MapGet("/{vehicleId:guid}/history", async (
                Guid vehicleId, ICouplingService service, CancellationToken ct, int take = 50) =>
                TypedResults.Ok((await service.HistoryAsync(vehicleId, take, ct))
                    .Select(c => new CouplingDto(
                        c.Id, c.TractorId, c.TrailerId, c.AttachedAt, c.DetachedAt,
                        c.ManifestId, c.Notes))
                    .ToList()))
            .RequireAuthorization(Permissions.FleetOpsListVehicle)
            .Produces<List<CouplingDto>>()
            .WithSummary("Eşleşme geçmişi — 'o gün hangi dorse' sorusunun cevabı");
    }

    public sealed record CouplingDto(
        Guid Id, Guid TractorId, Guid TrailerId, DateTime AttachedAt, DateTime? DetachedAt,
        Guid? ManifestId, string? Notes);

    public sealed record ReasonBody(string? Reason = null);

    public sealed record AttachBody(
        Guid TractorId, Guid TrailerId, Guid? ManifestId = null, string? Notes = null);
}
