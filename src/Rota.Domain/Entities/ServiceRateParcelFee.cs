using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Koli boyut/ağırlık ücret kademesi (Fleetbase <c>ServiceRateParcelFee</c>). <c>Parcel</c> yönteminde
/// her koli, boyut/ağırlığına uyan kademenin ücretiyle fiyatlanır. Şirkete bağlıdır.
/// </summary>
public sealed class ServiceRateParcelFee : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid ServiceRateId { get; private set; }

    public string? Size { get; private set; }        // "small" | "medium" | "large"
    public double? Length { get; private set; }
    public double? Width { get; private set; }
    public double? Height { get; private set; }
    public string? DimensionsUnit { get; private set; }
    public double? MaxWeight { get; private set; }    // bu kademenin üst ağırlık sınırı
    public string? WeightUnit { get; private set; }
    public long Fee { get; private set; }             // kuruş
    public string Currency { get; private set; } = "TRY";

    private ServiceRateParcelFee() { }

    public static ServiceRateParcelFee Create(
        Guid serviceRateId, long fee, string? size = null, double? maxWeight = null, string? weightUnit = null,
        double? length = null, double? width = null, double? height = null, string? dimensionsUnit = null,
        string currency = "TRY") =>
        new()
        {
            ServiceRateId = serviceRateId,
            Fee = fee,
            Size = size?.Trim().ToLowerInvariant(),
            MaxWeight = maxWeight,
            WeightUnit = weightUnit?.Trim(),
            Length = length,
            Width = width,
            Height = height,
            DimensionsUnit = dimensionsUnit?.Trim(),
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
        };
}
