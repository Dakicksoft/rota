using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Zones;
using Rota.Application.Features.Zones.CreateZone;
using Rota.Application.Features.Zones.DeleteZone;
using Rota.Application.Features.Zones.GetZones;

namespace Rota.Api.Endpoints;

/// <summary>Bölge (zone) uçları (konsol). Bölgeler bir hizmet alanına bağlıdır.</summary>
public sealed class ZonesEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/zones").WithTags("zones").RequireAuthorization();

        group.MapGet("/", async (ISender sender, Guid? serviceAreaId) =>
                TypedResults.Ok(await sender.Send(new GetZonesQuery(serviceAreaId))))
            .RequireAuthorization(Permissions.FleetOpsListZone)
            .Produces<IReadOnlyList<ZoneDto>>()
            .WithSummary("Bölgeleri listele")
            .WithDescription("Opsiyonel ?serviceAreaId ile filtrelenir.");

        group.MapPost("/", async (CreateZoneCommand command, ISender sender) =>
            {
                var id = await sender.Send(command);
                return TypedResults.Ok(new { id });
            })
            .RequireAuthorization(Permissions.FleetOpsCreateZone)
            .WithSummary("Bölge oluştur")
            .WithDescription("Border = tek poligon halkası [[boylam,enlem]…]; opsiyonel.");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteZoneCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsDeleteZone)
            .WithSummary("Bölge sil");
    }
}
