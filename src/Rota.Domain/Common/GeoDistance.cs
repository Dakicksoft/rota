namespace Rota.Domain.Common;

/// <summary>
/// Küresel (haversine) mesafe hesabı — metre. Yol ağı değil kuş uçuşu mesafedir; gerçek rota
/// mesafesi gerektiğinde <c>IRoutingService</c> (OSRM) kullanılır. Sepet teklifi, en-yakın-sürücü
/// ve rota optimizasyonu gibi hızlı tahminlerde bu yeterlidir.
/// </summary>
public static class GeoDistance
{
    private const double EarthRadiusMeters = 6_371_000d;

    public static double Haversine(double lon1, double lat1, double lon2, double lat2)
    {
        var dLat = ToRadians(lat2 - lat1);
        var dLon = ToRadians(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return EarthRadiusMeters * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180d;
}
