using NetTopologySuite.Geometries;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Hizmet alanı (Fleetbase <c>ServiceArea</c>) — <see cref="MultiPolygon"/> geofence. Fiyatlandırma
/// ve operasyon kapsamı belirler; kendine referanslı hiyerarşi (<see cref="ParentId"/>) ve
/// alt bölgeler (<see cref="Zone"/>) içerir. Şirkete bağlıdır.
/// </summary>
public sealed class ServiceArea : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid? ParentId { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Type { get; private set; }
    public string? Country { get; private set; }

    /// <summary>Geofence sınırı (WGS84 / SRID 4326). Henüz çizilmemişse null.</summary>
    public MultiPolygon? Border { get; private set; }

    public string? Color { get; private set; }
    public string? StrokeColor { get; private set; }
    public string Status { get; private set; } = "active";

    private ServiceArea() { }

    public static ServiceArea Create(string name, string? type = null, string? country = null, Guid? parentId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new ServiceArea
        {
            PublicId = PublicIdGenerator.New("sa"),
            Name = name.Trim(),
            Type = type?.Trim(),
            Country = country?.Trim(),
            ParentId = parentId,
            Status = "active",
        };
    }

    public void SetBorder(MultiPolygon border) => Border = border;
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

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }
}
