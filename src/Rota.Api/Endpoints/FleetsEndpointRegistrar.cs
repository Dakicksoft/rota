using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Fleets;
using Rota.Application.Features.Fleets.CreateFleet;
using Rota.Application.Features.Fleets.DeleteFleet;
using Rota.Application.Features.Fleets.GetFleet;
using Rota.Application.Features.Fleets.GetFleetMembers;
using Rota.Application.Features.Fleets.GetFleets;
using Rota.Application.Features.Fleets.Membership;
using Rota.Application.Features.Fleets.SetFleetStatus;
using Rota.Application.Features.Fleets.UpdateFleet;

namespace Rota.Api.Endpoints;

/// <summary>Filo uçları (konsol) — CRUD + sürücü/araç üyeliği.</summary>
public sealed class FleetsEndpointRegistrar : IEndpointRegistrar
{
    /// <summary>Kimlik yoldan geldiği için gövdede yok.</summary>
    public sealed record UpdateFleetRequest(
        string Name, string? Task = null, string? Color = null, Guid? ServiceAreaId = null,
        Guid? ZoneId = null, Guid? VendorId = null, Guid? ParentFleetId = null);

    public sealed record FleetStatusRequest(string Status);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/fleets").WithTags("fleets").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, string? search = null) =>
                TypedResults.Ok(await sender.Send(new GetFleetsQuery(page, pageSize, search))))
            .RequireAuthorization(Permissions.FleetOpsListFleet)
            .Produces<PaginatedResult<FleetDto>>()
            .WithSummary("Filoları listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetFleetQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewFleet)
            .Produces<FleetDto>()
            .WithSummary("Filo detayı");

        group.MapGet("/{id:guid}/members", async (Guid id, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetFleetMembersQuery(id))))
            .RequireAuthorization(Permissions.FleetOpsViewFleet)
            .Produces<FleetMembersDto>()
            .WithSummary("Filo üyeleri (sürücü + araç)");

        group.MapPost("/", async (CreateFleetCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.FleetOpsCreateFleet)
            .WithSummary("Filo oluştur");

        group.MapPut("/{id:guid}", async (Guid id, UpdateFleetRequest body, ISender sender) =>
            {
                var result = await sender.Send(new UpdateFleetCommand(
                    id, body.Name, body.Task, body.Color,
                    body.ServiceAreaId, body.ZoneId, body.VendorId, body.ParentFleetId));

                if (!result.Found) return Results.NotFound();

                // 400: gövde geçerli görünüyor ama ağaçta anlamsız bir taşıma isteniyor.
                return result.Updated
                    ? Results.NoContent()
                    : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsUpdateFleet)
            .WithSummary("Filo künyesini güncelle")
            .WithDescription("Filoyu kendi altına ya da kendi alt filosunun altına taşımak reddedilir.");

        group.MapPost("/{id:guid}/status", async (Guid id, FleetStatusRequest body, ISender sender) =>
                await sender.Send(new SetFleetStatusCommand(id, body.Status))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateFleet)
            .WithSummary("Filoyu pasife al / yeniden aç")
            .WithDescription("status=active | inactive");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new DeleteFleetCommand(id));

                if (!result.Found) return Results.NotFound();

                // 409: alt filosu olan filo silinemez.
                return result.Deleted
                    ? Results.NoContent()
                    : Results.Conflict(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsDeleteFleet)
            .WithSummary("Filo sil")
            .WithDescription("Üyelikler temizlenir; alt filosu varsa 409 döner.");

        // ── Üyelik ───────────────────────────────────────────────────────────
        group.MapPost("/{id:guid}/drivers/{driverId:guid}", async (Guid id, Guid driverId, ISender sender) =>
                await sender.Send(new AddFleetDriverCommand(id, driverId)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateFleet)
            .WithSummary("Filoya sürücü ekle");

        group.MapDelete("/{id:guid}/drivers/{driverId:guid}", async (Guid id, Guid driverId, ISender sender) =>
                await sender.Send(new RemoveFleetDriverCommand(id, driverId)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateFleet)
            .WithSummary("Filodan sürücü çıkar");

        group.MapPost("/{id:guid}/vehicles/{vehicleId:guid}", async (Guid id, Guid vehicleId, ISender sender) =>
                await sender.Send(new AddFleetVehicleCommand(id, vehicleId)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateFleet)
            .WithSummary("Filoya araç ekle");

        group.MapDelete("/{id:guid}/vehicles/{vehicleId:guid}", async (Guid id, Guid vehicleId, ISender sender) =>
                await sender.Send(new RemoveFleetVehicleCommand(id, vehicleId)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateFleet)
            .WithSummary("Filodan araç çıkar");
    }
}
