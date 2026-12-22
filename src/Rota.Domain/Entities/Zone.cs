using NetTopologySuite.Geometries;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Bölge (Fleetbase <c>Zone</c>) — <see cref="Polygon"/> geofence, bir <see cref="ServiceArea"/>'ya
/// bağlıdır. Fiyatlandırma ve operasyon için daha ince kapsam. Şirkete bağlıdır.
/// </summary>
public sealed class Zone : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid ServiceAreaId { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }

    /// <summary>Geofence sınırı (WGS84 / SRID 4326). Henüz çizilmemişse null.</summary>
    public Polygon? Border { get; private set; }

    public string? Color { get; private set; }
    public string? StrokeColor { get; private set; }
    public string Status { get; private set; } = "active";

    private Zone() { }

    public static Zone Create(Guid serviceAreaId, string name, string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (serviceAreaId == Guid.Empty)
            throw new ArgumentException("ServiceAreaId gereklidir.", nameof(serviceAreaId));

        return new Zone
        {
            PublicId = PublicIdGenerator.New("zone"),
            ServiceAreaId = serviceAreaId,
            Name = name.Trim(),
            Description = description?.Trim(),
            Status = "active",
        };
    }

    public void SetBorder(Polygon border) => Border = border;
    public void ClearBorder() => Border = null;

    public void SetColors(string? color, string? strokeColor)
    {
        Color = color?.Trim();
        StrokeColor = strokeColor?.Trim();
    }

    public void SetStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        Status = status.Trim().ToLowerInvariant();
    }
}
