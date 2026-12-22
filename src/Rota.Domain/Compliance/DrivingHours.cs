namespace Rota.Domain.Compliance;

/// <summary>
/// Takograf faaliyet türü. AETR ve 561/2006 aynı dört faaliyeti tanır.
/// </summary>
public enum DutyActivity
{
    /// <summary>Araç kullanma.</summary>
    Driving = 0,

    /// <summary>Diğer çalışma — yükleme, boşaltma, evrak, bakım.</summary>
    OtherWork = 1,

    /// <summary>Hazır bulunma (müsaitlik) — beklemede ama göreve hazır.</summary>
    Availability = 2,

    /// <summary>Mola ve dinlenme.</summary>
    Rest = 3,
}

/// <summary>Tek bir faaliyet aralığı.</summary>
public sealed record DutySegment(DutyActivity Activity, DateTime Start, DateTime End)
{
    public int Minutes => Math.Max(0, (int)(End - Start).TotalMinutes);
}

/// <summary>Tespit edilen kural ihlali.</summary>
/// <param name="Code">Makine tarafından ayırt edilebilir kural kodu.</param>
public sealed record HoursViolation(string Code, string Description, DateTime At);

/// <summary>
/// Bir sürücünün belirli bir andaki çalışma-dinlenme durumu.
/// </summary>
/// <param name="ContinuousDrivingMinutes">Son geçerli moladan beri kesintisiz sürüş.</param>
/// <param name="ShiftDrivingMinutes">Günlük dinlenmeden beri toplam sürüş.</param>
/// <param name="DailyLimitMinutes">Bugün için geçerli günlük sınır (9 ya da 10 saat).</param>
/// <param name="DutyWindowMinutes">
/// Son günlük dinlenmenin bitiminden beri geçen süre. Sürüş değil, <b>takvim</b> süresi:
/// 24 saatlik dönem sürücü direksiyonda olmasa da işler.
/// </param>
/// <param name="MinutesSinceWeeklyRest">Son haftalık dinlenmenin bitiminden beri geçen süre.</param>
/// <param name="DailyRestDue">24 saatlik dönem günlük dinlenme alınmadan doldu.</param>
/// <param name="AvailableUntil">Kural gereği en geç ne zamana kadar sürebilir.</param>
public sealed record DrivingHoursStatus(
    Guid DriverId,
    int ContinuousDrivingMinutes,
    int ShiftDrivingMinutes,
    int DailyLimitMinutes,
    int WeeklyDrivingMinutes,
    int FortnightDrivingMinutes,
    int ExtendedDaysThisWeek,
    int DutyWindowMinutes,
    int MinutesSinceWeeklyRest,
    bool BreakDue,
    bool DailyRestDue,
    bool CanDrive,
    DateTime? AvailableUntil,
    IReadOnlyList<HoursViolation> Violations)
{
    /// <summary>
    /// Süren molanın şu ana kadarki uzunluğu; sürücü dinlenmiyorsa sıfır.
    ///
    /// <para>Kural hesabına girmiyor — <see cref="ContinuousDrivingMinutes"/> zaten
    /// süren molayı da sayıyor. Bu alan ekran için: molaya geçen sürücü, molası
    /// işlerken de "sürüşe devam edilemez" yazısını görüyor ve sayaç olmadan molanın
    /// başlayıp başlamadığını anlayamıyor.</para>
    /// </summary>
    public int RestingMinutes { get; init; }

    /// <summary>Sürücünün açık bir dinlenme kaydı var mı.</summary>
    public bool IsResting => RestingMinutes > 0;

    /// <summary>
    /// Süren molanın 45 dakikayı doldurmasına kalan dakika; engel mola değilse sıfır.
    ///
    /// <para>Bölünmüş molada (15 + 30) fazla gösterebilir: ikinci parça otuz dakikada
    /// yeterli oluyor ve sayaç orada bitmeden <see cref="BreakDue"/> düşüyor. Fazla
    /// göstermek doğru yön — eksik gösterse sürücü molasını erken keserdi.</para>
    /// </summary>
    public int MinutesUntilBreakEnds => BreakDue
        ? Math.Max(0, DrivingHours.RequiredBreakMinutes - RestingMinutes)
        : 0;

    /// <summary>Mola zorunlu olana kadar kalan dakika; mola gerekiyorsa sıfır.</summary>
    public int MinutesUntilBreak =>
        Math.Max(0, DrivingHours.MaxContinuousDrivingMinutes - ContinuousDrivingMinutes);

    /// <summary>Günlük sınıra kalan dakika.</summary>
    public int MinutesUntilDailyLimit => Math.Max(0, DailyLimitMinutes - ShiftDrivingMinutes);

    /// <summary>Haftalık sınıra kalan dakika.</summary>
    public int MinutesUntilWeeklyLimit =>
        Math.Max(0, DrivingHours.MaxWeeklyDrivingMinutes - WeeklyDrivingMinutes);

    /// <summary>Haftalık dinlenmeye kalan dakika; süre dolduysa sıfır.</summary>
    public int MinutesUntilWeeklyRest =>
        Math.Max(0, DrivingHours.WeeklyRestIntervalMinutes - MinutesSinceWeeklyRest);

    /// <summary>İki haftalık sınıra kalan dakika.</summary>
    public int MinutesUntilFortnightLimit =>
        Math.Max(0, DrivingHours.MaxFortnightDrivingMinutes - FortnightDrivingMinutes);

    /// <summary>Günlük dinlenme zorunlu olana kadar kalan dakika.</summary>
    public int MinutesUntilDailyRest =>
        Math.Max(0, DrivingHours.DailyRestWindowMinutes - DutyWindowMinutes);

    /// <summary>
    /// Sürüşe devam edilebilecek süre — en dar sınır hangisiyse o.
    ///
    /// <para>Ekranda tek bir sayı gösterilecekse bu gösterilmeli. Yalnızca mola ve günlük
    /// sınıra bakmak, haftalık kotası dolmak üzere olan sürücüye saatlerce süre kaldığını
    /// söylerdi; sürücü o süreye güvenip yola çıkar ve sınırı yolda aşardı.</para>
    /// </summary>
    public int MinutesRemaining => CanDrive
        ? new[]
        {
            MinutesUntilBreak, MinutesUntilDailyLimit, MinutesUntilWeeklyLimit,
            MinutesUntilFortnightLimit, MinutesUntilDailyRest,
        }.Min()
        : 0;

    /// <summary>Sürüşü engelleyen ilk gerekçe; engel yoksa null.</summary>
    public string? BlockReason
    {
        get
        {
            if (BreakDue) return "45 dakikalık mola verilmeden sürüşe devam edilemez.";

            if (DailyRestDue)
                return "24 saatlik dönem günlük dinlenme alınmadan doldu; dinlenmeden sürülemez.";

            if (MinutesUntilDailyLimit == 0) return "Günlük araç kullanma süresi doldu.";
            if (MinutesUntilWeeklyLimit == 0) return "Haftalık araç kullanma süresi doldu.";

            return FortnightDrivingMinutes >= DrivingHours.MaxFortnightDrivingMinutes
                ? "İki haftalık araç kullanma süresi doldu."
                : null;
        }
    }
}

/// <summary>
/// AETR / 561-2006 çalışma-dinlenme kuralları — saf, yan-etkisiz.
///
/// <para><b>Neden motor gerekiyor:</b> "sürücü kaç saat sürdü" sorusu takvim gününe
/// bakarak cevaplanamaz. Kural, günü <b>günlük dinlenmeden günlük dinlenmeye</b> tanımlar:
/// gece 23:00'te başlayan sefer ertesi güne sarkar ama tek bir gündür. Takvim gününe
/// bölmek sınırı olduğundan geniş gösterir ve ihlali gizler.</para>
///
/// <para>Haftalık sınır ise takvim haftasıdır (pazartesi 00:00 – pazar 24:00); bu ikisi
/// aynı hesapta farklı tanımlar kullandığı için tek yerde toplanması şart.</para>
/// </summary>
public static class DrivingHours
{
    /// <summary>Kesintisiz azami araç kullanma: 4,5 saat.</summary>
    public const int MaxContinuousDrivingMinutes = 270;

    /// <summary>Zorunlu mola: 45 dakika.</summary>
    public const int RequiredBreakMinutes = 45;

    /// <summary>Bölünmüş molanın ilk parçası en az 15 dakika olmalı.</summary>
    public const int SplitBreakFirstMinutes = 15;

    /// <summary>Bölünmüş molanın ikinci parçası en az 30 dakika olmalı.</summary>
    public const int SplitBreakSecondMinutes = 30;

    /// <summary>Günlük araç kullanma: 9 saat.</summary>
    public const int StandardDailyDrivingMinutes = 540;

    /// <summary>Uzatılmış günlük araç kullanma: 10 saat.</summary>
    public const int ExtendedDailyDrivingMinutes = 600;

    /// <summary>Haftada en çok iki kez 10 saate çıkılabilir.</summary>
    public const int MaxExtendedDaysPerWeek = 2;

    /// <summary>Haftalık araç kullanma: 56 saat.</summary>
    public const int MaxWeeklyDrivingMinutes = 3_360;

    /// <summary>İki haftalık araç kullanma: 90 saat.</summary>
    public const int MaxFortnightDrivingMinutes = 5_400;

    /// <summary>Günlük dinlenme: 11 saat.</summary>
    public const int StandardDailyRestMinutes = 660;

    /// <summary>Azaltılmış günlük dinlenme: 9 saat.</summary>
    public const int ReducedDailyRestMinutes = 540;

    /// <summary>Haftada en çok üç kez azaltılmış günlük dinlenme kullanılabilir.</summary>
    public const int MaxReducedRestsPerWeek = 3;

    /// <summary>
    /// Günlük dinlenme, bir önceki dinlenmenin bitiminden itibaren 24 saat içinde
    /// tamamlanmış olmalı.
    /// </summary>
    public const int DailyRestWindowMinutes = 1_440;

    /// <summary>Haftalık dinlenme: 45 saat.</summary>
    public const int StandardWeeklyRestMinutes = 2_700;

    /// <summary>Azaltılmış haftalık dinlenme: 24 saat — telafi edilmek zorunda.</summary>
    public const int ReducedWeeklyRestMinutes = 1_440;

    /// <summary>İki haftalık dinlenme arası en çok altı 24 saatlik dönem.</summary>
    public const int MaxDaysBetweenWeeklyRests = 6;

    /// <summary>
    /// İki haftalık dinlenme arası en çok altı 24 saatlik dönem.
    /// </summary>
    public const int WeeklyRestIntervalMinutes = MaxDaysBetweenWeeklyRests * DailyRestWindowMinutes;

    /// <summary>
    /// Sürücünün verilen andaki durumunu hesaplar.
    /// </summary>
    /// <param name="segments">Faaliyet kayıtları; sıralı olmak zorunda değil.</param>
    /// <param name="asOf">Değerlendirme anı.</param>
    /// <param name="weekOffset">
    /// Haftalık kotanın hangi saat diliminde başladığı. Varsayılan sıfır — yani UTC:
    /// dijital takograflar zamanı UTC yazar ve denetimde de UTC okunur, bu yüzden
    /// takograf kaynaklı veride doğru olan budur. Kayıtları sürücü beyanından üreten
    /// filo, haftayı yerel saatle saymak isterse buradan kaydırabilir.
    /// </param>
    public static DrivingHoursStatus Evaluate(
        Guid driverId, IReadOnlyList<DutySegment> segments, DateTime asOf,
        TimeSpan weekOffset = default)
    {
        var ordered = segments
            .Where(s => s.Start < asOf && s.Minutes > 0)
            .Select(s => s with { End = s.End > asOf ? asOf : s.End })
            .OrderBy(s => s.Start)
            .ToList();

        ordered = WithImplicitRests(ordered, asOf);

        var violations = new List<HoursViolation>();

        // Vardiya: son geçerli günlük dinlenmeden sonraki faaliyetler. Takvim günü değil,
        // dinlenmeden dinlenmeye tanımlanan gün.
        var (shift, lastDailyRestEnd) = CurrentShift(ordered);

        var shiftDriving = shift.Where(s => s.Activity == DutyActivity.Driving).Sum(s => s.Minutes);
        var continuous = ContinuousDriving(shift);

        // 24 saatlik dönem son günlük dinlenmenin bitiminde başlar — sürücünün işe
        // başladığı anda değil. Dinlenme kaydı hiç yoksa eldeki ilk faaliyet başlangıç
        // sayılır; kayıtsız sürücüde pencere sıfırdır ve ihlal üretmez.
        var dutyWindowStart = lastDailyRestEnd ?? shift.FirstOrDefault()?.Start;

        var dutyWindow = dutyWindowStart is { } windowStart
            ? Math.Max(0, (int)(asOf - windowStart).TotalMinutes)
            : 0;

        var dailyRestDue = dutyWindow > DailyRestWindowMinutes;

        var lastWeeklyRestEnd = LastWeeklyRestEnd(ordered);
        var weeklyRestAnchor = lastWeeklyRestEnd ?? ordered.FirstOrDefault()?.Start;

        var sinceWeeklyRest = weeklyRestAnchor is { } weeklyStart
            ? Math.Max(0, (int)(asOf - weeklyStart).TotalMinutes)
            : 0;

        var weekStart = StartOfWeek(asOf, weekOffset);
        var weekly = DrivingBetween(ordered, weekStart, asOf);
        var fortnight = DrivingBetween(ordered, weekStart.AddDays(-7), asOf);

        // Ekranda gösterilen sayı içinde bulunulan takvim haftasına ait.
        var (_, extendedDays) = CountExtendedDays(ordered, weekStart, weekStart.AddDays(7));

        // Günlük sınırı belirleyen hak ise <b>vardiyanın başladığı</b> haftanınki. Pazar
        // akşamı yola çıkıp pazartesiye sarkan sürücü, o vardiyada pazarın hakkını
        // kullanıyor; yeni haftanın hakkına bakmak ona hafta sonu bir uzatma fazladan
        // verirdi.
        var quotaWeekStart = shift.Count > 0
            ? StartOfWeek(shift[0].Start, weekOffset)
            : weekStart;

        var quotaUsed = quotaWeekStart == weekStart
            ? CountExtendedDays(ordered, weekStart, weekStart.AddDays(7)).Completed
            : CountExtendedDays(ordered, quotaWeekStart, quotaWeekStart.AddDays(7)).Completed;

        // Uzatma hakkı bitmişse günlük sınır 9 saatte kalır. Hakkı tüketen yalnızca
        // <b>tamamlanmış</b> günlerdir: içinde bulunulan gün de sayılsaydı, sürücü
        // haftanın ikinci uzatma gününde 9 saati aştığı anda kendi hakkını tüketmiş
        // sayılır, sınır geriye dönük 9 saate iner ve sürücü 10 saate hakkı olduğu
        // hâlde bloke edilip sahte ihlal üretilirdi.
        var dailyLimit = quotaUsed < MaxExtendedDaysPerWeek
            ? ExtendedDailyDrivingMinutes
            : StandardDailyDrivingMinutes;

        CollectViolations(ordered, shift, shiftDriving, continuous, weekly, fortnight,
            dailyLimit, dutyWindow, sinceWeeklyRest, weekStart, asOf, violations);

        var breakDue = continuous >= MaxContinuousDrivingMinutes;

        var canDrive = !breakDue
                       && !dailyRestDue
                       && shiftDriving < dailyLimit
                       && weekly < MaxWeeklyDrivingMinutes
                       && fortnight < MaxFortnightDrivingMinutes;

        // Süren mola: zaman çizgisinin sonu dinlenmeyse ve şu ana kadar geliyorsa. Kapanmamış
        // kayıtlar segmente <paramref name="asOf"/>'ta biten bir aralık olarak giriyor, o yüzden
        // "şu an dinleniyor" demek, son aralığın burada bitmesi demek.
        var resting = ordered.LastOrDefault() is { Activity: DutyActivity.Rest } current
                      && current.End >= asOf
            ? current.Minutes
            : 0;

        var status = new DrivingHoursStatus(
            driverId, continuous, shiftDriving, dailyLimit, weekly, fortnight, extendedDays,
            dutyWindow, sinceWeeklyRest, breakDue, dailyRestDue, canDrive, null, violations)
        {
            RestingMinutes = resting,
        };

        // Kalan süre tek yerde hesaplanıyor (MinutesRemaining); en dar sınır hangisiyse
        // hem ekrandaki sayı hem bu an aynı kaynaktan gelsin.
        return canDrive
            ? status with { AvailableUntil = asOf.AddMinutes(status.MinutesRemaining) }
            : status;
    }

    /// <summary>
    /// Kayıtlar arasındaki uzun boşlukları örtük dinlenmeye çevirir.
    ///
    /// <para><b>Neden gerekli:</b> takograf her anı yazar, mobil uygulama yazmaz. Sürücü
    /// akşam işi bırakıp sabah döndüğünde arada hiçbir kayıt olmaz. Boşluk görmezden
    /// gelinirse iki ayrı günün sürüşü tek vardiyaya yığılır; motor olmayan bir günlük
    /// sınır aşımı üretir ve sürücü hatalı biçimde bloke edilir.</para>
    ///
    /// <para>Yalnızca dokuz saatten uzun boşluklar dolduruluyor. Kısa boşluk mola diye
    /// kredilendirilseydi verilmemiş bir mola verilmiş sayılır, gerçek ihlal gizlenirdi —
    /// bu yönde hata yapmak cezaya yol açar, diğer yönde yalnızca fazladan uyarıya.</para>
    /// </summary>
    private static List<DutySegment> WithImplicitRests(List<DutySegment> ordered, DateTime asOf)
    {
        var filled = new List<DutySegment>(ordered.Count);
        DateTime? previousEnd = null;

        foreach (var segment in ordered)
        {
            if (previousEnd is { } end && (segment.Start - end).TotalMinutes >= ReducedDailyRestMinutes)
                filled.Add(new DutySegment(DutyActivity.Rest, end, segment.Start));

            filled.Add(segment);

            // Kayıtlar çakışabiliyor; boşluk hesabı en ileri bitişe göre yapılmalı.
            previousEnd = previousEnd is { } current && current > segment.End ? current : segment.End;
        }

        // Son kaydın bitiminden bu yana geçen boşluk da dinlenmedir. Doldurulmazsa
        // haftalar önce kaydı kapanmış sürücü hâlâ aynı vardiyadaymış gibi görünür.
        if (previousEnd is { } last && (asOf - last).TotalMinutes >= ReducedDailyRestMinutes)
            filled.Add(new DutySegment(DutyActivity.Rest, last, asOf));

        return filled;
    }

    /// <summary>
    /// Son haftalık dinlenmenin bitişi; yoksa null. Azaltılmış haftalık dinlenme
    /// (24 saat) de sayılır — telafi borcu doğurur ama dönemi kapatır.
    /// </summary>
    private static DateTime? LastWeeklyRestEnd(IReadOnlyList<DutySegment> ordered)
    {
        DateTime? end = null;

        foreach (var segment in ordered)
            if (segment.Activity == DutyActivity.Rest
                && segment.Minutes >= ReducedWeeklyRestMinutes)
                end = segment.End;

        return end;
    }

    /// <summary>
    /// Son geçerli günlük dinlenmeden sonraki faaliyetler. Dokuz saatten kısa duraklama
    /// günlük dinlenme sayılmaz; vardiya devam ediyor demektir.
    /// </summary>
    /// <returns>
    /// Vardiyanın faaliyetleri ve son günlük dinlenmenin bitiş anı. Bitiş anı 24 saatlik
    /// dönemin başlangıcıdır; dinlenme yoksa null.
    /// </returns>
    private static (List<DutySegment> Segments, DateTime? RestEndedAt) CurrentShift(
        List<DutySegment> ordered)
    {
        var lastRestIndex = -1;

        for (var i = 0; i < ordered.Count; i++)
            if (ordered[i].Activity == DutyActivity.Rest
                && ordered[i].Minutes >= ReducedDailyRestMinutes)
                lastRestIndex = i;

        return (ordered.Skip(lastRestIndex + 1).ToList(),
            lastRestIndex >= 0 ? ordered[lastRestIndex].End : null);
    }

    /// <summary>
    /// Son geçerli moladan beri kesintisiz sürüş. Mola 45 dakika kesintisiz olabilir ya da
    /// 15 + 30 dakika olarak <b>bu sırayla</b> bölünebilir; 30 + 15 kabul edilmez.
    /// </summary>
    private static int ContinuousDriving(IReadOnlyList<DutySegment> shift)
    {
        var driving = 0;
        var pendingFirstSplit = false;

        foreach (var segment in shift)
        {
            if (segment.Activity != DutyActivity.Rest)
            {
                // Sürüş dışı çalışma sürüşü kesmez ama molayı da temsil etmez.
                if (segment.Activity == DutyActivity.Driving) driving += segment.Minutes;
                continue;
            }

            if (segment.Minutes >= RequiredBreakMinutes)
            {
                driving = 0;
                pendingFirstSplit = false;
                continue;
            }

            if (pendingFirstSplit && segment.Minutes >= SplitBreakSecondMinutes)
            {
                driving = 0;
                pendingFirstSplit = false;
                continue;
            }

            if (segment.Minutes >= SplitBreakFirstMinutes)
            {
                pendingFirstSplit = true;
                continue;
            }

            // On beş dakikadan kısa duraklama mola sayılmaz; sayaç işlemeye devam eder.
        }

        return driving;
    }

    private static int DrivingBetween(
        IReadOnlyList<DutySegment> ordered, DateTime from, DateTime to) =>
        ordered
            .Where(s => s.Activity == DutyActivity.Driving && s.End > from && s.Start < to)
            .Sum(s => (int)(Min(s.End, to) - Max(s.Start, from)).TotalMinutes);

    /// <summary>
    /// Verilen hafta içinde kaç kez 9 saatin üzerine çıkıldı. Hak iki kezdir; dolduğunda
    /// günlük sınır 9 saate iner.
    ///
    /// <para><b>Sayım vardiya bazlı, dakika bazlı değil.</b> Uzatma hakkını tüketen şey bir
    /// "günlük araç kullanma süresi"dir; o da dinlenmeden dinlenmeye tanımlanan bir bütündür
    /// ve hafta sınırında ikiye bölünemez. Vardiya <b>başladığı</b> haftaya sayılıyor:
    /// pazar akşamı yola çıkıp pazartesiye sarkan sürücü pazarın hakkını kullanır.</para>
    ///
    /// <para>Segmentleri hafta penceresine göre süzüp dakikaları toplamak yanlış sonuç
    /// veriyordu: sınırı aşan pazar vardiyasının tüm sürüşü pazartesiye yazılıyor, o vardiya
    /// hiç 10 saate çıkmasa bile yeni haftanın hakkını yiyordu.</para>
    /// </summary>
    /// <returns>
    /// <c>Completed</c> günlük dinlenmeyle kapanmış uzatma günleri — günlük sınırı belirleyen
    /// sayı budur. <c>Total</c> süren vardiyayı da içerir; ekranda "kaç uzatma kullanıldı"
    /// olarak gösterilir. İkisi ayrı: süren gün hakkı tükettiği anda kendi sınırını
    /// düşürseydi sürücü o günü asla tamamlayamazdı.
    /// </returns>
    private static (int Completed, int Total) CountExtendedDays(
        IReadOnlyList<DutySegment> ordered, DateTime weekStart, DateTime weekEnd)
    {
        var completed = 0;

        DateTime? shiftStart = null;
        var driving = 0;

        bool InWeek() => shiftStart is { } start && start >= weekStart && start < weekEnd;

        foreach (var segment in ordered)
        {
            if (segment.Activity == DutyActivity.Rest && segment.Minutes >= ReducedDailyRestMinutes)
            {
                if (driving > StandardDailyDrivingMinutes && InWeek()) completed++;

                shiftStart = null;
                driving = 0;
                continue;
            }

            shiftStart ??= segment.Start;

            if (segment.Activity == DutyActivity.Driving) driving += segment.Minutes;
        }

        var ongoing = driving > StandardDailyDrivingMinutes && InWeek() ? 1 : 0;

        return (completed, completed + ongoing);
    }

    private static void CollectViolations(
        IReadOnlyList<DutySegment> ordered, IReadOnlyList<DutySegment> shift,
        int shiftDriving, int continuous, int weekly, int fortnight, int dailyLimit,
        int dutyWindow, int sinceWeeklyRest,
        DateTime weekStart, DateTime asOf, List<HoursViolation> violations)
    {
        if (continuous > MaxContinuousDrivingMinutes)
            violations.Add(new HoursViolation("continuous-driving",
                $"Kesintisiz {continuous / 60}s {continuous % 60}dk sürüş — sınır 4s 30dk.",
                shift.LastOrDefault()?.End ?? asOf));

        if (shiftDriving > dailyLimit)
            violations.Add(new HoursViolation("daily-driving",
                $"Günlük {shiftDriving / 60}s sürüş — sınır {dailyLimit / 60}s.",
                shift.LastOrDefault()?.End ?? asOf));

        if (weekly > MaxWeeklyDrivingMinutes)
            violations.Add(new HoursViolation("weekly-driving",
                $"Haftalık {weekly / 60}s sürüş — sınır {MaxWeeklyDrivingMinutes / 60}s.", asOf));

        if (fortnight > MaxFortnightDrivingMinutes)
            violations.Add(new HoursViolation("fortnight-driving",
                $"İki haftalık {fortnight / 60}s sürüş — sınır {MaxFortnightDrivingMinutes / 60}s.",
                asOf));

        // Günlük dinlenme: her 24 saatlik dönem dinlenmeyle kapanmalı. Denetimde en sık
        // yazılan ceza kalemi bu; sürüş sınırları tutsa bile dönem dolmuşsa ihlal vardır.
        if (dutyWindow > DailyRestWindowMinutes)
            violations.Add(new HoursViolation("daily-rest",
                $"Günlük dinlenme alınmadan {Format(dutyWindow)} geçti — dönem 24s.",
                asOf));

        // Haftalık dinlenme en geç altı 24 saatlik dönemin sonunda başlamalı.
        if (sinceWeeklyRest > WeeklyRestIntervalMinutes)
            violations.Add(new HoursViolation("weekly-rest",
                $"Haftalık dinlenme alınmadan {FormatDays(sinceWeeklyRest)} geçti — "
                + $"sınır {MaxDaysBetweenWeeklyRests} gün.",
                asOf));

        // Azaltılmış dinlenme hakkı: haftada üç kez. Aşımı geçmişe dönük bir ihlaldir.
        var reduced = ordered.Count(s =>
            s.Activity == DutyActivity.Rest && s.Start >= weekStart
            && s.Minutes >= ReducedDailyRestMinutes && s.Minutes < StandardDailyRestMinutes);

        if (reduced > MaxReducedRestsPerWeek)
            violations.Add(new HoursViolation("reduced-rest",
                $"Bu hafta {reduced} kez azaltılmış günlük dinlenme — hak {MaxReducedRestsPerWeek}.",
                asOf));
    }

    /// <summary>
    /// Takvim haftasının başı — pazartesi 00:00.
    ///
    /// <para><paramref name="weekOffset"/> haftanın hangi saat diliminde başladığını
    /// söyler: sıfır (varsayılan) UTC demektir. Türkiye için +3 verildiğinde hafta,
    /// UTC'de pazar 21:00'de — yani yerel saatle pazartesi 00:00'da — başlar.</para>
    /// </summary>
    public static DateTime StartOfWeek(DateTime moment, TimeSpan weekOffset = default)
    {
        var local = moment + weekOffset;
        var days = ((int)local.DayOfWeek + 6) % 7;

        return local.Date.AddDays(-days) - weekOffset;
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    public static string Label(DutyActivity activity) => activity switch
    {
        DutyActivity.Driving => "Araç kullanma",
        DutyActivity.OtherWork => "Diğer çalışma",
        DutyActivity.Availability => "Hazır bulunma",
        DutyActivity.Rest => "Mola ve dinlenme",
        _ => activity.ToString(),
    };

    /// <summary>Dakikayı "7s 30dk" biçiminde yazar.</summary>
    public static string Format(int minutes) =>
        minutes >= 60 ? $"{minutes / 60}s {minutes % 60:00}dk" : $"{minutes}dk";

    /// <summary>
    /// Günlerce süren aralığı "6 gün 12 saat" biçiminde yazar.
    ///
    /// <para>Yalnızca tam günü yazmak yanıltıyordu: 6 gün 22 saat "6 gün" görünüyor,
    /// yanındaki "sınır 6 gün" ile birlikte ihlal kendi kendisiyle çelişiyormuş gibi
    /// okunuyordu.</para>
    /// </summary>
    public static string FormatDays(int minutes)
    {
        var days = minutes / DailyRestWindowMinutes;
        var hours = minutes % DailyRestWindowMinutes / 60;

        return hours == 0 ? $"{days} gün" : $"{days} gün {hours} saat";
    }
}
