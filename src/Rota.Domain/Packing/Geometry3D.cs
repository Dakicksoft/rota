namespace Rota.Domain.Packing;

/// <summary>
/// Yük geometrisi <b>milimetre tam sayı</b> ile tutulur. Kayan noktalı aritmetik, çakışma ve
/// destek hesaplarında birikimli sapmaya yol açtığı için (iki kutu "neredeyse" bitişikken
/// çakışıyor görünür) tam sayı kullanılır — para tarafındaki kuruş kararıyla aynı gerekçe.
/// </summary>
public readonly record struct Dimensions3D(int LengthMm, int WidthMm, int HeightMm)
{
    public long VolumeMm3 => (long)LengthMm * WidthMm * HeightMm;

    /// <summary>Geçerli bir kutu mu — üç kenarın da pozitif olması gerekir.</summary>
    public bool IsValid => LengthMm > 0 && WidthMm > 0 && HeightMm > 0;

    /// <summary>İki ekseni takas eder (eksen-hizalı döndürme).</summary>
    public Dimensions3D Swap(Axis a, Axis b) => (a, b) switch
    {
        (Axis.X, Axis.Y) or (Axis.Y, Axis.X) => this with { LengthMm = WidthMm, WidthMm = LengthMm },
        (Axis.X, Axis.Z) or (Axis.Z, Axis.X) => this with { LengthMm = HeightMm, HeightMm = LengthMm },
        (Axis.Y, Axis.Z) or (Axis.Z, Axis.Y) => this with { WidthMm = HeightMm, HeightMm = WidthMm },
        _ => this,
    };
}

public enum Axis { X, Y, Z }

/// <summary>Kutunun kasa içindeki sol-arka-alt köşesinin konumu (mm).</summary>
public readonly record struct Position3D(int X, int Y, int Z);

/// <summary>Kutunun hangi eksen-hizalı dönüşlere izin verdiği.</summary>
[Flags]
public enum AllowedRotations
{
    None = 0,

    /// <summary>Yatayda çevirme (yaw) — çoğu koli için güvenli.</summary>
    RotateXY = 1,

    /// <summary>Yan yatırma (uzun kenar dikey).</summary>
    RotateXZ = 2,

    /// <summary>Diğer eksende yan yatırma.</summary>
    RotateYZ = 4,

    All = RotateXY | RotateXZ | RotateYZ,
}

/// <summary>İstifleme kuralı — üstüne yük konabilir mi, konabilirse ne kadar.</summary>
public enum StackingRule
{
    /// <summary>Üstüne başka yük konabilir.</summary>
    Stackable = 0,

    /// <summary>Üstüne yük konamaz; sütununun en üstünde olmalıdır.</summary>
    NotStackable = 1,

    /// <summary>Kırılabilir — üstüne yalnızca hafif yük konabilir (<c>MaxStackWeightOnTopKg</c>).</summary>
    FragileTopOnly = 2,

    /// <summary>
    /// En üstte olmalı ve <b>hiçbir şeyin üstüne konmamalı</b> — ilk teslim edilecek yük
    /// (en son yüklenir, en önce iner).
    /// </summary>
    MustBeOnTop = 3,
}

/// <summary>Elleçleme sınıfı — ileride ayrıştırma/uyumluluk kuralları için.</summary>
public enum CargoHandlingClass
{
    General = 0,
    Fragile = 1,
    Hazmat = 2,
    Refrigerated = 3,
    Liquid = 4,
}

/// <summary>Araç gövde tipi — hazır kasa ölçüsü şablonları için.</summary>
public enum CargoBodyType
{
    Van = 0,
    Truck7_5t = 1,
    Truck12t = 2,
    SemiTrailerStandard = 3,
    SemiTrailerMega = 4,
    Container20ft = 5,
    Container40ft = 6,
    /// <summary>40' High Cube — 40' konteynerden 30 cm yüksek; hafif ama hacimli yükün konteyneri.</summary>
    Container40ftHighCube = 7,
    /// <summary>45' High Cube — Avrupa iç hatlarında yaygın, palet genişliğine yakın uzun konteyner.</summary>
    Container45ftHighCube = 8,
    /// <summary>Frigorifik dorse — izolasyon yüzünden iç ölçüsü ve yükü standart dorseden küçüktür.</summary>
    ReeferTrailer = 9,
    Custom = 99,
}

/// <summary>
/// Türkiye'de yaygın araç gövdelerinin tipik iç kasa ölçüleri ve yük kapasiteleri.
/// Araç kaydı boş bırakıldığında varsayılan olarak kullanılır; gerçek ölçü her zaman araçtan gelir.
/// </summary>
public static class CargoBodyPresets
{
    /// <summary>Hazır kasa ölçüsü.</summary>
    /// <param name="DeckHeightMm">
    /// Kasa tabanının yerden tipik yüksekliği (yükleme rampası ve yerden toplam yük yüksekliği için).
    /// Konteynerde şasi üstündeki konteyner tabanı.
    /// </param>
    /// <param name="Axles">
    /// Tipik aks geometrisi; gerçek değerler araç ruhsatından ve üretici çiziminden girilmelidir.
    /// Konteynerde null: geometri şasiye bağlıdır, kutunun kendisi bilmez.
    /// </param>
    public sealed record Preset(
        CargoBodyType Type, string Name, Dimensions3D CargoBay, int MaxPayloadKg,
        int MaxFrontAxleLoadKg, int MaxRearAxleLoadKg, int DeckHeightMm, AxleProfile? Axles = null);

    /// <summary>İki akslı tipik çekici (4×2).</summary>
    private static readonly TractorAxles TypicalTractor = new(3_800, 600, 5_300, 2_300, 8_000, 11_500);

    private static AxleProfile SemiTrailer(int frontTareKg, int rearTareKg) => new()
    {
        FrontSupportMm = 1_600, RearSupportMm = 9_300, FrontTareKg = frontTareKg, RearTareKg = rearTareKg,
        MaxRearGrossKg = 24_000, MaxTotalGrossKg = 40_000, Tractor = TypicalTractor,
    };

    private static AxleProfile Rigid(
        int frontMm, int rearMm, int frontTareKg, int rearTareKg, int maxFrontKg, int maxRearKg, int maxTotalKg) => new()
    {
        FrontSupportMm = frontMm, RearSupportMm = rearMm, FrontTareKg = frontTareKg, RearTareKg = rearTareKg,
        MaxFrontGrossKg = maxFrontKg, MaxRearGrossKg = maxRearKg, MaxTotalGrossKg = maxTotalKg,
    };

    public static IReadOnlyList<Preset> All { get; } =
    [
        new(CargoBodyType.Van, "Panelvan", new Dimensions3D(3_000, 1_700, 1_800), 1_200, 700, 1_300, 550,
            Rigid(-1_600, 2_000, 1_250, 850, 1_850, 2_250, 3_500)),
        new(CargoBodyType.Truck7_5t, "Kamyon 7,5 t", new Dimensions3D(6_000, 2_400, 2_400), 3_500, 2_000, 4_000, 1_000,
            Rigid(-700, 3_500, 2_500, 1_500, 3_200, 5_600, 7_500)),
        new(CargoBodyType.Truck12t, "Kamyon 12 t", new Dimensions3D(7_200, 2_450, 2_500), 6_500, 3_500, 5_700, 1_100,
            Rigid(-800, 4_400, 3_000, 2_500, 4_800, 8_200, 12_000)),
        new(CargoBodyType.SemiTrailerStandard, "Tır (standart dorse)", new Dimensions3D(13_600, 2_450, 2_700), 24_000, 8_000, 18_000, 1_200,
            SemiTrailer(1_700, 4_800)),
        new(CargoBodyType.SemiTrailerMega, "Tır (mega dorse)", new Dimensions3D(13_600, 2_480, 3_000), 24_000, 8_000, 18_000, 950,
            SemiTrailer(1_700, 4_800)),
        new(CargoBodyType.Container20ft, "20' konteyner", new Dimensions3D(5_900, 2_350, 2_390), 21_700, 11_000, 11_000, 1_350),
        new(CargoBodyType.Container40ft, "40' konteyner", new Dimensions3D(12_030, 2_350, 2_390), 26_700, 13_000, 14_000, 1_350),
        new(CargoBodyType.Container40ftHighCube, "40' High Cube", new Dimensions3D(12_030, 2_350, 2_690), 26_460, 13_000, 14_000, 1_350),
        new(CargoBodyType.Container45ftHighCube, "45' High Cube", new Dimensions3D(13_550, 2_350, 2_690), 27_600, 13_000, 15_000, 1_350),
        new(CargoBodyType.ReeferTrailer, "Frigorifik dorse", new Dimensions3D(13_300, 2_440, 2_600), 22_000, 8_000, 18_000, 1_250,
            SemiTrailer(2_400, 5_600)),
    ];

    public static Preset? Find(CargoBodyType type) => All.FirstOrDefault(p => p.Type == type);
}
