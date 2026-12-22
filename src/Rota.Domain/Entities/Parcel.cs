using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Koli/paket (Fleetbase <c>Entity</c> — C#'ın <c>BaseEntity</c>/<c>IEntity</c> ile çakışmaması için
/// <b>Parcel</b> adı). Bir <see cref="Payload"/> içindeki taşınabilir öğe: boyut/ağırlık, beyan değeri,
/// barkod/QR, hedef adres. Şirkete bağlıdır.
/// </summary>
public sealed class Parcel : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid PayloadId { get; private set; }
    public Guid? DestinationId { get; private set; }        // Place
    public Guid? TrackingNumberId { get; private set; }

    public string Name { get; private set; } = null!;
    public string? Type { get; private set; }
    public string? Description { get; private set; }
    public string? Sku { get; private set; }
    public string? Barcode { get; private set; }
    public string? QrCode { get; private set; }

    public double? Weight { get; private set; }
    public string? WeightUnit { get; private set; }
    public double? Length { get; private set; }
    public double? Width { get; private set; }
    public double? Height { get; private set; }
    public string? DimensionsUnit { get; private set; }

    public long? DeclaredValue { get; private set; }        // kuruş
    public string? Currency { get; private set; }
    public string? Meta { get; private set; }

    private Parcel() { }

    public static Parcel Create(
        Guid payloadId, string name, string? type = null, string? description = null,
        double? weight = null, string? weightUnit = null,
        double? length = null, double? width = null, double? height = null, string? dimensionsUnit = null,
        long? declaredValue = null, string? currency = null,
        string? sku = null, string? barcode = null, string? qrCode = null, Guid? destinationId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new Parcel
        {
            PublicId = PublicIdGenerator.New("parcel"),
            PayloadId = payloadId,
            Name = name.Trim(),
            Type = type?.Trim(),
            Description = description?.Trim(),
            Weight = weight,
            WeightUnit = weightUnit?.Trim(),
            Length = length,
            Width = width,
            Height = height,
            DimensionsUnit = dimensionsUnit?.Trim(),
            DeclaredValue = declaredValue,
            Currency = currency?.Trim().ToUpperInvariant(),
            Sku = sku?.Trim(),
            Barcode = barcode?.Trim(),
            QrCode = qrCode?.Trim(),
            DestinationId = destinationId,
        };
    }

    public void SetTrackingNumber(Guid trackingNumberId) => TrackingNumberId = trackingNumberId;
}
