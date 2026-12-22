using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Filo (Fleetbase <c>Fleet</c>) — sürücü/araç gruplaması. Kendine referanslı hiyerarşi
/// (<see cref="ParentFleetId"/>), opsiyonel hizmet alanı/bölge/vendor bağı. Üyelik
/// <see cref="FleetDriver"/>/<see cref="FleetVehicle"/> pivotlarıyla yönetilir. Şirkete bağlıdır.
/// </summary>
public sealed class Fleet : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string? Task { get; private set; }
    public string Status { get; private set; } = "active";
    public string? Color { get; private set; }
    public Guid? ServiceAreaId { get; private set; }
    public Guid? ZoneId { get; private set; }
    public Guid? VendorId { get; private set; }
    public Guid? ParentFleetId { get; private set; }

    private Fleet() { }

    public static Fleet Create(
        string name, string? task = null, string? color = null,
        Guid? serviceAreaId = null, Guid? zoneId = null, Guid? vendorId = null, Guid? parentFleetId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new Fleet
        {
            PublicId = PublicIdGenerator.New("fleet"),
            Name = name.Trim(),
            Task = task?.Trim(),
            Color = color?.Trim(),
            ServiceAreaId = serviceAreaId,
            ZoneId = zoneId,
            VendorId = vendorId,
            ParentFleetId = parentFleetId,
            Status = "active",
        };
    }

    public void Update(string name, string? task, string? color, Guid? serviceAreaId, Guid? zoneId, Guid? vendorId, Guid? parentFleetId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Task = task?.Trim();
        Color = color?.Trim();
        ServiceAreaId = serviceAreaId;
        ZoneId = zoneId;
        VendorId = vendorId;
        ParentFleetId = parentFleetId;
    }

    public void SetStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        Status = status.Trim().ToLowerInvariant();
    }
}
