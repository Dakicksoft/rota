using NetTopologySuite.Geometries;
using Rota.Domain.Common;
using Rota.Domain.Packing;
using Rota.Domain.Enums;

namespace Rota.Domain.Entities;

/// <summary>
/// Araç (Fleetbase <c>Vehicle</c>) — spatial konum, durum/çevrimiçi, kimlik (make/model/year/VIN),
/// plaka ve opsiyonel vendor bağı. Şirkete bağlıdır (soft-delete + audit + tenant + public_id).
/// Finans/telematik/orchestrator alanları sonraki fazlara ertelendi.
/// </summary>
public sealed class Vehicle : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string? PlateNumber { get; private set; }

    /// <summary>
    /// Aracın türü: tek parça kamyon, çekici ya da dorse. Türkiye'de FTL operasyonunun
    /// standart pratiği çekici–dorse ayrımıdır: dorse ayrı plakaya, ayrı muayeneye ve
    /// ayrı sigortaya tabidir; bir çekici gün içinde iki üç dorse çeker (drop &amp; hook).
    /// Hepsini tek "araç" saymak, dorsenin muayenesinin hiç takip edilmemesi demekti.
    /// </summary>
    public VehicleUnitType UnitType { get; private set; } = VehicleUnitType.Rigid;

    /// <summary>Aracın türünü belirler (çekici / dorse / tek parça).</summary>
    public void SetUnitType(VehicleUnitType unitType) => UnitType = unitType;
    public string? Make { get; private set; }
    public string? Model { get; private set; }
    public int? Year { get; private set; }
    public string? Vin { get; private set; }
    public Guid? VendorId { get; private set; }

    public VehicleStatus Status { get; private set; } = VehicleStatus.Available;
    public bool Online { get; private set; }

    // ── Orkestrasyon (Faz 2g) ─────────────────────────────────────────────────
    public string? Skills { get; private set; }   // JSON dizi
    public int? MaxTasks { get; private set; }

    // ── Yük alanı (3D yük planlaması) ───────────────────────────────────────
    /// <summary>Gövde tipi — hazır kasa şablonu (tır, kamyon, konteyner…).</summary>
    public CargoBodyType? BodyType { get; private set; }

    /// <summary>İç kasa uzunluğu (mm). Ölçüler mm tam sayıdır; bkz. <see cref="Dimensions3D"/>.</summary>
    public int? CargoBayLengthMm { get; private set; }
    public int? CargoBayWidthMm { get; private set; }
    public int? CargoBayHeightMm { get; private set; }

    /// <summary>Azami yük (kg) — dara hariç taşınabilecek toplam ağırlık.</summary>
    public int? MaxPayloadKg { get; private set; }

    /// <summary>Aks yükü sınırları (kg) — yük dağılımı denetimi için.</summary>
    public int? MaxFrontAxleLoadKg { get; private set; }
    public int? MaxRearAxleLoadKg { get; private set; }

    /// <summary>Kapı açıklığı (mm) — bu ölçüden büyük parça araca sokulamaz.</summary>
    public int? DoorWidthMm { get; private set; }
    public int? DoorHeightMm { get; private set; }

    /// <summary>Kasa tabanının yerden yüksekliği (mm); boşsa gövde şablonunun tipik değeri kullanılır.</summary>
    public int? DeckHeightMm { get; private set; }

    /// <summary>Aks geometrisi ve dingil bölgeleri; boşsa yük kasa uçlarına doğrusal paylaştırılır.</summary>
    public AxleProfile? AxleProfile { get; private set; }

    // ── Ekipman ve soğuk zincir (Adım 7) ────────────────────────────────────
    // Gövde tipi kasanın ölçüsünü, ekipman ise donanımını söyler; ikisi dik eksendir.

    /// <summary>Kasanın donanımı — tenteli, frigorifik, açık platform…</summary>
    public EquipmentType? Equipment { get; private set; }

    /// <summary>Soğutma ünitesinin inebildiği en düşük sıcaklık (°C).</summary>
    public decimal? MinTemperatureC { get; private set; }

    /// <summary>Soğutma ünitesinin koruyabildiği en yüksek sıcaklık (°C).</summary>
    public decimal? MaxTemperatureC { get; private set; }

    /// <summary>Çok bölmeli frigo — aynı kasada farklı sıcaklık rejimleri taşınabilir.</summary>
    public bool HasMultiTemperature { get; private set; }

    /// <summary>Son bilinen konum (WGS84 / SRID 4326). Henüz konum yoksa null.</summary>
    public Point? Location { get; private set; }
    public double? Heading { get; private set; }
    public double? Speed { get; private set; }
    public double? Altitude { get; private set; }
    public DateTime? LocationUpdatedAt { get; private set; }

    private Vehicle() { }

    public static Vehicle Create(
        string name, string? plateNumber = null, string? make = null, string? model = null,
        int? year = null, string? vin = null, Guid? vendorId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new Vehicle
        {
            PublicId = PublicIdGenerator.New("vehicle"),
            Name = name.Trim(),
            PlateNumber = plateNumber?.Trim(),
            Make = make?.Trim(),
            Model = model?.Trim(),
            Year = year,
            Vin = vin?.Trim(),
            VendorId = vendorId,
            Status = VehicleStatus.Available,
        };
    }

    public void Update(string name, string? plateNumber, string? make, string? model, int? year, string? vin, Guid? vendorId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        PlateNumber = plateNumber?.Trim();
        Make = make?.Trim();
        Model = model?.Trim();
        Year = year;
        Vin = vin?.Trim();
        VendorId = vendorId;
    }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    public void ChangeStatus(VehicleStatus status) => Status = status;

    public void SetOnline(bool online) => Online = online;

    public void SetOrchestration(string? skills, int? maxTasks)
    {
        Skills = skills;
        MaxTasks = maxTasks;
    }

    /// <summary>
    /// Yük alanı ölçülerini ve kapasitesini belirler. Ölçüler <b>milimetre</b>, ağırlıklar
    /// kilogramdır. Yük planlaması yalnızca bu bilgiler dolu olduğunda yapılabilir.
    /// </summary>
    public void SetCargoBody(
        CargoBodyType bodyType, Dimensions3D cargoBay, int maxPayloadKg,
        int? maxFrontAxleLoadKg = null, int? maxRearAxleLoadKg = null,
        int? doorWidthMm = null, int? doorHeightMm = null, int? deckHeightMm = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxPayloadKg);
        if (deckHeightMm is < 0) throw new ArgumentOutOfRangeException(nameof(deckHeightMm));

        BodyType = bodyType;
        CargoBayLengthMm = cargoBay.LengthMm;
        CargoBayWidthMm = cargoBay.WidthMm;
        CargoBayHeightMm = cargoBay.HeightMm;
        MaxPayloadKg = maxPayloadKg;
        MaxFrontAxleLoadKg = maxFrontAxleLoadKg;
        MaxRearAxleLoadKg = maxRearAxleLoadKg;
        DoorWidthMm = doorWidthMm;
        DoorHeightMm = doorHeightMm;
        DeckHeightMm = deckHeightMm ?? CargoBodyPresets.Find(bodyType)?.DeckHeightMm;
        // Geometri eski kasaya göreydi; yeni kasayla sessizce yanlış hesap üretmesin.
        AxleProfile = null;
    }

    /// <summary>Aks yükü sınırlarını ve aks geometrisini belirler; profil null ise basit model kullanılır.</summary>
    public void SetAxles(int? maxFrontAxleLoadKg, int? maxRearAxleLoadKg, AxleProfile? profile)
    {
        if (profile?.Validate(CargoBayLengthMm ?? 0) is { } error) throw new ArgumentException(error, nameof(profile));

        MaxFrontAxleLoadKg = maxFrontAxleLoadKg;
        MaxRearAxleLoadKg = maxRearAxleLoadKg;
        AxleProfile = profile;
    }

    /// <summary>Hazır gövde şablonundan ölçüleri uygular (Tır, 20' konteyner vb.).</summary>
    /// <summary>
    /// Ekipman ve soğutma aralığını belirler. Frigorifik olmayan araçta sıcaklık aralığı
    /// tutulmaz — soğutma ünitesi yoksa aralık anlamsızdır ve yanlış eşleştirme üretir.
    /// </summary>
    public void SetEquipment(
        EquipmentType? equipment, decimal? minTemperatureC = null, decimal? maxTemperatureC = null,
        bool hasMultiTemperature = false)
    {
        Equipment = equipment;

        if (equipment is EquipmentType.Reefer)
        {
            if (minTemperatureC is { } min && maxTemperatureC is { } max && min > max)
                throw new ArgumentException("En düşük sıcaklık en yüksekten büyük olamaz.", nameof(minTemperatureC));

            MinTemperatureC = minTemperatureC;
            MaxTemperatureC = maxTemperatureC;
            HasMultiTemperature = hasMultiTemperature;
        }
        else
        {
            MinTemperatureC = null;
            MaxTemperatureC = null;
            HasMultiTemperature = false;
        }
    }

    /// <summary>Soğuk zincir taşıyabilir mi?</summary>
    public bool IsRefrigerated => Equipment is EquipmentType.Reefer;

    public bool ApplyBodyPreset(CargoBodyType bodyType)
    {
        if (CargoBodyPresets.Find(bodyType) is not { } preset) return false;

        SetCargoBody(preset.Type, preset.CargoBay, preset.MaxPayloadKg,
            preset.MaxFrontAxleLoadKg, preset.MaxRearAxleLoadKg);
        AxleProfile = preset.Axles;
        return true;
    }

    /// <summary>Yük alanı ölçüleri tanımlı mı — plan üretilebilmesi için gerekir.</summary>
    public bool HasCargoBay =>
        CargoBayLengthMm is > 0 && CargoBayWidthMm is > 0 && CargoBayHeightMm is > 0;

    /// <summary>Yük alanı (mm). Ölçüler tanımlı değilse null.</summary>
    public Dimensions3D? CargoBay => HasCargoBay
        ? new Dimensions3D(CargoBayLengthMm!.Value, CargoBayWidthMm!.Value, CargoBayHeightMm!.Value)
        : null;

    /// <summary>Aracın konumunu ve hareket verisini günceller (boylam/enlem).</summary>
    public void UpdateLocation(double longitude, double latitude, DateTime at, double? heading = null, double? speed = null, double? altitude = null)
    {
        Location = GeoFactory.Point(longitude, latitude);
        LocationUpdatedAt = at;
        Heading = heading;
        Speed = speed;
        Altitude = altitude;
    }
}
