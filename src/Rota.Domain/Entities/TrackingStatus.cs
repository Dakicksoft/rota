using NetTopologySuite.Geometries;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Takip durumu (Fleetbase <c>TrackingStatus</c>) — bir <see cref="TrackingNumber"/>'ın zaman
/// çizelgesindeki tek satır. Her aktivite geçişi bir satır ekler. <see cref="Code"/> büyük harf
/// aktivite kodudur (CREATED/DISPATCHED/COMPLETED…). Şirkete bağlıdır.
/// </summary>
public sealed class TrackingStatus : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid TrackingNumberId { get; private set; }
    public Guid? ProofId { get; private set; }

    public string Status { get; private set; } = null!;   // etiket (insan-okur)
    public string Code { get; private set; } = null!;     // "CREATED", "DISPATCHED"…
    public string? Details { get; private set; }
    public bool Complete { get; private set; }

    public Point? Location { get; private set; }
    public string? City { get; private set; }
    public string? Province { get; private set; }
    public string? Meta { get; private set; }

    private TrackingStatus() { }

    public static TrackingStatus Create(
        Guid trackingNumberId, string status, string code, string? details = null, bool complete = false,
        double? longitude = null, double? latitude = null, string? city = null, string? province = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        return new TrackingStatus
        {
            TrackingNumberId = trackingNumberId,
            Status = status.Trim(),
            Code = code.Trim().ToUpperInvariant(),
            Details = details?.Trim(),
            Complete = complete,
            Location = longitude.HasValue && latitude.HasValue ? GeoFactory.Point(longitude.Value, latitude.Value) : null,
            City = city?.Trim(),
            Province = province?.Trim(),
        };
    }
}
