using Rota.Domain.Common;
using Rota.Domain.Ledger;

namespace Rota.Domain.Entities;

/// <summary>
/// Kıymet sınıfı. Hem Tekdüzen hesap kodunu hem de amortisman kurallarını belirler.
/// </summary>
public enum AssetClass
{
    /// <summary>252 Binalar.</summary>
    Building = 0,

    /// <summary>253 Tesis, makine ve cihazlar — forklift, rampa, tartı.</summary>
    Machinery = 1,

    /// <summary>254 Taşıtlar — kamyon, çekici, römork.</summary>
    Vehicle = 2,

    /// <summary>
    /// 254 Taşıtlar (binek otomobil). Ayrı tutulur: binek otoda ilk yıl kıst amortisman
    /// zorunludur, kamyonda değildir.
    /// </summary>
    PassengerCar = 3,

    /// <summary>255 Demirbaşlar — bilgisayar, mobilya, telsiz.</summary>
    Fixture = 4,

    /// <summary>260 Haklar — yazılım lisansı, marka.</summary>
    Rights = 5,

    /// <summary>264 Özel maliyetler — kiralanan yere yapılan tesisat.</summary>
    Leasehold = 6,
}

/// <summary>Kıymetin durumu.</summary>
public enum FixedAssetStatus
{
    /// <summary>Kullanımda, amortismanı devam ediyor.</summary>
    Active = 0,

    /// <summary>Amortismanı tamamlandı, hâlâ kullanımda.</summary>
    FullyDepreciated = 1,

    /// <summary>Satıldı, hurdaya ayrıldı ya da kayıttan düşüldü.</summary>
    Disposed = 2,
}

/// <summary>
/// Sabit kıymet kartı.
///
/// <para><b>Neden gerekli:</b> filo araçları şirketin en büyük varlığı ama muhasebede
/// hiç yoktu — araç alımı gidere yazılırsa hem o yılın kârı gerçekdışı düşük çıkar hem
/// de bilançoda milyonlarca liralık varlık görünmez. Kıymet aktifleştirilir, ömrü boyunca
/// amortismanla giderleşir.</para>
/// </summary>
public sealed class FixedAsset : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Demirbaş numarası (<c>SK-2026-0001</c>).</summary>
    public string Number { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public AssetClass Class { get; private set; }

    /// <summary>Kıymet bir filo aracıysa araç kaydı — plaka ile eşleşsin diye.</summary>
    public Guid? VehicleId { get; private set; }

    public DateOnly AcquiredOn { get; private set; }

    /// <summary>İktisap bedeli (kuruş) — KDV hariç, aktifleştirilen tutar.</summary>
    public long Cost { get; private set; }

    /// <summary>Kalıntı (hurda) değer (kuruş).</summary>
    public long SalvageValue { get; private set; }

    public int UsefulLifeYears { get; private set; }
    public DepreciationMethod Method { get; private set; }

    /// <summary>Bugüne kadar ayrılan amortisman (kuruş).</summary>
    public long AccumulatedDepreciation { get; private set; }

    /// <summary>Son amortisman tahakkukunun dönemi — mükerrer tahakkuk engeli.</summary>
    public int? LastDepreciatedYear { get; private set; }
    public int? LastDepreciatedMonth { get; private set; }

    public FixedAssetStatus Status { get; private set; } = FixedAssetStatus.Active;

    public DateOnly? DisposedOn { get; private set; }

    /// <summary>Satış bedeli (kuruş) — hurdaya ayrılmışsa sıfır.</summary>
    public long? DisposalProceeds { get; private set; }

    public string Currency { get; private set; } = "TRY";
    public string? SerialNumber { get; private set; }
    public string? Location { get; private set; }
    public string? Notes { get; private set; }

    private FixedAsset() { }

    public static FixedAsset Create(
        string number, string name, AssetClass assetClass, DateOnly acquiredOn, long cost,
        int usefulLifeYears, DepreciationMethod method = DepreciationMethod.StraightLine,
        long salvageValue = 0, Guid? vehicleId = null, string? serialNumber = null,
        string? location = null, string currency = "TRY", string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cost);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(usefulLifeYears);
        ArgumentOutOfRangeException.ThrowIfNegative(salvageValue);

        if (salvageValue >= cost)
            throw new ArgumentException("Kalıntı değer iktisap bedelinden küçük olmalı.", nameof(salvageValue));

        return new FixedAsset
        {
            PublicId = PublicIdGenerator.New("asset"),
            Number = number.Trim(),
            Name = name.Trim(),
            Class = assetClass,
            AcquiredOn = acquiredOn,
            Cost = cost,
            SalvageValue = salvageValue,
            UsefulLifeYears = usefulLifeYears,
            Method = method,
            VehicleId = vehicleId,
            SerialNumber = serialNumber?.Trim(),
            Location = location?.Trim(),
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            Notes = notes?.Trim(),
        };
    }

    /// <summary>Net defter değeri = maliyet − birikmiş amortisman.</summary>
    public long BookValue => Cost - AccumulatedDepreciation;

    /// <summary>Amortismana tabi tutar.</summary>
    public long DepreciableAmount => Cost - SalvageValue;

    /// <summary>
    /// Binek otomobilde ilk yıl kıst amortisman zorunludur (VUK 320); kamyon, çekici ve
    /// diğer kıymetlerde iktisap ayı ne olursa olsun tam yıl ayrılır.
    /// </summary>
    public bool UsesProRataFirstYear => Class == AssetClass.PassengerCar;

    public IReadOnlyList<DepreciationYear> Schedule() =>
        DepreciationSchedule.Build(Cost, SalvageValue, UsefulLifeYears, Method,
            AcquiredOn, UsesProRataFirstYear);

    /// <summary>
    /// Verilen dönem bu kıymet için tahakkuk edilebilir mi. Aynı ay iki kez çalıştırılırsa
    /// amortisman iki katına çıkardı.
    /// </summary>
    public bool CanDepreciate(int year, int month)
    {
        if (Status != FixedAssetStatus.Active) return false;
        if (year < AcquiredOn.Year || (year == AcquiredOn.Year && month < AcquiredOn.Month)) return false;
        if (AccumulatedDepreciation >= DepreciableAmount) return false;

        if (LastDepreciatedYear is not { } lastYear || LastDepreciatedMonth is not { } lastMonth)
            return true;

        return year * 12 + month > lastYear * 12 + lastMonth;
    }

    /// <summary>Tahakkuku işler; amortismana tabi tutar biterse kıymet kapanır.</summary>
    public void ApplyDepreciation(long amount, int year, int month)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);

        AccumulatedDepreciation = Math.Min(AccumulatedDepreciation + amount, DepreciableAmount);
        LastDepreciatedYear = year;
        LastDepreciatedMonth = month;

        if (AccumulatedDepreciation >= DepreciableAmount)
            Status = FixedAssetStatus.FullyDepreciated;
    }

    /// <summary>Elden çıkarır; satış kâr/zararı çağıranda hesaplanır.</summary>
    public bool Dispose(DateOnly disposedOn, long proceeds)
    {
        if (Status == FixedAssetStatus.Disposed) return false;
        ArgumentOutOfRangeException.ThrowIfNegative(proceeds);

        Status = FixedAssetStatus.Disposed;
        DisposedOn = disposedOn;
        DisposalProceeds = proceeds;
        return true;
    }

    /// <summary>Satış kârı (artı) ya da zararı (eksi) — net defter değeriyle karşılaştırılır.</summary>
    public long DisposalGain => (DisposalProceeds ?? 0) - BookValue;

    /// <summary>Kıymetin aktifleştirildiği Tekdüzen hesabı.</summary>
    public string AssetAccountCode => Class switch
    {
        AssetClass.Building => ChartOfAccounts.Buildings,
        AssetClass.Machinery => ChartOfAccounts.PlantAndMachinery,
        AssetClass.Vehicle or AssetClass.PassengerCar => ChartOfAccounts.Vehicles,
        AssetClass.Fixture => ChartOfAccounts.Fixtures,
        AssetClass.Rights => ChartOfAccounts.IntangibleRights,
        AssetClass.Leasehold => ChartOfAccounts.LeaseholdImprovements,
        _ => ChartOfAccounts.Fixtures,
    };

    /// <summary>
    /// Birikmiş amortisman hesabı. Maddi kıymetlerde 257, maddi olmayanlarda 268 —
    /// ikisinin karışması bilançoda maddi olmayan duran varlıkları eksik gösterir.
    /// </summary>
    public string AccumulatedAccountCode => Class == AssetClass.Rights
        ? ChartOfAccounts.AccumulatedAmortisation
        : ChartOfAccounts.AccumulatedDepreciation;

    /// <summary>
    /// Amortisman gideri hesabı. Taşıt ve makine taşımanın doğrudan maliyetidir (740);
    /// ofis demirbaşı genel yönetim gideridir (770).
    /// </summary>
    public string ExpenseAccountCode => Class switch
    {
        AssetClass.Vehicle or AssetClass.Machinery => ChartOfAccounts.ServiceCost,
        _ => ChartOfAccounts.AdminExpenses,
    };

    public static string Label(AssetClass assetClass) => assetClass switch
    {
        AssetClass.Building => "Bina",
        AssetClass.Machinery => "Tesis, makine ve cihaz",
        AssetClass.Vehicle => "Taşıt (ticari)",
        AssetClass.PassengerCar => "Binek otomobil",
        AssetClass.Fixture => "Demirbaş",
        AssetClass.Rights => "Haklar ve yazılım",
        AssetClass.Leasehold => "Özel maliyet",
        _ => assetClass.ToString(),
    };

    public static string Label(FixedAssetStatus status) => status switch
    {
        FixedAssetStatus.Active => "Aktif",
        FixedAssetStatus.FullyDepreciated => "Amortismanı bitti",
        FixedAssetStatus.Disposed => "Elden çıkarıldı",
        _ => status.ToString(),
    };

    /// <summary>
    /// VUK amortisman listesinden yaygın faydalı ömürler — ekranda varsayılan olarak
    /// önerilir, kullanıcı değiştirebilir.
    /// </summary>
    public static int DefaultLifeYears(AssetClass assetClass) => assetClass switch
    {
        AssetClass.Building => 50,
        AssetClass.Machinery => 10,
        AssetClass.Vehicle => 5,
        AssetClass.PassengerCar => 5,
        AssetClass.Fixture => 5,
        AssetClass.Rights => 3,
        AssetClass.Leasehold => 5,
        _ => 5,
    };
}

/// <summary>
/// Tek bir dönemin amortisman tahakkuku. Kayıt tutulmazsa hangi ayın işlendiği
/// bilinemez ve dönem yeniden çalıştırıldığında amortisman ikiye katlanır.
/// </summary>
public sealed class DepreciationEntry : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid AssetId { get; private set; }

    public int Year { get; private set; }
    public int Month { get; private set; }

    /// <summary>O dönem ayrılan amortisman (kuruş).</summary>
    public long Amount { get; private set; }

    /// <summary>Tahakkuk sonrası birikmiş amortisman (kuruş).</summary>
    public long AccumulatedAfter { get; private set; }

    /// <summary>Tahakkuk sonrası net defter değeri (kuruş).</summary>
    public long BookValueAfter { get; private set; }

    private DepreciationEntry() { }

    public static DepreciationEntry Create(
        Guid assetId, int year, int month, long amount, long accumulatedAfter, long bookValueAfter) =>
        new()
        {
            AssetId = assetId,
            Year = year,
            Month = month,
            Amount = amount,
            AccumulatedAfter = accumulatedAfter,
            BookValueAfter = bookValueAfter,
        };

    public DateOnly Period => new(Year, Month, 1);
}
