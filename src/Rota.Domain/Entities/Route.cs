using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Bir siparişin hesaplanmış rotası (Fleetbase <c>Route</c>) — geometri/bacaklar JSON'da,
/// toplam mesafe (metre) ve süre (saniye). Dispatch/optimizasyon sırasında üretilir.
/// <see cref="OrderId"/> gevşek referanstır (Order aggregate'i Faz 2c). Şirkete bağlıdır.
/// </summary>
public sealed class Route : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid? OrderId { get; private set; }

    /// <summary>Rota geometrisi ve bacakları (JSON).</summary>
    public string? Details { get; private set; }
    public double? TotalDistance { get; private set; }
    public double? TotalTime { get; private set; }

    private Route() { }

    public static Route Create(Guid? orderId, string? details, double? totalDistance, double? totalTime) =>
        new()
        {
            OrderId = orderId,
            Details = details,
            TotalDistance = totalDistance,
            TotalTime = totalTime,
        };

    public void Update(string? details, double? totalDistance, double? totalTime)
    {
        Details = details;
        TotalDistance = totalDistance;
        TotalTime = totalTime;
    }
}
