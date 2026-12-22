using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rota.Application.Common.Interfaces;

namespace Rota.Infrastructure.Geo;

/// <summary>
/// OSRM tabanlı karayolu rotalama. VROOM/Google Routes aynı <see cref="IRoutingService"/> arayüzüyle
/// sonra eklenir. (Canlı doğrulama bir OSRM sunucusu ister.)
/// </summary>
public sealed class OsrmRoutingService(HttpClient http) : IRoutingService
{
    public async Task<RouteResult?> RouteAsync(IReadOnlyList<RouteWaypoint> waypoints, CancellationToken cancellationToken = default)
    {
        if (waypoints is null || waypoints.Count < 2)
            return null;

        var coords = string.Join(";", waypoints.Select(w =>
            $"{w.Longitude.ToString(CultureInfo.InvariantCulture)},{w.Latitude.ToString(CultureInfo.InvariantCulture)}"));
        var url = $"/route/v1/driving/{coords}?overview=full&geometries=geojson";

        var response = await http.GetFromJsonAsync<OsrmResponse>(url, cancellationToken);
        var route = response?.Routes?.FirstOrDefault();
        if (route is null)
            return null;

        var geometry = route.Geometry.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            ? null
            : route.Geometry.GetRawText();

        return new RouteResult(route.Distance, route.Duration, geometry);
    }

    private sealed record OsrmResponse(
        [property: JsonPropertyName("code")] string? Code,
        [property: JsonPropertyName("routes")] List<OsrmRoute>? Routes);

    private sealed record OsrmRoute(
        [property: JsonPropertyName("distance")] double Distance,
        [property: JsonPropertyName("duration")] double Duration,
        [property: JsonPropertyName("geometry")] JsonElement Geometry);
}
