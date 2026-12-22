using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Manifests;

/// <summary>
/// Sefer duraklarının bacak (önceki duraktan mesafe/süre) hesabı — elle sefer oluşturma,
/// durak yeniden sıralama ve konsolidasyonla durak ekleme/çıkarma aynı hesabı kullanır.
/// Mesafe kuş uçuşu (haversine), süre 40 km/h varsayımıyla — yerleşik greedy optimizer ile
/// aynı yaklaşım; OSRM'li kurulumlarda da elle düzenleme için bu tahmin yeterlidir.
/// </summary>
public static class ManifestRouting
{
    /// <summary>Ortalama hız varsayımı (m/sn) — GreedyRouteOptimizer ile aynı: 40 km/h.</summary>
    public const double AverageSpeedMps = 40_000d / 3600d;

    /// <summary>
    /// Durakları verilen sırayla 1'den başlayarak numaralandırır ve bacakları konumlardan
    /// yeniden hesaplar. Konumu bilinmeyen durağın bacağı boş bırakılır ve zincir bilinen son
    /// konumdan sürer. Toplam (mesafe, süre) döner — sefer özetine yazılır.
    ///
    /// <para>Uğranmış duraklar (pending olmayan) geçmiş kayıttır: kaydedilmiş bacakları
    /// yeniden yazılmaz, toplam içinde oldukları gibi sayılır; zincir yine de konumlarından
    /// devam eder. Yoldaki sefere sipariş eklenip çıkarıldığında geçmiş bozulmaz.</para>
    /// </summary>
    public static (double TotalDistanceMeters, double TotalDurationSeconds) RecalculateLegs(
        IReadOnlyList<ManifestStop> orderedStops,
        IReadOnlyDictionary<Guid, (double Lon, double Lat)> locationByPlace,
        (double Lon, double Lat)? origin)
    {
        double totalDistance = 0, totalDuration = 0;
        var previous = origin;
        var sequence = 1;

        foreach (var stop in orderedStops)
        {
            stop.Resequence(sequence++);

            (double Lon, double Lat)? current =
                stop.PlaceId is { } placeId && locationByPlace.TryGetValue(placeId, out var location)
                    ? location
                    : null;

            if (stop.Status != "pending")
            {
                totalDistance += stop.DistanceFromPrevMeters ?? 0;
                totalDuration += stop.DurationFromPrevSeconds ?? 0;
            }
            else if (previous is { } from && current is { } to)
            {
                var distance = GeoDistance.Haversine(from.Lon, from.Lat, to.Lon, to.Lat);
                var duration = distance / AverageSpeedMps;

                stop.SetLeg(Math.Round(distance), Math.Round(duration));
                totalDistance += distance;
                totalDuration += duration;
            }
            else
            {
                stop.SetLeg(null, null);
            }

            if (current is not null) previous = current;
        }

        return (Math.Round(totalDistance), Math.Round(totalDuration));
    }
}
