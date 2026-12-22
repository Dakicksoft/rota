namespace Rota.Domain.People;

/// <summary>
/// Kıdem tazminatı hesabının sonucu.
/// </summary>
/// <param name="ServiceDays">Toplam hizmet süresi (gün).</param>
/// <param name="DailyWage">Giydirilmiş günlük ücret (kuruş).</param>
/// <param name="CappedDailyWage">Kıdem tavanı uygulanmış günlük ücret.</param>
/// <param name="Gross">Brüt kıdem tazminatı.</param>
/// <param name="StampDuty">Damga vergisi — kıdem tazminatının tek kesintisi.</param>
/// <param name="Net">Çalışana ödenecek tutar.</param>
public readonly record struct SeveranceResult(
    int ServiceDays, long DailyWage, long CappedDailyWage,
    long Gross, long StampDuty, long Net)
{
    public static SeveranceResult None { get; } = new(0, 0, 0, 0, 0, 0);
}

/// <summary>İhbar tazminatı hesabının sonucu.</summary>
/// <param name="Weeks">Kıdeme göre ihbar süresi (hafta).</param>
public readonly record struct NoticePayResult(
    int Weeks, int Days, long DailyWage, long Gross)
{
    public static NoticePayResult None { get; } = new(0, 0, 0, 0);
}

/// <summary>
/// Kıdem ve ihbar tazminatı — saf, yan etkisiz.
///
/// <para><b>Kıdem (İş Kanunu 14 / 1475 sayılı Kanun):</b> her tam hizmet yılı için 30
/// günlük <b>giydirilmiş</b> brüt ücret. Giydirilmiş ücret çıplak ücretten fazladır: yol,
/// yemek, ikramiye gibi süreklilik arz eden ödemeler eklenir. Bir yılı aşan süreler
/// orantılı hesaplanır — küsurat atılmaz.</para>
///
/// <para><b>Kıdem tavanı</b> her yıl değişir ve <b>parametre olarak verilir</b>. Tavanı
/// koda gömmek, tavan değiştiği anda tüm hesapların sessizce yanlışa dönmesi demektir.</para>
///
/// <para><b>Kıdemde tek kesinti damga vergisidir:</b> gelir vergisi ve SGK primi kesilmez.
/// İhbar tazminatı ise ücret sayılır; gelir vergisi ve damga vergisi kesilir.</para>
/// </summary>
public static class SeveranceCalculator
{
    /// <summary>Bir tam hizmet yılına karşılık gelen tazminat günü.</summary>
    public const int DaysPerServiceYear = 30;

    /// <summary>Bir yılın gün karşılığı; orantılı hesapta payda.</summary>
    public const int DaysInYear = 365;

    /// <summary>
    /// Kıdem tazminatı.
    /// </summary>
    /// <param name="hiredOn">İşe giriş.</param>
    /// <param name="terminatedOn">Çıkış tarihi (dahil).</param>
    /// <param name="dailyWage">Giydirilmiş günlük brüt ücret (kuruş).</param>
    /// <param name="ceilingPerYear">
    /// Yıllık kıdem tavanı (kuruş) — 30 günlük tutarın üst sınırı. Sıfır geçilirse tavan
    /// uygulanmaz; tavanın <b>sıfır sanılması</b> tazminatı sıfırlar, o yüzden sıfır
    /// "tavan yok" anlamına gelir.
    /// </param>
    /// <param name="stampDutyRate">Damga vergisi oranı.</param>
    /// <param name="minimumServiceDays">
    /// Tazminata hak kazanmak için gereken en az hizmet süresi. Kanun bir yıl der;
    /// parametre bırakıldı çünkü sözleşme daha lehte olabilir.
    /// </param>
    public static SeveranceResult Severance(
        DateOnly hiredOn, DateOnly terminatedOn, long dailyWage,
        long ceilingPerYear, decimal stampDutyRate, int minimumServiceDays = DaysInYear)
    {
        if (terminatedOn < hiredOn || dailyWage <= 0) return SeveranceResult.None;

        // Çıkış günü hizmete dahildir.
        var serviceDays = terminatedOn.DayNumber - hiredOn.DayNumber + 1;
        if (serviceDays < minimumServiceDays) return SeveranceResult.None;

        // Tavan 30 günlük tutara uygulanır; günlük ücrete indirgeyip karşılaştırıyoruz.
        var cappedDaily = ceilingPerYear > 0
            ? Math.Min(dailyWage, ceilingPerYear / DaysPerServiceYear)
            : dailyWage;

        // Orantılı: tam yıllar + artan günler. Küsuratı atmak çalışan aleyhine olurdu.
        var gross = (long)Math.Round(
            (decimal)cappedDaily * DaysPerServiceYear * serviceDays / DaysInYear,
            MidpointRounding.AwayFromZero);

        var stampDuty = (long)Math.Round(gross * stampDutyRate, MidpointRounding.AwayFromZero);

        return new SeveranceResult(serviceDays, dailyWage, cappedDaily, gross, stampDuty, gross - stampDuty);
    }

    /// <summary>
    /// İhbar süresi (hafta). İş Kanunu 17: 6 aya kadar 2, 6–18 ay 4, 18–36 ay 6,
    /// 36 aydan fazla 8 hafta. Sınırlar kanunla sabit, parametre değil.
    /// </summary>
    public static int NoticeWeeks(DateOnly hiredOn, DateOnly terminatedOn)
    {
        if (terminatedOn < hiredOn) return 0;

        var months = (terminatedOn.Year - hiredOn.Year) * 12 + terminatedOn.Month - hiredOn.Month;
        if (terminatedOn.Day < hiredOn.Day) months--;

        return months switch
        {
            < 6 => 2,
            < 18 => 4,
            < 36 => 6,
            _ => 8,
        };
    }

    /// <summary>
    /// İhbar tazminatı: ihbar süresi kadar ücret. Kıdem tavanı uygulanmaz — ihbar
    /// tazminatı ücret niteliğindedir, kıdem gibi tavanlı bir sosyal hak değildir.
    /// </summary>
    public static NoticePayResult NoticePay(
        DateOnly hiredOn, DateOnly terminatedOn, long dailyWage)
    {
        if (terminatedOn < hiredOn || dailyWage <= 0) return NoticePayResult.None;

        var weeks = NoticeWeeks(hiredOn, terminatedOn);
        var days = weeks * 7;

        return new NoticePayResult(weeks, days, dailyWage, dailyWage * days);
    }

    /// <summary>
    /// Giydirilmiş günlük ücret: aylık brüt + süreklilik arz eden yan ödemeler, 30'a
    /// bölünür. Yalnızca çıplak ücretten hesaplamak tazminatı olduğundan düşük çıkarır.
    /// </summary>
    /// <param name="monthlyGross">Aylık çıplak brüt ücret (kuruş).</param>
    /// <param name="monthlyBenefits">Aylık yan ödemeler toplamı (yol, yemek, ikramiye payı).</param>
    public static long DailyWage(long monthlyGross, long monthlyBenefits = 0) =>
        (long)Math.Round((monthlyGross + monthlyBenefits) / 30m, MidpointRounding.AwayFromZero);
}
