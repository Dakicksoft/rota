using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>İzin türü. Yalnızca yıllık ücretli izin bakiyeden düşer.</summary>
public enum LeaveType
{
    /// <summary>Yıllık ücretli izin — bakiyeden düşer.</summary>
    Annual = 0,

    /// <summary>Mazeret izni (doğum, evlilik, ölüm) — kanuni, bakiyeden düşmez.</summary>
    Excuse = 1,

    /// <summary>Raporlu (istirahat) — bakiyeden düşmez.</summary>
    Sick = 2,

    /// <summary>Ücretsiz izin — bakiyeden düşmez ama kıdemi etkiler.</summary>
    Unpaid = 3,

    /// <summary>İdari izin.</summary>
    Administrative = 4,
}

/// <summary>İzin talebinin durumu.</summary>
public enum LeaveStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Cancelled = 3,
}

/// <summary>
/// İzin talebi.
///
/// <para><b>Neden gün sayısı ayrı tutuluyor:</b> takvim aralığından hesaplanan gün sayısı
/// hafta sonu ve resmî tatilleri içerir. İş günü hesabı takvim bilgisi gerektirdiği için
/// gün sayısı talep oluşturulurken belirlenir ve kayda yazılır — sonradan tatil listesi
/// değişse bile onaylanmış izin değişmez.</para>
/// </summary>
public sealed class LeaveRequest : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid EmployeeId { get; private set; }
    public LeaveType Type { get; private set; }

    public DateOnly StartsOn { get; private set; }
    public DateOnly EndsOn { get; private set; }

    /// <summary>Bakiyeden düşülecek gün — hafta sonu ve tatiller hariç.</summary>
    public int Days { get; private set; }

    public LeaveStatus Status { get; private set; } = LeaveStatus.Pending;

    public string? Reason { get; private set; }
    public string? DecisionNote { get; private set; }

    public Guid? DecidedBy { get; private set; }
    public DateTime? DecidedAt { get; private set; }

    private LeaveRequest() { }

    public static LeaveRequest Create(
        Guid employeeId, LeaveType type, DateOnly startsOn, DateOnly endsOn, int days,
        string? reason = null)
    {
        if (endsOn < startsOn)
            throw new ArgumentException("Bitiş başlangıçtan önce olamaz.", nameof(endsOn));

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(days);

        // Gün sayısı takvim aralığını aşamaz; aşıyorsa hesap yanlıştır.
        var span = endsOn.DayNumber - startsOn.DayNumber + 1;
        if (days > span)
            throw new ArgumentException(
                $"İzin günü ({days}) tarih aralığından ({span}) fazla olamaz.", nameof(days));

        return new LeaveRequest
        {
            PublicId = PublicIdGenerator.New("leave"),
            EmployeeId = employeeId,
            Type = type,
            StartsOn = startsOn,
            EndsOn = endsOn,
            Days = days,
            Reason = reason?.Trim(),
        };
    }

    public bool Approve(Guid approvedBy, DateTime at, string? note = null)
    {
        if (Status != LeaveStatus.Pending) return false;

        Status = LeaveStatus.Approved;
        DecidedBy = approvedBy;
        DecidedAt = at;
        DecisionNote = note?.Trim();
        return true;
    }

    public bool Reject(Guid rejectedBy, DateTime at, string reason)
    {
        if (Status != LeaveStatus.Pending) return false;

        Status = LeaveStatus.Rejected;
        DecidedBy = rejectedBy;
        DecidedAt = at;
        DecisionNote = string.IsNullOrWhiteSpace(reason) ? "Gerekçe belirtilmedi." : reason.Trim();
        return true;
    }

    /// <summary>
    /// İptal. Başlamış izin iptal edilemez — kullanılmış gün geri alınmaz.
    /// </summary>
    public bool Cancel(DateOnly today)
    {
        if (Status is LeaveStatus.Cancelled or LeaveStatus.Rejected) return false;
        if (Status == LeaveStatus.Approved && StartsOn <= today) return false;

        Status = LeaveStatus.Cancelled;
        return true;
    }

    /// <summary>Yalnızca onaylanmış yıllık izin bakiyeden düşer.</summary>
    public bool ConsumesBalance => Status == LeaveStatus.Approved && Type == LeaveType.Annual;

    /// <summary>Verilen tarihte izinde mi — sefer ataması bunu sormalı.</summary>
    public bool CoversDate(DateOnly date) =>
        Status == LeaveStatus.Approved && StartsOn <= date && EndsOn >= date;

    /// <summary>İki izin aralığı çakışıyor mu.</summary>
    public bool Overlaps(DateOnly startsOn, DateOnly endsOn) =>
        StartsOn <= endsOn && EndsOn >= startsOn;

    public static string Label(LeaveType type) => type switch
    {
        LeaveType.Annual => "Yıllık ücretli izin",
        LeaveType.Excuse => "Mazeret izni",
        LeaveType.Sick => "Raporlu",
        LeaveType.Unpaid => "Ücretsiz izin",
        LeaveType.Administrative => "İdari izin",
        _ => type.ToString(),
    };

    public static string Label(LeaveStatus status) => status switch
    {
        LeaveStatus.Pending => "Onay bekliyor",
        LeaveStatus.Approved => "Onaylandı",
        LeaveStatus.Rejected => "Reddedildi",
        LeaveStatus.Cancelled => "İptal edildi",
        _ => status.ToString(),
    };
}
