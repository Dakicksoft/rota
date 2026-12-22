namespace Rota.Infrastructure.Configurations;

/// <summary>Geocoding/routing sağlayıcı yapılandırması. <c>appsettings</c> içindeki <c>Geo</c> bölümü.</summary>
public sealed class GeoProviderSettings
{
    public const string Key = "Geo";

    // ── Geocoding ──────────────────────────────────────────────────────────────
    /// <summary>Şimdilik yalnızca <c>nominatim</c> (Google/Yandex sonra eklenir).</summary>
    public string GeocodingProvider { get; set; } = "nominatim";
    public string NominatimBaseUrl { get; set; } = "https://nominatim.openstreetmap.org";
    /// <summary>Nominatim kullanım politikası User-Agent ister.</summary>
    public string UserAgent { get; set; } = "Rota/1.0 (+https://rota.local)";
    /// <summary>İleri geocoding'i bu ülkeyle sınırla (TR pazarı).</summary>
    public string DefaultCountryCode { get; set; } = "tr";

    // ── Routing ────────────────────────────────────────────────────────────────
    public string OsrmBaseUrl { get; set; } = "https://router.project-osrm.org";

    /// <summary>
    /// Rota optimizasyonunun kullanacağı mesafe matrisi: <c>haversine</c> (varsayılan, dış servis
    /// yok) | <c>osrm</c> (gerçek karayolu mesafesi; OSRM'e ulaşılamazsa kuş uçuşuna düşer).
    /// </summary>
    public string DistanceMatrix { get; set; } = "haversine";
}
