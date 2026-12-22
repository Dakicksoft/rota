namespace Rota.Domain.Ledger;

/// <summary>
/// Tevkifatlı faturanın KDV dağılımı.
/// </summary>
/// <param name="CalculatedVat">Hesaplanan KDV — matrahın tamamı üzerinden.</param>
/// <param name="WithheldVat">Alıcının tevkif edip kendi beyanıyla ödeyeceği kısım.</param>
/// <param name="CollectedVat">Satıcının tahsil edeceği ve 391'e yazacağı kısım.</param>
public readonly record struct VatWithholdingBreakdown(
    long CalculatedVat, long WithheldVat, long CollectedVat)
{
    public bool HasWithholding => WithheldVat > 0;

    public static VatWithholdingBreakdown None(long calculatedVat) =>
        new(calculatedVat, 0, calculatedVat);
}

/// <summary>Hazır tevkifat oranı — hızlı seçim için; fatura kendi oranını taşır.</summary>
public sealed record VatWithholdingPreset(string Code, string Name, int Numerator, int Denominator);

/// <summary>
/// KDV tevkifatı.
///
/// <para><b>Ne yapar:</b> belirlenmiş alıcılara kesilen faturada hesaplanan KDV'nin bir
/// kısmını satıcı tahsil etmez; alıcı o kısmı kendi beyanıyla doğrudan idareye öder.
/// Karayolu yük taşımacılığı tevkifat kapsamındadır ve nakliyecinin en sık kestiği
/// fatura tiplerinden biridir.</para>
///
/// <para><b>Neden fatura toplamını değiştirir:</b> tevkif edilen KDV faturada gösterilir
/// ama tahsil edilmez. Fatura toplamı matrah + <i>tahsil edilecek</i> KDV'dir; tevkifatı
/// toplamdan düşmeyen bir sistem müşteriden fazla para ister ve alacak bakiyesi hiç
/// kapanmaz.</para>
///
/// <para><b>Oran neden kesir:</b> tebliğ oranları 2/10, 5/10, 7/10, 9/10 gibi kesirlerle
/// tanımlı. Ondalığa çevirmek (0,2) yuvarlama farkı doğurur ve bu fark KDV beyannamesinde
/// kuruş uyuşmazlığı olarak geri gelir; kesir olduğu gibi saklanıyor.</para>
/// </summary>
public static class VatWithholding
{
    /// <summary>
    /// Sık kullanılan tevkifat oranları. <b>Bunlar yalnızca hızlı seçimdir:</b> oranlar KDV
    /// Genel Uygulama Tebliği'yle belirlenir ve değişir. Hesaplama motoru bu listeyi hiç
    /// okumaz — fatura kendi oranını taşır, böylece tebliğ değiştiğinde geçmiş faturalar
    /// kesildikleri günün oranıyla kalır.
    /// </summary>
    public static IReadOnlyList<VatWithholdingPreset> Presets { get; } =
    [
        new("617", "Yük taşımacılığı hizmeti", 2, 10),
        new("613", "Servis taşımacılığı hizmeti", 5, 10),
        new("603", "Taşıt ve makine bakım-onarım hizmeti", 7, 10),
        new("606", "İşgücü temin hizmeti", 9, 10),
        new("611", "Temizlik hizmeti", 9, 10),
        new("615", "Diğer hizmetler", 5, 10),
    ];

    /// <summary>
    /// Tevkifat dağılımını hesaplar. Pay 0 ya da payda 0 ise tevkifat yok sayılır —
    /// tevkifatsız fatura da bu yoldan geçsin ki çağıranlar iki ayrı dal yazmasın.
    /// </summary>
    public static VatWithholdingBreakdown Calculate(long calculatedVat, int numerator, int denominator)
    {
        if (calculatedVat <= 0 || numerator <= 0 || denominator <= 0)
            return VatWithholdingBreakdown.None(Math.Max(calculatedVat, 0));

        if (numerator >= denominator)
            throw new ArgumentException(
                "Tevkifat oranı 1'den küçük olmalı; tamamı tevkif edilen bir KDV yoktur.",
                nameof(numerator));

        // Kuruşa yuvarlama: tebliğ tevkif edilen tutarın yuvarlanmasını öngörür, tahsil
        // edilecek kısım kalandan bulunur. Ters sırada hesaplarsak iki tarafın toplamı
        // hesaplanan KDV'yi bir kuruş aşabilir.
        var withheld = (long)Math.Round(
            calculatedVat * (decimal)numerator / denominator, MidpointRounding.AwayFromZero);

        withheld = Math.Clamp(withheld, 0, calculatedVat);

        return new VatWithholdingBreakdown(calculatedVat, withheld, calculatedVat - withheld);
    }

    /// <summary>Oranın insan okunur hâli (<c>2/10</c>); tevkifat yoksa boş.</summary>
    public static string RateLabel(int numerator, int denominator) =>
        numerator > 0 && denominator > 0 ? $"{numerator}/{denominator}" : "";

    /// <summary>Oranın geçerliliği — fatura kaydedilmeden önce kontrol edilir.</summary>
    public static bool IsValidRate(int numerator, int denominator) =>
        (numerator == 0 && denominator == 0)
        || (numerator > 0 && denominator > 0 && numerator < denominator);
}
