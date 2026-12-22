using NetTopologySuite.Geometries;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Yakıt raporu (Fleetbase <c>FuelReport</c>) — sürücü/araç için yakıt alımı: kilometre, hacim, tutar
/// (kuruş), konum. Manuel veya sağlayıcı-import. Şirkete bağlıdır.
/// </summary>
public sealed class FuelReport : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid? DriverId { get; private set; }
    public Guid? VehicleId { get; private set; }
    public Guid? OrderId { get; private set; }

    /// <summary>
    /// Yakıtın harcandığı sefer. Sefer kârlılığı hesabında yakıt gideri buradan toplanır —
    /// bu yüzden <see cref="TripExpense"/> içinde ayrı bir yakıt türü yoktur (çift sayım olurdu).
    /// </summary>
    public Guid? ManifestId { get; private set; }

    public double? Odometer { get; private set; }
    public double? Volume { get; private set; }
    public string? VolumeUnit { get; private set; }   // "L"
    public long? Amount { get; private set; }          // kuruş (maliyet)
    public string Currency { get; private set; } = "TRY";
    public Point? Location { get; private set; }
    public string Status { get; private set; } = "pending";
    public string? Notes { get; private set; }

    private FuelReport() { }

    public static FuelReport Create(
        Guid? vehicleId, Guid? driverId, double? volume, string? volumeUnit, long? amount, string currency = "TRY",
        double? odometer = null, Guid? orderId = null, double? longitude = null, double? latitude = null, string? notes = null) =>
        new()
        {
            PublicId = PublicIdGenerator.New("fuel"),
            VehicleId = vehicleId,
            DriverId = driverId,
            Volume = volume,
            VolumeUnit = volumeUnit?.Trim(),
            Amount = amount,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            Odometer = odometer,
            OrderId = orderId,
            Location = longitude.HasValue && latitude.HasValue ? GeoFactory.Point(longitude.Value, latitude.Value) : null,
            Notes = notes?.Trim(),
            Status = "pending",
        };

    /// <summary>Yakıt alımını bir sefere bağlar (kârlılık hesabına girsin diye).</summary>
    public void AttachToManifest(Guid? manifestId) => ManifestId = manifestId;

    /// <summary>
    /// Fişten girilen bilgileri düzeltir.
    ///
    /// <para>Konum ve sefer bağı burada değişmiyor: konumu sürücü uygulaması pompada
    /// yazıyor, sefer bağını da kârlılık akışı kuruyor. Elle düzeltme fişteki rakamlar
    /// içindir — litre, tutar, kilometre.</para>
    /// </summary>
    public void Update(
        Guid? vehicleId, Guid? driverId, double? volume, string? volumeUnit,
        long? amount, double? odometer, string? notes)
    {
        VehicleId = vehicleId;
        DriverId = driverId;
        Volume = volume;
        VolumeUnit = volumeUnit?.Trim();
        Amount = amount;
        Odometer = odometer;
        Notes = notes?.Trim();
    }
}
