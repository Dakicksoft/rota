namespace Rota.Domain.Common;

/// <summary>
/// Yük ölçülerinin birim dönüşümleri ve hacim-ağırlık (desi) hesabı.
///
/// <para>Koli ölçüleri kullanıcıdan serbest birimle geliyor (cm/m/inch, kg/g/ton/lb); hesaplama
/// yapan her yer aynı dönüşümü kullanmalı, yoksa yük planlayıcı ile faturalama farklı sonuç
/// üretir. Bu yüzden dönüşüm tek yerde toplandı.</para>
/// </summary>
public static class CargoUnits
{
    /// <summary>
    /// Karayolu kargo taşımacılığında desi böleni. Türkiye'de yerleşik değer 3000'dir:
    /// 1 desi = 3000 cm³ ve 1 kg'a denk sayılır.
    /// </summary>
    public const double DesiDivisor = 3000;

    /// <summary>Uzunluğu milimetreye çevirir; bilinmeyen birim santimetre sayılır.</summary>
    public static double ToMillimetres(double value, string? unit) =>
        value * DimensionFactorToMm(unit);

    /// <summary>Uzunluk biriminin milimetre katsayısı.</summary>
    public static double DimensionFactorToMm(string? unit) => unit?.Trim().ToLowerInvariant() switch
    {
        "mm" => 1,
        "cm" or null or "" => 10,
        "dm" => 100,
        "m" => 1_000,
        "in" or "inch" => 25.4,
        "ft" => 304.8,
        _ => 10,
    };

    /// <summary>Ağırlığı kilograma çevirir; bilinmeyen birim kilogram sayılır.</summary>
    public static double ToKilograms(double weight, string? unit) => unit?.Trim().ToLowerInvariant() switch
    {
        "g" or "gr" => weight / 1_000,
        "kg" or null or "" => weight,
        "t" or "ton" => weight * 1_000,
        "lb" => weight * 0.453_592_37,
        _ => weight,
    };

    /// <summary>Hacmi metreküpe çevirir. Ölçüler <paramref name="unit"/> biriminde verilir.</summary>
    public static double ToCubicMetres(double length, double width, double height, string? unit)
    {
        var factor = DimensionFactorToMm(unit) / 1_000;   // birim → metre
        return length * factor * width * factor * height * factor;
    }

    /// <summary>
    /// Desi (hacim-ağırlık): hacmin kilogram karşılığı. Hafif ama hacimli yükün araçta
    /// kapladığı yeri ücretlendirmek için kullanılır.
    /// </summary>
    public static double Desi(double length, double width, double height, string? unit)
    {
        var toCm = DimensionFactorToMm(unit) / 10;   // birim → santimetre
        var cubicCentimetres = length * toCm * width * toCm * height * toCm;
        return cubicCentimetres / DesiDivisor;
    }

    /// <summary>
    /// Ücretlendirilebilir ağırlık: gerçek ağırlık ile desiden <b>büyük olanı</b>. Sektör kuralı —
    /// bir koli yastık hafiftir ama tırın yarısını kaplar; ücret hacimden doğar.
    /// </summary>
    public static double ChargeableWeight(double actualWeightKg, double desi) =>
        Math.Max(actualWeightKg, desi);
}
