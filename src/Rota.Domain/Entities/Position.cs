using NetTopologySuite.Geometries;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// GPS kırıntısı (Fleetbase <c>Position</c>) — sürücü/araç konum akışı. Yüksek hacimli, append-only
/// (soft-delete yok). Polimorfik özne (<see cref="SubjectType"/>: <c>driver</c>/<c>vehicle</c>).
/// Şirkete bağlıdır. Gerçek-zamanlı takip Faz 2f'te yazar/okur.
/// </summary>
public sealed class Position : BaseEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public string SubjectType { get; private set; } = null!;  // "driver" | "vehicle"
    public Guid SubjectId { get; private set; }
    public Guid? OrderId { get; private set; }
    public Guid? DestinationId { get; private set; }

    public Point Coordinates { get; private set; } = null!;
    public double? Heading { get; private set; }
    public double? Bearing { get; private set; }
    public double? Speed { get; private set; }
    public double? Altitude { get; private set; }
    public DateTime RecordedAt { get; private set; }

    private Position() { }

    public static Position Record(
        string subjectType, Guid subjectId, double longitude, double latitude, DateTime recordedAt,
        double? heading = null, double? bearing = null, double? speed = null, double? altitude = null,
        Guid? orderId = null, Guid? destinationId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectType);
        return new Position
        {
            SubjectType = subjectType.Trim().ToLowerInvariant(),
            SubjectId = subjectId,
            Coordinates = GeoFactory.Point(longitude, latitude),
            RecordedAt = recordedAt,
            Heading = heading,
            Bearing = bearing,
            Speed = speed,
            Altitude = altitude,
            OrderId = orderId,
            DestinationId = destinationId,
        };
    }
}
