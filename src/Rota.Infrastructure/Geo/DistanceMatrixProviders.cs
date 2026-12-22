using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Common;

namespace Rota.Infrastructure.Geo;

/// <summary>
/// Kuş uçuşu (haversine) matris. Dış servise bağımlı değildir ve her zaman sonuç üretir;
/// şehir içi kısa mesafelerde gerçek yol mesafesine makul yaklaşır, uzun/coğrafi engelli
/// rotalarda olduğundan kısa tahmin eder.
/// </summary>
public sealed class HaversineDistanceMatrixProvider : IDistanceMatrixProvider
{
    public string Provider => "haversine";

    public Task<DistanceMatrix> GetMatrixAsync(
        IReadOnlyList<MatrixPoint> points, CancellationToken cancellationToken = default) =>
        Task.FromResult(Build(points));

    /// <summary>OSRM uyarlaması da geri düşerken bunu kullanır.</summary>
    public static DistanceMatrix Build(IReadOnlyList<MatrixPoint> points)
    {
        var n = points.Count;
        var matrix = new long[n, n];

        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                var meters = (long)Math.Round(GeoDistance.Haversine(
                    points[i].Longitude, points[i].Latitude, points[j].Longitude, points[j].Latitude));

                matrix[i, j] = meters;
                matrix[j, i] = meters;
            }
        }

        return new DistanceMatrix(matrix, null);
    }
}

/// <summary>
/// OSRM <c>/table</c> ucundan gerçek karayolu mesafe ve süre matrisi.
///
/// <para><b>Geri düşme:</b> OSRM'e ulaşılamaz, hata döner ya da eksik matris verirse kuş uçuşu
/// matrise düşülür ve uyarı loglanır — rota optimizasyonu dış servis yüzünden başarısız olmaz.</para>
///
/// <para><b>Durum:</b> istek/yanıt akışı kurulu ama canlı OSRM sunucusu olmadan uçtan uca
/// doğrulanmadı; geri düşme yolu testlidir.</para>
/// </summary>
public sealed class OsrmDistanceMatrixProvider(
    HttpClient http, ILogger<OsrmDistanceMatrixProvider> logger) : IDistanceMatrixProvider
{
    /// <summary>OSRM tek istekte sınırlı sayıda nokta kabul eder; üstünde kuş uçuşuna düşülür.</summary>
    private const int MaxPoints = 100;

    public string Provider => "osrm";

    public async Task<DistanceMatrix> GetMatrixAsync(
        IReadOnlyList<MatrixPoint> points, CancellationToken cancellationToken = default)
    {
        if (points.Count < 2) return HaversineDistanceMatrixProvider.Build(points);

        if (points.Count > MaxPoints)
        {
            logger.LogInformation(
                "Nokta sayısı ({Count}) OSRM tablo sınırını aşıyor; kuş uçuşu matris kullanılıyor.", points.Count);
            return HaversineDistanceMatrixProvider.Build(points);
        }

        var coordinates = string.Join(";", points.Select(p =>
            $"{p.Longitude.ToString(CultureInfo.InvariantCulture)},{p.Latitude.ToString(CultureInfo.InvariantCulture)}"));

        try
        {
            using var response = await http.GetAsync(
                $"/table/v1/driving/{coordinates}?annotations=distance,duration", cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("OSRM tablo isteği başarısız ({Status}); kuş uçuşuna düşülüyor.", response.StatusCode);
                return HaversineDistanceMatrixProvider.Build(points);
            }

            var payload = await response.Content.ReadFromJsonAsync<OsrmTableResponse>(cancellationToken: cancellationToken);
            var matrix = TryConvert(payload, points.Count);

            if (matrix is null)
            {
                logger.LogWarning("OSRM tablo yanıtı eksik; kuş uçuşuna düşülüyor.");
                return HaversineDistanceMatrixProvider.Build(points);
            }

            return matrix;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "OSRM'e ulaşılamadı; kuş uçuşu matris kullanılıyor.");
            return HaversineDistanceMatrixProvider.Build(points);
        }
    }

    /// <summary>
    /// OSRM yanıtını matrise çevirir. Ulaşılamayan çiftler (null) kuş uçuşu değeriyle değil,
    /// çok büyük bir maliyetle doldurulur — çözücü o bacağı kendiliğinden elemeli.
    /// </summary>
    private static DistanceMatrix? TryConvert(OsrmTableResponse? payload, int expected)
    {
        var distances = payload?.Distances;
        if (distances is null || distances.Count != expected) return null;

        var distance = new long[expected, expected];
        var duration = payload!.Durations is { Count: var d } && d == expected
            ? new double[expected, expected]
            : null;

        for (var i = 0; i < expected; i++)
        {
            if (distances[i].Count != expected) return null;

            for (var j = 0; j < expected; j++)
            {
                distance[i, j] = distances[i][j] is { } meters
                    ? (long)Math.Round(meters)
                    : long.MaxValue / 4;   // ulaşılamaz bacak — çözücü kaçınsın

                if (duration is not null)
                    duration[i, j] = payload.Durations![i][j] ?? 0;
            }
        }

        return new DistanceMatrix(distance, duration);
    }

    private sealed record OsrmTableResponse(
        [property: JsonPropertyName("code")] string? Code,
        [property: JsonPropertyName("distances")] List<List<double?>>? Distances,
        [property: JsonPropertyName("durations")] List<List<double?>>? Durations);
}
