using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Okutmanın hangi aşamada yapıldığı.</summary>
public enum ParcelScanType
{
    /// <summary>Araca yükleme.</summary>
    Load = 0,

    /// <summary>Aktarma/depoya boşaltma.</summary>
    Unload = 1,

    /// <summary>Alıcıya teslim.</summary>
    Delivery = 2,

    /// <summary>İade alma.</summary>
    Return = 3,
}

/// <summary>Okutmanın sonucu — sürücüye anında gösterilir.</summary>
public enum ParcelScanResult
{
    /// <summary>Doğru koli, doğru durak.</summary>
    Matched = 0,

    /// <summary>Koli bu siparişe ait ama bu durağa değil.</summary>
    WrongStop = 1,

    /// <summary>Bu barkod siparişin kolileri arasında yok.</summary>
    UnknownBarcode = 2,

    /// <summary>Aynı koli aynı aşamada zaten okutulmuş.</summary>
    Duplicate = 3,
}

/// <summary>
/// Tek bir barkod okutma kaydı.
///
/// <para><b>Neden kayıt tutulur:</b> "koli araca yüklendi mi, doğru adrese mi indirildi"
/// sorusu teslimat tartışmalarının merkezinde. Okutma anlık bir doğrulama değil, sonradan
/// bakılacak bir kanıttır — hatalı okutmalar da saklanır, çünkü yanlış kutunun araca
/// girdiğini gösteren tek iz odur.</para>
/// </summary>
public sealed class ParcelScan : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid OrderId { get; private set; }

    /// <summary>Eşleşen koli; barkod tanınmadıysa null.</summary>
    public Guid? ParcelId { get; private set; }

    public Guid? WaypointId { get; private set; }

    /// <summary>Okutulan hâli — cihazdan geldiği gibi.</summary>
    public string Barcode { get; private set; } = null!;

    /// <summary>Karşılaştırma anahtarı.</summary>
    public string NormalizedBarcode { get; private set; } = null!;

    public ParcelScanType ScanType { get; private set; }
    public ParcelScanResult Result { get; private set; }

    public Guid? DriverId { get; private set; }
    public double? Latitude { get; private set; }
    public double? Longitude { get; private set; }

    public DateTime ScannedAt { get; private set; }
    public string? Note { get; private set; }

    private ParcelScan() { }

    public static ParcelScan Create(
        Guid orderId, string barcode, ParcelScanType scanType, ParcelScanResult result,
        DateTime scannedAt, Guid? parcelId = null, Guid? waypointId = null, Guid? driverId = null,
        double? latitude = null, double? longitude = null, string? note = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(barcode);

        return new ParcelScan
        {
            OrderId = orderId,
            ParcelId = parcelId,
            WaypointId = waypointId,
            Barcode = barcode.Trim(),
            NormalizedBarcode = NormalizeBarcode(barcode),
            ScanType = scanType,
            Result = result,
            DriverId = driverId,
            Latitude = latitude,
            Longitude = longitude,
            ScannedAt = scannedAt,
            Note = note?.Trim(),
        };
    }

    /// <summary>
    /// Barkod karşılaştırma anahtarı: büyük harf, harf ve rakam dışındaki her şey atılır.
    /// Okuyucular aynı etiketi kimi zaman boşluklu, kimi zaman tireli döndürür.
    /// </summary>
    public static string NormalizeBarcode(string? barcode)
    {
        if (string.IsNullOrWhiteSpace(barcode)) return string.Empty;

        return new string(barcode.Trim().ToUpperInvariant()
            .Where(char.IsLetterOrDigit)
            .ToArray());
    }

    public bool IsSuccessful => Result == ParcelScanResult.Matched;

    public static string Label(ParcelScanResult result) => result switch
    {
        ParcelScanResult.Matched => "Doğrulandı",
        ParcelScanResult.WrongStop => "Yanlış durak",
        ParcelScanResult.UnknownBarcode => "Tanınmayan barkod",
        ParcelScanResult.Duplicate => "Zaten okutulmuş",
        _ => result.ToString(),
    };

    public static string Label(ParcelScanType type) => type switch
    {
        ParcelScanType.Load => "Yükleme",
        ParcelScanType.Unload => "Boşaltma",
        ParcelScanType.Delivery => "Teslim",
        ParcelScanType.Return => "İade",
        _ => type.ToString(),
    };
}
