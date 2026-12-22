using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Places;
using Rota.Application.Features.Places.CreatePlace;
using Rota.Application.Features.Places.DeletePlace;
using Rota.Application.Features.Places.GetPlace;
using Rota.Application.Features.Places.GetPlaces;
using Rota.Application.Features.Places.UpdatePlace;

namespace Rota.Api.Endpoints;

/// <summary>Adres/konum uçları (konsol). Fleet-Ops geo temelinin ilk kaynağı.</summary>
public sealed class PlacesEndpointRegistrar : IEndpointRegistrar
{
    /// <summary>Kimlik yoldan geldiği için gövdede yok.</summary>
    public sealed record UpdatePlaceRequest(
        string Name, string? Street1 = null, string? Street2 = null, string? District = null,
        string? City = null, string? Province = null, string? PostalCode = null,
        string? Country = null, string? Type = null, string? Phone = null,
        double? Longitude = null, double? Latitude = null);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/places").WithTags("places").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, string? search = null) =>
                TypedResults.Ok(await sender.Send(new GetPlacesQuery(page, pageSize, search))))
            .RequireAuthorization(Permissions.FleetOpsListPlace)
            .Produces<PaginatedResult<PlaceDto>>()
            .WithSummary("Adresleri listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetPlaceQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsViewPlace)
            .Produces<PlaceDto>()
            .WithSummary("Adres detayı");

        group.MapPost("/", async (CreatePlaceCommand command, ISender sender) =>
            {
                var id = await sender.Send(command);
                return TypedResults.Ok(new { id });
            })
            .RequireAuthorization(Permissions.FleetOpsCreatePlace)
            .WithSummary("Adres oluştur")
            .WithDescription("Yeni adres oluşturur; konum (boylam/enlem) opsiyoneldir.");

        group.MapPut("/{id:guid}", async (Guid id, UpdatePlaceRequest body, ISender sender) =>
                await sender.Send(new UpdatePlaceCommand(
                        id, body.Name, body.Street1, body.Street2, body.District, body.City,
                        body.Province, body.PostalCode, body.Country, body.Type, body.Phone,
                        body.Longitude, body.Latitude))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdatePlace)
            .WithSummary("Adresi güncelle")
            .WithDescription("Koordinat yalnızca boylam ve enlem birlikte gönderilirse değişir.");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new DeletePlaceCommand(id));

                if (!result.Found) return Results.NotFound();

                // 409: adres hâlâ kullanımda.
                return result.Deleted
                    ? Results.NoContent()
                    : Results.Conflict(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.FleetOpsDeletePlace)
            .WithSummary("Adresi sil")
            .WithDescription("Siparişte, seferde, depoda ya da kişi kartında kullanılan adres silinmez — 409 döner.");
    }
}
