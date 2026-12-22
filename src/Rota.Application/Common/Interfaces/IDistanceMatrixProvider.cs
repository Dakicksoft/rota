namespace Rota.Application.Common.Interfaces;

/// <summary>Matris noktası (boylam/enlem).</summary>
public readonly record struct MatrixPoint(double Longitude, double Latitude);

/// <summary>
/// Nokta çiftleri arası mesafe (metre) ve süre (saniye) matrisleri. <c>[i, j]</c> = i'den j'ye.
/// Süre bilinmiyorsa <see cref="DurationSeconds"/> null olabilir; çağıran ortalama hızdan türetir.
/// </summary>
public sealed record DistanceMatrix(long[,] DistanceMeters, double[,]? DurationSeconds);

/// <summary>
/// Rota optimizasyonuna mesafe/süre matrisi sağlar. Varsayılan uyarlama kuş uçuşu hesaplar
/// (dış servis gerektirmez); OSRM uyarlaması gerçek karayolu mesafesi verir ve servise
/// ulaşılamazsa sessizce kuş uçuşuna düşer — optimizasyon dış servis yüzünden hiç durmaz.
/// </summary>
public interface IDistanceMatrixProvider
{
    string Provider { get; }

    Task<DistanceMatrix> GetMatrixAsync(
        IReadOnlyList<MatrixPoint> points, CancellationToken cancellationToken = default);
}
