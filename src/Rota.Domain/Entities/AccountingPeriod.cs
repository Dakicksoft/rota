using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Muhasebe döneminin durumu. Üç kademe var çünkü "kapalı" ile "beyan edilmiş" aynı şey değil:
/// kapalı bir aya yetkili kullanıcı geri dönebilir, beyanı verilmiş aya kimse dönemez.
/// </summary>
public enum PeriodStatus
{
    /// <summary>Açık — kayıt serbest.</summary>
    Open = 0,

    /// <summary>
    /// Kapalı — muhasebeci ayı bağladı. Yeni kayıt kabul edilmez; yetkili kullanıcı
    /// gerekçesiyle yeniden açabilir.
    /// </summary>
    Closed = 1,

    /// <summary>
    /// Kilitli — KDV/muhtasar beyanı verilmiş ya da yıl sonu kapanışı yapılmış.
    /// Geriye dönük kayıt beyanla defteri çelişkiye düşürür; yeniden açılamaz,
    /// düzeltme cari döneme ters kayıtla yapılır.
    /// </summary>
    Locked = 2,
}

/// <summary>
/// Muhasebe dönemi (yıl-ay). Kayıt tarihi bu tabloya bakılarak kabul edilir.
///
/// <para><b>Kayıt yoksa dönem açıktır.</b> Şirketin her ayı için önceden satır açmasını
/// beklemek gerçekçi değil; kilit ancak bilinçli kapatmayla doğar. Bunun karşılığı,
/// dönem satırının kapanışın kendisi kadar denetim kaydı taşımasıdır: kimin ne zaman
/// kapattığı, yeniden açtıysa neden açtığı satırın üstünde durur.</para>
/// </summary>
public sealed class AccountingPeriod : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public int Year { get; private set; }

    /// <summary>Ay (1–12).</summary>
    public int Month { get; private set; }

    public PeriodStatus Status { get; private set; } = PeriodStatus.Open;

    public DateTimeOffset? ClosedAt { get; private set; }
    public string? ClosedBy { get; private set; }

    public DateTimeOffset? LockedAt { get; private set; }
    public string? LockedBy { get; private set; }

    /// <summary>Son yeniden açma gerekçesi — denetimde ilk sorulan şey budur.</summary>
    public string? ReopenReason { get; private set; }
    public DateTimeOffset? ReopenedAt { get; private set; }
    public string? ReopenedBy { get; private set; }

    /// <summary>Kaç kez yeniden açıldı — sık açılan dönem bir süreç sorununun işaretidir.</summary>
    public int ReopenCount { get; private set; }

    public string? Notes { get; private set; }

    private AccountingPeriod() { }

    public static AccountingPeriod Create(int year, int month, PeriodStatus status = PeriodStatus.Open)
    {
        Validate(year, month);

        return new AccountingPeriod
        {
            PublicId = PublicIdGenerator.New("period"),
            Year = year,
            Month = month,
            Status = status,
        };
    }

    public static void Validate(int year, int month)
    {
        if (year is < 2000 or > 2100)
            throw new ArgumentOutOfRangeException(nameof(year), "Yıl 2000–2100 aralığında olmalı.");

        if (month is < 1 or > 12)
            throw new ArgumentOutOfRangeException(nameof(month), "Ay 1–12 aralığında olmalı.");
    }

    /// <summary>Dönemin ilk günü.</summary>
    public DateOnly FirstDay => new(Year, Month, 1);

    /// <summary>Dönemin son günü.</summary>
    public DateOnly LastDay => new(Year, Month, DateTime.DaysInMonth(Year, Month));

    /// <summary>Bu döneme kayıt atılabilir mi.</summary>
    public bool AcceptsEntries => Status == PeriodStatus.Open;

    public void Close(DateTimeOffset at, string? by, string? notes = null)
    {
        if (Status == PeriodStatus.Locked)
            throw new InvalidOperationException($"{Label} kilitli; kapatma işlemi uygulanamaz.");

        Status = PeriodStatus.Closed;
        ClosedAt = at;
        ClosedBy = by;
        if (!string.IsNullOrWhiteSpace(notes)) Notes = notes.Trim();
    }

    /// <summary>
    /// Dönemi kilitler. Kapalı olmayan dönem de doğrudan kilitlenebilir — beyan verildiğinde
    /// muhasebecinin önce "kapat" sonra "kilitle" demesini beklemek gereksiz sürtünme.
    /// </summary>
    public void Lock(DateTimeOffset at, string? by, string? notes = null)
    {
        Status = PeriodStatus.Locked;
        LockedAt = at;
        LockedBy = by;
        ClosedAt ??= at;
        ClosedBy ??= by;
        if (!string.IsNullOrWhiteSpace(notes)) Notes = notes.Trim();
    }

    /// <summary>
    /// Kapalı dönemi yeniden açar. Kilitli dönem açılmaz: beyanı verilmiş bir aya kayıt
    /// atmak defterle beyanı çelişkiye düşürür, düzeltme cari döneme ters kayıtla yapılır.
    /// </summary>
    public void Reopen(DateTimeOffset at, string? by, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (Status == PeriodStatus.Locked)
            throw new InvalidOperationException(
                $"{Label} kilitli (beyan verilmiş); yeniden açılamaz. "
                + "Düzeltmeyi cari döneme ters kayıtla yapın.");

        if (Status == PeriodStatus.Open) return;

        Status = PeriodStatus.Open;
        ReopenReason = reason.Trim();
        ReopenedAt = at;
        ReopenedBy = by;
        ReopenCount++;
        ClosedAt = null;
        ClosedBy = null;
    }

    /// <summary>İnsan okunur dönem adı — hata mesajlarında geçer.</summary>
    public string Label => $"{MonthName(Month)} {Year}";

    public static string MonthName(int month) => month switch
    {
        1 => "Ocak", 2 => "Şubat", 3 => "Mart", 4 => "Nisan",
        5 => "Mayıs", 6 => "Haziran", 7 => "Temmuz", 8 => "Ağustos",
        9 => "Eylül", 10 => "Ekim", 11 => "Kasım", 12 => "Aralık",
        _ => month.ToString(),
    };

    public static string StatusLabel(PeriodStatus status) => status switch
    {
        PeriodStatus.Open => "Açık",
        PeriodStatus.Closed => "Kapalı",
        PeriodStatus.Locked => "Kilitli",
        _ => status.ToString(),
    };
}
