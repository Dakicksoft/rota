using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Kademeli/bölgesel ücret satırı (Fleetbase <c>ServiceRateFee</c>). <c>MultiZoneDistance</c>
/// yönteminde mesafe aralığına (<see cref="Min"/>/<see cref="Max"/>) ya da bölgeye göre ücret.
/// <see cref="IsFallback"/> hiçbir aralık uymazsa devreye girer. Şirkete bağlıdır.
/// </summary>
public sealed class ServiceRateFee : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid ServiceRateId { get; private set; }

    public double? Min { get; private set; }        // mesafe aralığı (birim: rate.PerUnitType)
    public double? Max { get; private set; }
    public long Fee { get; private set; }           // kuruş
    public string Currency { get; private set; } = "TRY";

    // Çok-bölgeli kurallar.
    public Guid? ZoneId { get; private set; }
    public Guid? ServiceAreaId { get; private set; }
    public int Priority { get; private set; }
    public bool IsFallback { get; private set; }
    public string? Label { get; private set; }

    private ServiceRateFee() { }

    public static ServiceRateFee Create(
        Guid serviceRateId, long fee, double? min = null, double? max = null, string currency = "TRY",
        Guid? zoneId = null, Guid? serviceAreaId = null, int priority = 0, bool isFallback = false, string? label = null) =>
        new()
        {
            ServiceRateId = serviceRateId,
            Fee = fee,
            Min = min,
            Max = max,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            ZoneId = zoneId,
            ServiceAreaId = serviceAreaId,
            Priority = priority,
            IsFallback = isFallback,
            Label = label?.Trim(),
        };
}
