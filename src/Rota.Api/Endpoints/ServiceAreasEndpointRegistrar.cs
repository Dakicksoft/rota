using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.ServiceAreas;
using Rota.Application.Features.ServiceAreas.CreateServiceArea;
using Rota.Application.Features.ServiceAreas.DeleteServiceArea;
using Rota.Application.Features.ServiceAreas.GetServiceAreas;
using Rota.Application.Features.ServiceAreas.SetServiceAreaStatus;
using Rota.Application.Features.ServiceAreas.UpdateServiceArea;

namespace Rota.Api.Endpoints;

/// <summary>Hizmet alanı (geofence) uçları (konsol).</summary>
public sealed class ServiceAreasEndpointRegistrar : IEndpointRegistrar
{
    /// <summary>Kimlik yoldan geliyor; sınır ve tür bilinçli olarak yok.</summary>
    public sealed record UpdateServiceAreaRequest(string Name, string? Color = null, string? StrokeColor = null);

    public sealed record ServiceAreaStatusRequest(string Status);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/service-areas").WithTags("service-areas").RequireAuthorization();

        group.MapGet("/", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetServiceAreasQuery())))
            .RequireAuthorization(Permissions.FleetOpsListServiceArea)
            .Produces<IReadOnlyList<ServiceAreaDto>>()
            .WithSummary("Hizmet alanlarını listele");

        group.MapPost("/", async (CreateServiceAreaCommand command, ISender sender) =>
            {
                var id = await sender.Send(command);
                return TypedResults.Ok(new { id });
            })
            .RequireAuthorization(Permissions.FleetOpsCreateServiceArea)
            .WithSummary("Hizmet alanı oluştur")
            .WithDescription("Border = poligon halkaları [[[boylam,enlem]…]…]; opsiyonel.");

        group.MapPut("/{id:guid}", async (Guid id, UpdateServiceAreaRequest body, ISender sender) =>
                await sender.Send(new UpdateServiceAreaCommand(id, body.Name, body.Color, body.StrokeColor))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateServiceArea)
            .WithSummary("Hizmet alanını düzenle")
            .WithDescription("Sınır bu uçta değişmez — çizim kendi ucunda.");

        group.MapPost("/{id:guid}/status", async (Guid id, ServiceAreaStatusRequest body, ISender sender) =>
                await sender.Send(new SetServiceAreaStatusCommand(id, body.Status))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateServiceArea)
            .WithSummary("Hizmet alanını pasife al / yeniden aç")
            .WithDescription("status=active | inactive");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new DeleteServiceAreaCommand(id));

                if (!result.Found) return Results.NotFound();

                // 409: alt bölge ya da fiyat tanımı engelliyor.
                return result.Deleted
                    ? Results.NoContent()
                    : Results.Conflict(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsDeleteServiceArea)
            .WithSummary("Hizmet alanını sil")
            .WithDescription("Alt bölgesi ya da fiyat tanımı olan alan silinmez — 409 döner.");
    }
}
