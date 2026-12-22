using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Filo ↔ Araç üyeliği (pivot). Şirkete bağlıdır (tenant izolasyonu).</summary>
public sealed class FleetVehicle : BaseEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid FleetId { get; private set; }
    public Guid VehicleId { get; private set; }

    private FleetVehicle() { }

    public static FleetVehicle Create(Guid fleetId, Guid vehicleId) =>
        new() { FleetId = fleetId, VehicleId = vehicleId };
}
