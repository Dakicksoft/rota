using Rota.Domain.Common;
using Rota.Domain.Enums;

namespace Rota.Domain.Entities;

/// <summary>Uyarının aciliyeti — panelde renk, bildirimde kanal seçimi bunu izler.</summary>
public enum AlertSeverity
{
    Info = 0,
    Warning = 1,

    /// <summary>Operasyonun müdahale etmesi gereken durum.</summary>
    Critical = 2,
}

/// <summary>
/// Uyarı kuralı — hangi koşulun ne zaman uyarı sayılacağı. Eşik ve bekleme süresi
/// şirkete göre değişir: birinde 30 dakikalık gecikme normal, diğerinde kriz.
///
/// <para><b>Neden bekleme süresi (cooldown):</b> motor periyodik çalışır; aynı geciken
/// sipariş her turda yeniden uyarı üretirse operasyon ekibi listeyi okumayı bırakır.</para>
/// </summary>
public sealed class AlertRule : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public AlertType Type { get; private set; }
    public string Name { get; private set; } = null!;
    public AlertSeverity Severity { get; private set; } = AlertSeverity.Warning;

    public bool IsActive { get; private set; } = true;

    /// <summary>
    /// Eşik dakikası — anlamı kural tipine göre değişir: gecikme toleransı, atanmadan
    /// bekleme süresi, sürücüden konum gelmeme süresi, fatura vadesinden sonraki gün payı.
    /// </summary>
    public int ThresholdMinutes { get; private set; }

    /// <summary>Aynı kayıt için iki uyarı arasında geçmesi gereken en kısa süre.</summary>
    public int CooldownMinutes { get; private set; } = 60;

    /// <summary>Uyarı tetiklendiğinde bildirim gönderilsin mi (Adım 8 altyapısı).</summary>
    public bool NotifyEnabled { get; private set; } = true;

    /// <summary>Uyarı tetiklendiğinde <c>alert.triggered</c> webhook'u yayınlansın mı.</summary>
    public bool WebhookEnabled { get; private set; } = true;

    public DateTime? LastEvaluatedAt { get; private set; }

    private AlertRule() { }

    public static AlertRule Create(
        AlertType type, string name, int thresholdMinutes,
        AlertSeverity severity = AlertSeverity.Warning, int cooldownMinutes = 60,
        bool notifyEnabled = true, bool webhookEnabled = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(thresholdMinutes);

        return new AlertRule
        {
            PublicId = PublicIdGenerator.New("arl"),
            Type = type,
            Name = name.Trim(),
            ThresholdMinutes = thresholdMinutes,
            Severity = severity,
            CooldownMinutes = Math.Max(0, cooldownMinutes),
            NotifyEnabled = notifyEnabled,
            WebhookEnabled = webhookEnabled,
        };
    }

    public void Update(
        string name, int thresholdMinutes, AlertSeverity severity, int cooldownMinutes,
        bool notifyEnabled, bool webhookEnabled)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(thresholdMinutes);

        Name = name.Trim();
        ThresholdMinutes = thresholdMinutes;
        Severity = severity;
        CooldownMinutes = Math.Max(0, cooldownMinutes);
        NotifyEnabled = notifyEnabled;
        WebhookEnabled = webhookEnabled;
    }

    public void SetActive(bool active) => IsActive = active;

    public void MarkEvaluated(DateTime utcNow) => LastEvaluatedAt = utcNow;

    /// <summary>
    /// Her kural tipi için makul başlangıç eşiği. Şirket kendi değerini girene kadar
    /// motor boş kalmasın diye seed bunları kullanır.
    /// </summary>
    public static (int ThresholdMinutes, AlertSeverity Severity, int CooldownMinutes) Defaults(AlertType type) =>
        type switch
        {
            // Randevuyu 30 dk aşan teslimat müşteriye haber verilmesi gereken bir gecikmedir.
            AlertType.OrderDelayed => (30, AlertSeverity.Warning, 120),

            // İki saat atanmamış sipariş sevkiyat masasının gözünden kaçmış demektir.
            AlertType.OrderUnassigned => (120, AlertSeverity.Warning, 120),

            // Görevdeki sürücüden 30 dk konum gelmiyorsa ya cihaz ya sürücü sorunlu.
            AlertType.DriverOffline => (30, AlertSeverity.Critical, 60),

            AlertType.GeofenceBreach => (0, AlertSeverity.Critical, 30),

            // Bakım tarihi gelmiş aracı günde bir hatırlatmak yeterli (1440 dk).
            AlertType.MaintenanceDue => (0, AlertSeverity.Info, 1440),

            // Vadesi geçen faturayı da günde bir hatırlat.
            AlertType.InvoiceOverdue => (0, AlertSeverity.Warning, 1440),

            _ => (60, AlertSeverity.Warning, 60),
        };

    public static string DefaultName(AlertType type) => type switch
    {
        AlertType.OrderDelayed => "Geciken teslimat",
        AlertType.OrderUnassigned => "Atanmamış sipariş",
        AlertType.DriverOffline => "Sürücü konum göndermiyor",
        AlertType.GeofenceBreach => "Hizmet alanı ihlali",
        AlertType.MaintenanceDue => "Bakım zamanı geldi",
        AlertType.InvoiceOverdue => "Vadesi geçmiş fatura",
        _ => type.ToString(),
    };
}

/// <summary>Uyarının yaşam döngüsü.</summary>
public enum AlertIncidentStatus
{
    /// <summary>Yeni tetiklendi, kimse bakmadı.</summary>
    Open = 0,

    /// <summary>Operasyon gördü ve üstlendi.</summary>
    Acknowledged = 1,

    /// <summary>Sorun giderildi (elle ya da koşul ortadan kalktığı için).</summary>
    Resolved = 2,
}

/// <summary>
/// Tetiklenmiş tek uyarı. Kuraldan ayrı tutulur: kural tanımdır, olay ise geçmiştir —
/// "bu ay kaç sipariş gecikti" sorusu ancak olaylar kayıtlıysa yanıtlanabilir.
/// </summary>
public sealed class AlertIncident : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid RuleId { get; private set; }
    public AlertType Type { get; private set; }
    public AlertSeverity Severity { get; private set; }
    public AlertIncidentStatus Status { get; private set; } = AlertIncidentStatus.Open;

    /// <summary>Uyarının konusu: sipariş, araç, sürücü ya da fatura kaydı.</summary>
    public Guid? SubjectId { get; private set; }
    public string? SubjectType { get; private set; }

    /// <summary>Konunun okunabilir kimliği (ör. sipariş kodu) — listede kayda gitmeden anlaşılsın.</summary>
    public string? SubjectLabel { get; private set; }

    public string Message { get; private set; } = null!;

    /// <summary>Eşiğin ne kadar aşıldığı — listeyi önceliklendirmek için.</summary>
    public int? OverdueMinutes { get; private set; }

    public DateTime TriggeredAt { get; private set; }
    public DateTime? AcknowledgedAt { get; private set; }
    public Guid? AcknowledgedBy { get; private set; }
    public DateTime? ResolvedAt { get; private set; }
    public string? ResolutionNote { get; private set; }

    private AlertIncident() { }

    public static AlertIncident Create(
        AlertRule rule, string message, DateTime utcNow,
        Guid? subjectId = null, string? subjectType = null, string? subjectLabel = null,
        int? overdueMinutes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        return new AlertIncident
        {
            PublicId = PublicIdGenerator.New("ainc"),
            RuleId = rule.Id,
            Type = rule.Type,
            Severity = rule.Severity,
            SubjectId = subjectId,
            SubjectType = subjectType,
            SubjectLabel = subjectLabel,
            Message = message.Trim(),
            OverdueMinutes = overdueMinutes,
            TriggeredAt = utcNow,
        };
    }

    public void Acknowledge(DateTime utcNow, Guid? userId)
    {
        if (Status != AlertIncidentStatus.Open) return;

        Status = AlertIncidentStatus.Acknowledged;
        AcknowledgedAt = utcNow;
        AcknowledgedBy = userId;
    }

    public void Resolve(DateTime utcNow, string? note = null)
    {
        Status = AlertIncidentStatus.Resolved;
        ResolvedAt = utcNow;
        ResolutionNote = note?.Trim();
    }

    public bool IsOpen => Status != AlertIncidentStatus.Resolved;
}
