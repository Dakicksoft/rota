using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Configurations;
using Microsoft.Extensions.Options;

namespace Rota.Infrastructure.Geo;

/// <summary>
/// Nominatim (OpenStreetMap) tabanlı geocoding — ücretsiz, anahtarsız; TR için ülke-filtreli.
/// Google/Yandex sağlayıcıları aynı <see cref="IGeocodingService"/> arayüzüyle sonra eklenir.
/// (Canlı doğrulama ağ erişimi ister; Nominatim kullanım politikası User-Agent + hız sınırı ister.)
/// </summary>
public sealed class NominatimGeocodingService(HttpClient http, IOptions<GeoProviderSettings> options) : IGeocodingService
{
    private readonly GeoProviderSettings _settings = options.Value;

    public async Task<IReadOnlyList<GeocodeResult>> ForwardAsync(string query, int limit = 5, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            return [];

        limit = Math.Clamp(limit, 1, 20);
        var url = $"/search?q={Uri.EscapeDataString(query)}&format=jsonv2&addressdetails=1&limit={limit}" +
                  $"&countrycodes={_settings.DefaultCountryCode}";

        var items = await http.GetFromJsonAsync<List<NominatimItem>>(url, cancellationToken);
        if (items is null)
            return [];

        return items.Select(Map).OfType<GeocodeResult>().ToList();
    }

    public async Task<GeocodeResult?> ReverseAsync(double longitude, double latitude, CancellationToken cancellationToken = default)
    {
        var url = $"/reverse?lon={longitude.ToString(CultureInfo.InvariantCulture)}" +
                  $"&lat={latitude.ToString(CultureInfo.InvariantCulture)}&format=jsonv2&addressdetails=1";

        var item = await http.GetFromJsonAsync<NominatimItem>(url, cancellationToken);
        return item is null ? null : Map(item);
    }

    private static GeocodeResult? Map(NominatimItem item)
    {
        if (!double.TryParse(item.Lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ||
            !double.TryParse(item.Lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat))
            return null;

        var a = item.Address;
        return new GeocodeResult(
            lon, lat, item.DisplayName ?? string.Empty,
            Street: a?.Road,
            Neighborhood: a?.Neighbourhood ?? a?.Suburb,
            District: a?.District ?? a?.County ?? a?.Suburb,   // TR: ilçe
            City: a?.City ?? a?.Town ?? a?.Village,
            Province: a?.Province ?? a?.State,                 // TR: il
            PostalCode: a?.Postcode,
            Country: a?.CountryCode?.ToUpperInvariant());
    }

    private sealed record NominatimItem(
        [property: JsonPropertyName("lat")] string? Lat,
        [property: JsonPropertyName("lon")] string? Lon,
        [property: JsonPropertyName("display_name")] string? DisplayName,
        [property: JsonPropertyName("address")] NominatimAddress? Address);

    private sealed record NominatimAddress(
        [property: JsonPropertyName("road")] string? Road,
        [property: JsonPropertyName("neighbourhood")] string? Neighbourhood,
        [property: JsonPropertyName("suburb")] string? Suburb,
        [property: JsonPropertyName("city")] string? City,
        [property: JsonPropertyName("town")] string? Town,
        [property: JsonPropertyName("village")] string? Village,
        [property: JsonPropertyName("county")] string? County,
        [property: JsonPropertyName("district")] string? District,
        [property: JsonPropertyName("province")] string? Province,
        [property: JsonPropertyName("state")] string? State,
        [property: JsonPropertyName("postcode")] string? Postcode,
        [property: JsonPropertyName("country_code")] string? CountryCode);
}
