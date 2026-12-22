using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Filo ↔ Sürücü üyeliği (pivot). Şirkete bağlıdır (tenant izolasyonu).</summary>
public sealed class FleetDriver : BaseEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid FleetId { get; private set; }
    public Guid DriverId { get; private set; }

    private FleetDriver() { }

    public static FleetDriver Create(Guid fleetId, Guid driverId) =>
        new() { FleetId = fleetId, DriverId = driverId };
}
