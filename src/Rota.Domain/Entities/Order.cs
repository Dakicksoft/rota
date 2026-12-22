using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Sipariş (Fleetbase <c>Order</c>) — Fleet-Ops'un aggregate kökü. Polimorfik müşteri/kolaylaştırıcı
/// (<c>CustomerType</c>/<c>FacilitatorType</c> = contact/vendor), 1:1 <see cref="PayloadId"/>, atanmış
/// sürücü/araç, tracking number ve yapılandırılabilir tip (<see cref="OrderConfigId"/>). Referanslar
/// gevşek Guid'dir (Fleetbase stili). Tam yaşam döngüsü/Flow motoru Faz 2d'de genişler.
/// </summary>
public sealed class Order : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;
    public string? InternalId { get; private set; }

    public string Type { get; private set; } = "transport";
    public string Status { get; private set; } = "created";

    // Polimorfik müşteri / kolaylaştırıcı (contact | vendor).
    public Guid? CustomerId { get; private set; }
    public string? CustomerType { get; private set; }
    public Guid? FacilitatorId { get; private set; }
    public string? FacilitatorType { get; private set; }

    // Gevşek referanslar.
    public Guid PayloadId { get; private set; }
    public Guid? OrderConfigId { get; private set; }
    public Guid? TrackingNumberId { get; private set; }
    public Guid? DriverAssignedId { get; private set; }
    public Guid? VehicleAssignedId { get; private set; }
    public Guid? RouteId { get; private set; }

    // Durum bayrakları & zamanlama.
    public bool Dispatched { get; private set; }
    public DateTime? DispatchedAt { get; private set; }
    public bool Started { get; private set; }
    public DateTime? StartedAt { get; private set; }
    public bool Adhoc { get; private set; }
    public DateTime? ScheduledAt { get; private set; }
    public bool PodRequired { get; private set; }
    public string? PodMethod { get; private set; }
    public double? Distance { get; private set; }
    public double? Time { get; private set; }
    public string? Notes { get; private set; }
    public string? Meta { get; private set; }

    private Order() { }

    public static Order Create(
        Guid payloadId, string type = "transport", Guid? orderConfigId = null,
        Guid? customerId = null, string? customerType = null,
        Guid? facilitatorId = null, string? facilitatorType = null,
        DateTime? scheduledAt = null, bool podRequired = false, string? podMethod = null,
        string? notes = null, string? internalId = null)
    {
        return new Order
        {
            PublicId = PublicIdGenerator.New("order"),
            PayloadId = payloadId,
            Type = string.IsNullOrWhiteSpace(type) ? "transport" : type.Trim().ToLowerInvariant(),
            OrderConfigId = orderConfigId,
            CustomerId = customerId,
            CustomerType = customerType?.Trim().ToLowerInvariant(),
            FacilitatorId = facilitatorId,
            FacilitatorType = facilitatorType?.Trim().ToLowerInvariant(),
            ScheduledAt = scheduledAt,
            PodRequired = podRequired,
            PodMethod = podMethod?.Trim(),
            Notes = notes?.Trim(),
            InternalId = internalId?.Trim(),
            Status = "created",
        };
    }

    public void SetTrackingNumber(Guid trackingNumberId) => TrackingNumberId = trackingNumberId;

    public void SetStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        Status = status.Trim().ToLowerInvariant();
    }

    /// <summary>Sürücü/araç atar (temel; adhoc closest-driver ve Flow doğrulaması Faz 2d).</summary>
    public void Assign(Guid? driverId, Guid? vehicleId)
    {
        DriverAssignedId = driverId;
        VehicleAssignedId = vehicleId;
    }

    public void Dispatch(DateTime at)
    {
        Dispatched = true;
        DispatchedAt = at;
        Status = "dispatched";
    }

    public void Start(DateTime at)
    {
        Started = true;
        StartedAt = at;
        Status = "started";
    }

    public void Complete() => Status = "completed";

    public void Cancel() => Status = "canceled";

    public void SetRoute(Guid? routeId, double? distance, double? time)
    {
        RouteId = routeId;
        Distance = distance;
        Time = time;
    }
}
