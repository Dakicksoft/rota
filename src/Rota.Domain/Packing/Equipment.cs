namespace Rota.Domain.Packing;

/// <summary>
/// Araç ekipmanı — kasanın <b>donanımı</b>. <see cref="CargoBodyType"/> ile dik eksenlerdir:
/// biri kasanın ölçüsünü (tır mı panelvan mı), bu ise türünü (frigo mu açık platform mu)
/// söyler. "Frigorifik tır" ikisinin bileşimidir.
/// </summary>
public enum EquipmentType
{
    /// <summary>Tenteli — Türkiye'de en yaygın; yandan ve üstten yükleme yapılabilir.</summary>
    Curtainsider = 0,

    /// <summary>Kapalı kasa (sandık) — arkadan yükleme, hava koşullarına tam kapalı.</summary>
    DryBox = 1,

    /// <summary>Frigorifik — soğutma üniteli; gıda ve ilaç taşımacılığının şartı.</summary>
    Reefer = 2,

    /// <summary>Açık platform — üstü açık, vinçle yükleme; branda ile örtülür.</summary>
    Flatbed = 3,

    /// <summary>Lowbed / havuzlu — iş makinesi ve gabari dışı yük.</summary>
    Lowbed = 4,

    /// <summary>Damperli — hafriyat, kum, çakıl.</summary>
    Tipper = 5,

    /// <summary>Silobas — dökme kuru yük (çimento, un, yem).</summary>
    Silo = 6,

    /// <summary>Tanker — sıvı ve akaryakıt.</summary>
    Tanker = 7,

    /// <summary>Konteyner şasi — yalnızca konteyner taşır.</summary>
    ContainerChassis = 8,

    /// <summary>Yalnızca çekici — dorse müşteriye ait.</summary>
    PowerOnly = 9,
}

/// <summary>
/// Soğuk zincir sınıfı — yükün korunması gereken sıcaklık rejimi.
///
/// <para>Sınıflar TR gıda ve ilaç mevzuatındaki yerleşik aralıklara karşılık gelir; serbest
/// sıcaklık girmek yerine sınıf seçmek hem hata payını azaltır hem de araç eşleştirmesini
/// standartlaştırır. Gerekirse yük üzerinde aralık elle daraltılabilir.</para>
/// </summary>
public enum TemperatureRegime
{
    /// <summary>Sıcaklık kontrolü gerekmez.</summary>
    Ambient = 0,

    /// <summary>Serin (+15 / +25 °C) — ilaç ve kozmetik.</summary>
    Cool = 1,

    /// <summary>Soğuk (+2 / +8 °C) — süt, et, taze ürün.</summary>
    Chilled = 2,

    /// <summary>Dondurulmuş (−18 °C ve altı).</summary>
    Frozen = 3,

    /// <summary>Derin dondurulmuş (−25 °C ve altı) — dondurma, bazı biyolojik ürünler.</summary>
    DeepFrozen = 4,
}

/// <summary>
/// Araç ekipmanı ile yük gereksiniminin uyumluluğu. Saf ve yan etkisiz — servis katmanı
/// bunu çağırıp karar verir.
/// </summary>
public static class EquipmentCompatibility
{
    /// <summary>Sıcaklık rejiminin varsayılan aralığı (°C).</summary>
    public static (decimal Min, decimal Max) RangeFor(TemperatureRegime regime) => regime switch
    {
        TemperatureRegime.Cool => (15m, 25m),
        TemperatureRegime.Chilled => (2m, 8m),
        TemperatureRegime.Frozen => (-25m, -18m),
        TemperatureRegime.DeepFrozen => (-30m, -25m),
        _ => (decimal.MinValue, decimal.MaxValue),
    };

    public static string LabelFor(TemperatureRegime regime) => regime switch
    {
        TemperatureRegime.Cool => "Serin (+15 / +25 °C)",
        TemperatureRegime.Chilled => "Soğuk (+2 / +8 °C)",
        TemperatureRegime.Frozen => "Dondurulmuş (−18 °C)",
        TemperatureRegime.DeepFrozen => "Derin dondurulmuş (−25 °C)",
        _ => "Sıcaklık kontrolü yok",
    };

    public static string LabelFor(EquipmentType equipment) => equipment switch
    {
        EquipmentType.Curtainsider => "Tenteli",
        EquipmentType.DryBox => "Kapalı kasa",
        EquipmentType.Reefer => "Frigorifik",
        EquipmentType.Flatbed => "Açık platform",
        EquipmentType.Lowbed => "Lowbed / havuzlu",
        EquipmentType.Tipper => "Damperli",
        EquipmentType.Silo => "Silobas",
        EquipmentType.Tanker => "Tanker",
        EquipmentType.ContainerChassis => "Konteyner şasi",
        EquipmentType.PowerOnly => "Yalnızca çekici",
        _ => equipment.ToString(),
    };

    /// <summary>
    /// Araçtaki ekipman, yükün istediği ekipmanın yerine geçebilir mi?
    ///
    /// <para>Yalnızca <b>tek bir ikame</b> kabul edilir: frigorifik araç kuru yük de taşır
    /// (soğutma kapatılır, kasa zaten kapalıdır). Tersi geçerli değildir. Tenteli ile kapalı
    /// kasa arasında ikame yapılmaz — biri yandan, diğeri arkadan yüklenir; yanlış araç
    /// gönderirsek rampada yükleme yapılamaz.</para>
    /// </summary>
    public static bool CanSubstitute(EquipmentType required, EquipmentType available)
    {
        if (required == available) return true;

        return required is EquipmentType.DryBox && available is EquipmentType.Reefer;
    }

    /// <summary>
    /// Aracın soğutma aralığı yükün istediği aralığı kapsıyor mu?
    ///
    /// <para>Araç −25/+25 arası çalışabiliyorsa −18 isteyen yükü taşır; −18'e inemeyen araç
    /// taşıyamaz. Aracın aralığı tanımlı değilse (frigo olmasına rağmen ölçü girilmemişse)
    /// <b>uyumlu sayılır</b> — eksik veriyle operasyonu durdurmak yanlış olur, uyarı yeterlidir.
    /// </para>
    /// </summary>
    public static bool CoversTemperature(
        decimal? vehicleMin, decimal? vehicleMax, decimal requiredMin, decimal requiredMax)
    {
        if (vehicleMin is null && vehicleMax is null) return true;

        var minOk = vehicleMin is not { } min || min <= requiredMin;
        var maxOk = vehicleMax is not { } max || max >= requiredMax;

        return minOk && maxOk;
    }
}
