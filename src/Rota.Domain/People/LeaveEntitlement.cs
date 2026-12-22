namespace Rota.Domain.People;

/// <summary>
/// Yıllık ücretli izin hakkı — saf, yan-etkisiz.
///
/// <para><b>Kural (İş Kanunu 53):</b> hak, işe girişten <b>bir yıl</b> sonra doğar. Süre
/// kıdeme göre değişir: 1–5 yıl arası 14 gün, 5–15 yıl arası 20 gün, 15 yıl ve üzeri 26
/// gün. Beş ve on beş yıl <b>dahil</b> hangi dilime girdiği sık karıştırılır: kanun
/// "beş yıldan fazla on beş yıldan az" der, yani tam beş yıl hâlâ 14 gündür.</para>
///
/// <para>Yaş istisnası: on sekiz yaşından küçük ve elli yaşından büyük çalışanın izni
/// yirmi günden az olamaz — kıdemi bir yıl bile olsa.</para>
///
/// <para>Hak <b>hizmet yılı</b> boyunca birikir, takvim yılı boyunca değil: 15 Mart'ta
/// işe giren biri her 15 Mart'ta yeni hak kazanır.</para>
/// </summary>
public static class LeaveEntitlement
{
    /// <summary>Hak bir yıllık kıdemden önce doğmaz.</summary>
    public const int MinimumServiceYears = 1;

    public const int BaseDays = 14;
    public const int MidTermDays = 20;
    public const int SeniorDays = 26;

    /// <summary>Genç ve ileri yaştaki çalışanın izni bu günden az olamaz.</summary>
    public const int ProtectedMinimumDays = 20;

    public const int YoungAgeLimit = 18;
    public const int SeniorAgeLimit = 50;

    /// <summary>
    /// Verilen tarihteki tam hizmet yılı. Kısmi yıl sayılmaz — hak yıl dolduğunda doğar.
    /// </summary>
    public static int ServiceYears(DateOnly hiredOn, DateOnly asOf)
    {
        if (asOf < hiredOn) return 0;

        var years = asOf.Year - hiredOn.Year;

        // Yıl dönümü henüz gelmediyse bir eksik: 14 Mart'ta hâlâ önceki yıldayız.
        if (asOf < hiredOn.AddYears(years)) years--;

        return Math.Max(0, years);
    }

    /// <summary>
    /// Bir hizmet yılı için kazanılan izin günü.
    /// </summary>
    /// <param name="hiredOn">İşe giriş tarihi.</param>
    /// <param name="asOf">Değerlendirme tarihi.</param>
    /// <param name="birthDate">Doğum tarihi — yaş istisnası için; bilinmiyorsa null.</param>
    public static int AnnualDays(DateOnly hiredOn, DateOnly asOf, DateOnly? birthDate = null)
    {
        var service = ServiceYears(hiredOn, asOf);
        if (service < MinimumServiceYears) return 0;

        // "Beş yıldan fazla" — tam beş yıl hâlâ ilk dilimdedir.
        var days = service switch
        {
            >= 15 => SeniorDays,
            > 5 => MidTermDays,
            _ => BaseDays,
        };

        if (birthDate is { } birth && IsProtectedAge(birth, asOf))
            days = Math.Max(days, ProtectedMinimumDays);

        return days;
    }

    /// <summary>On sekiz yaşından küçük ya da elli yaşından büyük mü.</summary>
    public static bool IsProtectedAge(DateOnly birthDate, DateOnly asOf)
    {
        var age = ServiceYears(birthDate, asOf);
        return age < YoungAgeLimit || age > SeniorAgeLimit;
    }

    /// <summary>
    /// İşe girişten bugüne kadar toplam kazanılan izin. Her hizmet yılı kendi diliminden
    /// hesaplanır: on altıncı yılında olan biri geçmiş yıllarını 26 günden almaz.
    /// </summary>
    public static int AccruedDays(DateOnly hiredOn, DateOnly asOf, DateOnly? birthDate = null)
    {
        var total = 0;

        for (var year = MinimumServiceYears; year <= ServiceYears(hiredOn, asOf); year++)
        {
            // O hakkın doğduğu andaki kıdem ve yaş esas alınır.
            var anniversary = hiredOn.AddYears(year);
            total += AnnualDays(hiredOn, anniversary, birthDate);
        }

        return total;
    }

    /// <summary>
    /// Bir sonraki hakkın doğacağı tarih; henüz hiç hak doğmadıysa ilk yıl dönümü.
    /// </summary>
    public static DateOnly NextAccrualOn(DateOnly hiredOn, DateOnly asOf) =>
        hiredOn.AddYears(Math.Max(ServiceYears(hiredOn, asOf) + 1, MinimumServiceYears));
}
