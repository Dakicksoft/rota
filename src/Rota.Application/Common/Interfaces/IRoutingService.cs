namespace Rota.Application.Common.Interfaces;

/// <summary>Rota durağı (WGS84 koordinat).</summary>
public sealed record RouteWaypoint(double Longitude, double Latitude);

/// <summary>Rota sonucu — mesafe (metre), süre (saniye), opsiyonel GeoJSON geometri.</summary>
public sealed record RouteResult(double DistanceMeters, double DurationSeconds, string? GeometryJson);

/// <summary>
/// Sıralı duraklar arasında karayolu rotası (GeoSdk seam). Sağlayıcı yapılandırmayla seçilir
/// (OSRM/Google Routes/VROOM). Fleetbase'in OSRM/Google routing katmanının karşılığı.
/// </summary>
public interface IRoutingService
{
    /// <summary>En az iki durak arasında rota hesaplar. Rota yoksa null.</summary>
    Task<RouteResult?> RouteAsync(IReadOnlyList<RouteWaypoint> waypoints, CancellationToken cancellationToken = default);
}
