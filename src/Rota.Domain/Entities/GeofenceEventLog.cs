using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Geofence olay kaydı (Fleetbase <c>GeofenceEventLog</c>) — bir sürücü/araç bir <c>zone</c> ya da
/// <c>service_area</c>'ya girdi/çıktı/bekledi. Şirkete bağlıdır; geofence motoru (Faz 2f) yazar.
/// </summary>
public sealed class GeofenceEventLog : BaseEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid? DriverId { get; private set; }
    public Guid? VehicleId { get; private set; }
    public Guid? OrderId { get; private set; }

    public Guid GeofenceId { get; private set; }
    public string GeofenceType { get; private set; } = null!;  // "zone" | "service_area"
    public string? GeofenceName { get; private set; }

    public string EventType { get; private set; } = null!;      // "entered" | "exited" | "dwelled"
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public double? SpeedKmh { get; private set; }
    public int? DwellDurationMinutes { get; private set; }
    public DateTime OccurredAt { get; private set; }

    private GeofenceEventLog() { }

    public static GeofenceEventLog Create(
        Guid geofenceId, string geofenceType, string eventType, double latitude, double longitude, DateTime occurredAt,
        Guid? driverId = null, Guid? vehicleId = null, Guid? orderId = null, string? geofenceName = null,
        double? speedKmh = null, int? dwellDurationMinutes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(geofenceType);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        return new GeofenceEventLog
        {
            GeofenceId = geofenceId,
            GeofenceType = geofenceType.Trim().ToLowerInvariant(),
            GeofenceName = geofenceName?.Trim(),
            EventType = eventType.Trim().ToLowerInvariant(),
            Latitude = latitude,
            Longitude = longitude,
            OccurredAt = occurredAt,
            DriverId = driverId,
            VehicleId = vehicleId,
            OrderId = orderId,
            SpeedKmh = speedKmh,
            DwellDurationMinutes = dwellDurationMinutes,
        };
    }
}
