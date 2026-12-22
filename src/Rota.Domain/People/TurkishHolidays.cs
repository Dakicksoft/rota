namespace Rota.Domain.People;

/// <summary>Tarihi sabit ulusal bayram tanımı.</summary>
/// <param name="Month">Ay.</param>
/// <param name="Day">Gün.</param>
/// <param name="Name">Bayramın adı.</param>
/// <param name="IsHalfDay">Arife günü (yarım gün) mü.</param>
public readonly record struct FixedHoliday(int Month, int Day, string Name, bool IsHalfDay = false);

/// <summary>
/// Türkiye'nin tarihi sabit ulusal bayramları.
///
/// <para><b>Neden yalnızca sabit olanlar:</b> Ramazan ve Kurban bayramları hicrî takvime
/// bağlı olduğu için tarihleri her yıl kayar. Bunları koda gömmek ya da hesaplamaya
/// çalışmak, yanlış izin hesabı ve yanlış fazla mesai üretir — dinî bayramlar her yıl
/// <b>elle girilir</b>.</para>
///
/// <para>Sabit bayramlar 2429 ve 2739 sayılı kanunlarla belirlidir; değişmeleri kanun
/// değişikliği gerektirir.</para>
/// </summary>
public static class TurkishHolidays
{
    /// <summary>
    /// Tarihi sabit ulusal bayram ve genel tatil günleri.
    ///
    /// <para>29 Ekim arifesi (28 Ekim öğleden sonra) yarım gündür; diğer arifeler dinî
    /// bayramlara bağlı olduğu için burada yer almaz.</para>
    /// </summary>
    public static IReadOnlyList<FixedHoliday> Fixed { get; } =
    [
        new(1, 1, "Yılbaşı"),
        new(4, 23, "Ulusal Egemenlik ve Çocuk Bayramı"),
        new(5, 1, "Emek ve Dayanışma Günü"),
        new(5, 19, "Atatürk'ü Anma, Gençlik ve Spor Bayramı"),
        new(7, 15, "Demokrasi ve Millî Birlik Günü"),
        new(8, 30, "Zafer Bayramı"),
        new(10, 28, "Cumhuriyet Bayramı Arifesi", IsHalfDay: true),
        new(10, 29, "Cumhuriyet Bayramı"),
    ];

    /// <summary>Bir yılın sabit tatilleri, tarihe çevrilmiş hâlde.</summary>
    public static IEnumerable<(DateOnly Date, string Name, bool IsHalfDay)> ForYear(int year)
    {
        foreach (var holiday in Fixed)
            yield return (new DateOnly(year, holiday.Month, holiday.Day), holiday.Name, holiday.IsHalfDay);
    }
}

/// <summary>
/// İş günü hesabı.
///
/// <para><b>Neden ayrı:</b> izin gün sayısı yalnızca hafta sonlarını atlıyordu. İş Kanunu
/// 56'ya göre ulusal bayram ve genel tatil günleri yıllık izin süresinden sayılmaz;
/// sayılırsa çalışan her bayramda birkaç gün izin hakkı kaybeder ve fark yıllar içinde
/// birikir.</para>
/// </summary>
public static class WorkingDays
{
    /// <summary>
    /// İki tarih arasındaki iş günü sayısı (iki uç dahil). Hafta sonları ve verilen
    /// tatiller düşülür; arife günleri yarım sayılır.
    /// </summary>
    /// <param name="holidays">Tarih → yarım gün mü. Boş geçilirse yalnızca hafta sonu düşülür.</param>
    public static decimal Between(
        DateOnly startsOn, DateOnly endsOn, IReadOnlyDictionary<DateOnly, bool>? holidays = null)
    {
        if (endsOn < startsOn) return 0;

        var total = 0m;

        for (var day = startsOn; day <= endsOn; day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;

            if (holidays is not null && holidays.TryGetValue(day, out var isHalfDay))
            {
                // Arife yarım gün çalışılır, dolayısıyla yarım gün izinden düşer.
                total += isHalfDay ? 0.5m : 0m;
                continue;
            }

            total += 1m;
        }

        return total;
    }

    /// <summary>Tam güne yuvarlanmış iş günü — izin bakiyesi tam gün üzerinden tutulur.</summary>
    public static int BetweenRounded(
        DateOnly startsOn, DateOnly endsOn, IReadOnlyDictionary<DateOnly, bool>? holidays = null) =>
        (int)Math.Ceiling(Between(startsOn, endsOn, holidays));
}
