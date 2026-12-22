namespace Rota.Domain.Ledger;

/// <summary>Amortisman yöntemi.</summary>
public enum DepreciationMethod
{
    /// <summary>Normal (doğrusal) — her yıl eşit tutar.</summary>
    StraightLine = 0,

    /// <summary>
    /// Azalan bakiyeler — oran normal oranın iki katıdır ve %50'yi geçemez (VUK 315).
    /// Son yılda kalan değerin tamamı gider yazılır.
    /// </summary>
    DecliningBalance = 1,
}

/// <summary>Bir yılın amortismanı.</summary>
/// <param name="Year">Takvim yılı.</param>
/// <param name="Amount">O yıl ayrılacak amortisman (kuruş).</param>
/// <param name="Accumulated">Yıl sonu birikmiş amortisman (kuruş).</param>
/// <param name="BookValue">Yıl sonu net defter değeri (kuruş).</param>
/// <param name="Months">O yıl amortismana tabi ay sayısı — kıst uygulanan yılda 12'den azdır.</param>
public sealed record DepreciationYear(int Year, long Amount, long Accumulated, long BookValue, int Months);

/// <summary>
/// Amortisman planı — saf, yan-etkisiz.
///
/// <para><b>Neden ayrı hesap:</b> amortisman "maliyet bölü ömür" değildir. Azalan
/// bakiyelerde oran iki katına çıkar ama %50'yi aşamaz, son yılda kalan tamamı yazılır.
/// Binek otomobilde ilk yıl <b>kıst</b> uygulanır: iktisap ayından yıl sonuna kadar olan
/// aylar kadar ayrılır, ayrılamayan kısım son yıla eklenir (VUK 320). Bu kuralları ekranda
/// tekrarlamak iki farklı amortisman tablosu üretirdi.</para>
/// </summary>
public static class DepreciationSchedule
{
    /// <summary>Azalan bakiyeler yönteminde oran tavanı.</summary>
    public const decimal MaxDecliningRate = 0.50m;

    /// <summary>
    /// Kıymetin ömrü boyunca yıl yıl amortisman tablosunu üretir.
    /// </summary>
    /// <param name="cost">İktisap bedeli (kuruş).</param>
    /// <param name="salvageValue">Kalıntı (hurda) değer (kuruş).</param>
    /// <param name="usefulLifeYears">Faydalı ömür (yıl).</param>
    /// <param name="method">Amortisman yöntemi.</param>
    /// <param name="acquiredOn">İktisap tarihi.</param>
    /// <param name="proRataFirstYear">
    /// İlk yıl kıst uygulanacak mı — binek otomobilde zorunludur, diğer kıymetlerde
    /// iktisap ayı ne olursa olsun tam yıl ayrılır.
    /// </param>
    public static IReadOnlyList<DepreciationYear> Build(
        long cost, long salvageValue, int usefulLifeYears, DepreciationMethod method,
        DateOnly acquiredOn, bool proRataFirstYear = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cost);
        ArgumentOutOfRangeException.ThrowIfNegative(salvageValue);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(usefulLifeYears);

        if (salvageValue >= cost) return [];

        var depreciable = cost - salvageValue;
        var rows = new List<DepreciationYear>();

        var accumulated = 0L;
        var firstYearMonths = proRataFirstYear ? 13 - acquiredOn.Month : 12;

        // Kıst nedeniyle ilk yıl eksik kalan kısım son yıla eklenir; toplam yine
        // amortismana tabi tutara eşit olmalı.
        var yearCount = usefulLifeYears + (firstYearMonths < 12 ? 1 : 0);

        for (var index = 0; index < yearCount; index++)
        {
            var months = index == 0 ? firstYearMonths : 12;
            var remaining = depreciable - accumulated;
            if (remaining <= 0) break;

            var amount = method == DepreciationMethod.StraightLine
                ? StraightLineAmount(depreciable, usefulLifeYears, months)
                : DecliningAmount(cost, accumulated, salvageValue, usefulLifeYears, months);

            // Son yıl: kalan ne ise tamamı yazılır — küsurat ve kıst artığı burada kapanır.
            if (index == yearCount - 1 || amount >= remaining) amount = remaining;

            accumulated += amount;

            rows.Add(new DepreciationYear(
                acquiredOn.Year + index, amount, accumulated, cost - accumulated, months));
        }

        return rows;
    }

    /// <summary>Bir takvim yılının aylık tutarı — yıllık tutar aya bölünür.</summary>
    /// <remarks>
    /// Son ay kalanı alır: 1/12'nin küsuratı on iki aya dağılınca toplam yıllık tutarı
    /// tutmayabilir, aradaki kuruş son ayda kapanır.
    /// </remarks>
    public static long MonthlyAmount(DepreciationYear year, int month)
    {
        if (year.Months <= 0) return 0;

        // Kıst yılında amortisman iktisap ayında başlar.
        var firstMonth = 13 - year.Months;
        if (month < firstMonth || month > 12) return 0;

        var perMonth = year.Amount / year.Months;
        return month == 12 ? year.Amount - perMonth * (year.Months - 1) : perMonth;
    }

    private static long StraightLineAmount(long depreciable, int lifeYears, int months) =>
        (long)Math.Round(depreciable / (decimal)lifeYears * months / 12m, MidpointRounding.AwayFromZero);

    private static long DecliningAmount(
        long cost, long accumulated, long salvage, int lifeYears, int months)
    {
        var rate = Math.Min(2m / lifeYears, MaxDecliningRate);
        var bookValue = cost - accumulated;

        // Azalan bakiyelerde taban net defter değeridir; kalıntı değerin altına inilmez.
        var amount = (long)Math.Round(bookValue * rate * months / 12m, MidpointRounding.AwayFromZero);
        var floor = bookValue - salvage;

        return Math.Min(amount, Math.Max(0, floor));
    }

    public static string Label(DepreciationMethod method) => method switch
    {
        DepreciationMethod.StraightLine => "Normal (doğrusal)",
        DepreciationMethod.DecliningBalance => "Azalan bakiyeler",
        _ => method.ToString(),
    };
}
