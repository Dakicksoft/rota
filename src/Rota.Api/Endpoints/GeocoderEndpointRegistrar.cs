using Rota.Application.Common.Interfaces;

namespace Rota.Api.Endpoints;

/// <summary>
/// Geocoding/routing yardımcı uçları (GeoSdk seam). Sağlayıcılar (Nominatim/OSRM) yapılandırmayla
/// değiştirilebilir. Adres oluşturma/rota önizleme akışlarını besler.
/// </summary>
public sealed class GeocoderEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/geocoder").WithTags("geocoder").RequireAuthorization();

        group.MapGet("/forward", async (string q, IGeocodingService geo, int limit, CancellationToken ct) =>
                TypedResults.Ok(await geo.ForwardAsync(q, limit <= 0 ? 5 : limit, ct)))
            .Produces<IReadOnlyList<GeocodeResult>>()
            .WithSummary("İleri geocoding (adres → konum)");

        group.MapGet("/reverse", async (double lon, double lat, IGeocodingService geo, CancellationToken ct) =>
                await geo.ReverseAsync(lon, lat, ct) is { } result ? Results.Ok(result) : Results.NotFound())
            .Produces<GeocodeResult>()
            .WithSummary("Ters geocoding (konum → adres)");

        group.MapPost("/route", async (IReadOnlyList<RouteWaypoint> waypoints, IRoutingService routing, CancellationToken ct) =>
                await routing.RouteAsync(waypoints, ct) is { } result ? Results.Ok(result) : Results.NotFound())
            .Produces<RouteResult>()
            .WithSummary("Rota hesapla (duraklar → mesafe/süre/geometri)")
            .WithDescription("Gövde: [{ longitude, latitude }, …] (en az 2 durak).");
    }
}
