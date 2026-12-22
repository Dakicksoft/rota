using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Manifests.GetManifestRoute;

/// <summary>
/// Seferin harita üzerinde çizilecek rotası.
/// </summary>
/// <param name="GeometryJson">
/// OSRM'den gelen GeoJSON <c>LineString</c> — Leaflet'e doğrudan verilebilir. Rotalama servisine
/// ulaşılamazsa <c>null</c> döner; istemci o durumda durakları düz çizgiyle birleştirir.
/// </param>
/// <param name="IsRoadRoute">
/// Geometri gerçek karayolu rotası mı (OSRM), yoksa mesafe/süre seferin kuş uçuşu tahmininden mi
/// geliyor. Ekranda "tahmini" ayrımını yapabilmek için.
/// </param>
public sealed record ManifestRouteDto(
    string? GeometryJson, double DistanceMeters, double DurationSeconds,
    int WaypointCount, bool IsRoadRoute);

public sealed record GetManifestRouteQuery(Guid Id) : IRequest<ManifestRouteDto?>;

internal sealed class GetManifestRouteHandler(
    IApplicationDbContext db, IRoutingService routing, ILogger<GetManifestRouteHandler> logger)
    : IRequestHandler<GetManifestRouteQuery, ManifestRouteDto?>
{
    public async ValueTask<ManifestRouteDto?> Handle(
        GetManifestRouteQuery request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.AsNoTracking()
            .Where(m => m.Id == request.Id)
            .Select(m => new { m.Id, m.TotalDistanceMeters, m.TotalDurationSeconds })
            .FirstOrDefaultAsync(cancellationToken);

        if (manifest is null) return null;

        // Rota, durakların kayıtlı sırasıyla çizilir — sevkiyatçının elle düzenlediği sıra neyse
        // haritada o görünmeli. Konumu girilmemiş durak zincire katılamaz, atlanır.
        var waypoints = await db.ManifestStops.AsNoTracking()
            .Where(s => s.ManifestId == request.Id)
            .OrderBy(s => s.Sequence)
            .Join(db.Places, s => s.PlaceId, p => p.Id, (s, p) => p.Location)
            .Where(location => location != null)
            .Select(location => new RouteWaypoint(location!.X, location.Y))
            .ToListAsync(cancellationToken);

        var estimated = new ManifestRouteDto(
            null, manifest.TotalDistanceMeters ?? 0, manifest.TotalDurationSeconds ?? 0,
            waypoints.Count, IsRoadRoute: false);

        if (waypoints.Count < 2) return estimated;

        try
        {
            // Rotalama dış servistir (varsayılanda halka açık OSRM). Erişilemediğinde sefer
            // ekranı çökmemeli: geometrisiz sonuç döner, harita düz çizgiye düşer.
            if (await routing.RouteAsync(waypoints, cancellationToken) is not { } route)
                return estimated;

            return new ManifestRouteDto(
                route.GeometryJson, route.DistanceMeters, route.DurationSeconds,
                waypoints.Count, IsRoadRoute: route.GeometryJson is not null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Sefer {ManifestId} için karayolu rotası alınamadı", request.Id);
            return estimated;
        }
    }
}
