using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Vehicles.CreateVehicle;
using Rota.Application.Features.Vehicles.DeleteVehicle;
using Rota.Application.Features.Vehicles.GetVehicles;
using Rota.Application.Features.Vehicles.SetVehicleStatus;
using Rota.Application.Features.Vehicles.UpdateVehicle;
using Rota.Domain.Enums;

namespace Rota.Api.Endpoints;

/// <summary>
/// Araç uçları (internal konsol API). Fleet-Ops'un ilk uçtan-uca dikey dilimi:
/// entity → EF config → CQRS handler → endpoint → (Blazor) — tümü çok-kiracılık kapsamında.
/// </summary>
public sealed class VehiclesEndpointRegistrar : IEndpointRegistrar
{
    /// <summary>Kimlik yoldan geldiği için gövdede yok — ikisi çelişirse hangisinin geçerli olduğu belirsiz kalırdı.</summary>
    public sealed record UpdateVehicleRequest(
        string Name, string? PlateNumber, string? Make, string? Model, int? Year, string? Vin, Guid? VendorId);

    public sealed record VehicleStatusRequest(VehicleStatus Status);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/vehicles").WithTags("vehicles").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20) =>
                TypedResults.Ok(await sender.Send(new GetVehiclesQuery(page, pageSize))))
            .RequireAuthorization(Permissions.FleetOpsListVehicle)
            .Produces<PaginatedResult<VehicleDto>>()
            .WithSummary("Araçları listele")
            .WithDescription("Aktif şirketin araçlarını sayfalı olarak döner.");

        group.MapPost("/", async (CreateVehicleCommand command, ISender sender) =>
            {
                var id = await sender.Send(command);
                return TypedResults.Ok(new { id });
            })
            .RequireAuthorization(Permissions.FleetOpsCreateVehicle)
            .WithSummary("Araç oluştur")
            .WithDescription("Yeni bir araç oluşturur; şirket (tenant) otomatik atanır.");

        group.MapPut("/{id:guid}", async (Guid id, UpdateVehicleRequest body, ISender sender) =>
                await sender.Send(new UpdateVehicleCommand(
                        id, body.Name, body.PlateNumber, body.Make, body.Model,
                        body.Year, body.Vin, body.VendorId))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateVehicle)
            .WithSummary("Araç künyesini güncelle")
            .WithDescription("Kasa ölçüsü ayrı uçta: PUT /{id}/cargo-body.");

        group.MapPost("/{id:guid}/status", async (Guid id, VehicleStatusRequest body, ISender sender) =>
                await sender.Send(new SetVehicleStatusCommand(id, body.Status))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateVehicle)
            .WithSummary("Araç durumunu değiştir")
            .WithDescription("Filodan çıkarma da bunun bir hâli: status=Retired.");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new DeleteVehicleCommand(id));

                if (!result.Found) return Results.NotFound();

                // 409: istek geçerli, kayıt duruyor — engelleyen şey aracın geçmişi.
                return result.Deleted
                    ? Results.NoContent()
                    : Results.Conflict(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsDeleteVehicle)
            .WithSummary("Araç sil")
            .WithDescription("Sefer, bakım, yakıt gibi geçmişi olan araç silinmez — 409 döner, kullanımdan kaldırın.");
    }
}
