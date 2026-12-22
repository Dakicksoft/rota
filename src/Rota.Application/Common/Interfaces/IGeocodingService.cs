namespace Rota.Application.Common.Interfaces;

/// <summary>Coğrafi kodlama sonucu — adres ↔ koordinat (WGS84).</summary>
public sealed record GeocodeResult(
    double Longitude, double Latitude, string DisplayName,
    string? Street = null, string? Neighborhood = null, string? District = null,
    string? City = null, string? Province = null, string? PostalCode = null, string? Country = null);

/// <summary>
/// Adres ↔ koordinat çevirisi (GeoSdk seam). Sağlayıcı yapılandırmayla seçilir
/// (Nominatim/Google/Yandex). Fleetbase'in Google Geocoder katmanının karşılığı.
/// </summary>
public interface IGeocodingService
{
    /// <summary>İleri geocoding: serbest-metin adres → konum(lar).</summary>
    Task<IReadOnlyList<GeocodeResult>> ForwardAsync(string query, int limit = 5, CancellationToken cancellationToken = default);

    /// <summary>Ters geocoding: konum → adres. Bulunamazsa null.</summary>
    Task<GeocodeResult?> ReverseAsync(double longitude, double latitude, CancellationToken cancellationToken = default);
}
