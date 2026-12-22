using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Bildirimin gönderileceği kanal.</summary>
public enum NotificationChannel
{
    /// <summary>Uygulama içi — panelde çan simgesinde görünür.</summary>
    InApp = 0,

    Email = 1,

    /// <summary>SMS — müşteri ve sürücü bildirimlerinin TR'deki asıl kanalı.</summary>
    Sms = 2,

    /// <summary>Tarayıcı/mobil anlık bildirim.</summary>
    Push = 3,
}

/// <summary>Bildirimin gönderim durumu.</summary>
public enum NotificationStatus
{
    /// <summary>Kuyrukta, henüz gönderilmedi.</summary>
    Pending = 0,

    Sent = 1,

    /// <summary>Sağlayıcı teslim onayı verdi.</summary>
    Delivered = 2,

    /// <summary>Gönderilemedi; <see cref="Notification.Attempts"/> kadar denendi.</summary>
    Failed = 3,

    /// <summary>Alıcının tercihleri ya da eksik iletişim bilgisi nedeniyle atlandı.</summary>
    Skipped = 4,
}

/// <summary>
/// Bildirim olayı — hangi durumda kime haber verileceğini belirler. Şablonlar ve tercihler
/// bu koda bağlanır.
/// </summary>
public enum NotificationEvent
{
    /// <summary>Sipariş alındı — müşteriye.</summary>
    OrderCreated = 0,

    /// <summary>Araç yola çıktı.</summary>
    OrderDispatched = 1,

    /// <summary>Teslimat başladı (son dağıtım).</summary>
    OrderStarted = 2,

    /// <summary>Teslim edildi.</summary>
    OrderCompleted = 3,

    /// <summary>Sipariş iptal edildi.</summary>
    OrderCancelled = 4,

    /// <summary>Yaklaşan teslimat hatırlatması (bir gün önce).</summary>
    DeliveryReminder = 5,

    /// <summary>Randevu gecikmesi — müşteri bilgilendirmesi.</summary>
    DelayNotice = 6,

    /// <summary>Sürücüye yeni görev atandı.</summary>
    DriverAssigned = 7,

    /// <summary>Fatura kesildi.</summary>
    InvoiceIssued = 8,

    /// <summary>Fatura vadesi geçti.</summary>
    InvoiceOverdue = 9,

    /// <summary>Genel/serbest bildirim.</summary>
    Custom = 99,
}

/// <summary>
/// Bildirim şablonu — olay + kanal başına tek metin. Yer tutucular <c>{ad}</c> biçiminde
/// yazılır ve gönderim anında doldurulur.
///
/// <para><b>Neden şablon:</b> "aracınız yola çıktı" mesajının metni operasyon ekibinin
/// değiştirmek isteyeceği bir şeydir; koda gömülü olsaydı her değişiklik sürüm gerektirirdi.
/// Ayrıca SMS karakter maliyetli olduğundan metin uzunluğu üzerinde kontrol gerekir.</para>
/// </summary>
public sealed class NotificationTemplate : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public NotificationEvent Event { get; private set; }
    public NotificationChannel Channel { get; private set; }

    /// <summary>E-posta konusu; SMS ve uygulama içi bildirimde başlık olarak kullanılır.</summary>
    public string? Subject { get; private set; }

    public string Body { get; private set; } = null!;

    public bool IsActive { get; private set; } = true;

    private NotificationTemplate() { }

    public static NotificationTemplate Create(
        NotificationEvent notificationEvent, NotificationChannel channel, string body,
        string? subject = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

        return new NotificationTemplate
        {
            PublicId = PublicIdGenerator.New("ntf_tpl"),
            Event = notificationEvent,
            Channel = channel,
            Body = body.Trim(),
            Subject = subject?.Trim(),
        };
    }

    public void Update(string body, string? subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        Body = body.Trim();
        Subject = subject?.Trim();
    }

    public void SetActive(bool active) => IsActive = active;

    /// <summary>
    /// Yer tutucuları doldurur. Karşılığı olmayan yer tutucu <b>olduğu gibi bırakılmaz</b>,
    /// boşa çevrilir — müşteriye "Sayın {ad}" gitmesi metni bozuk göstermekten kötüdür.
    /// </summary>
    public static string Render(string template, IReadOnlyDictionary<string, string?> values)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;

        var result = new System.Text.StringBuilder(template.Length);
        var i = 0;

        while (i < template.Length)
        {
            var open = template.IndexOf('{', i);
            if (open < 0) { result.Append(template, i, template.Length - i); break; }

            var close = template.IndexOf('}', open + 1);
            if (close < 0) { result.Append(template, i, template.Length - i); break; }

            result.Append(template, i, open - i);

            var key = template[(open + 1)..close];
            result.Append(values.TryGetValue(key, out var value) ? value ?? "" : "");

            i = close + 1;
        }

        return result.ToString().Trim();
    }
}

/// <summary>
/// Gönderilen (ya da gönderilecek) tek bildirim. Kayıt tutulur çünkü "müşteriye haber
/// verdik mi" sorusu operasyonda sürekli sorulur ve SMS ücretli olduğu için mükerrer
/// gönderim doğrudan paradır.
/// </summary>
public sealed class Notification : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    /// <summary>Kalıcı hata dışında kaç kez denenir.</summary>
    public const int MaxAttempts = 3;

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public NotificationEvent Event { get; private set; }
    public NotificationChannel Channel { get; private set; }
    public NotificationStatus Status { get; private set; } = NotificationStatus.Pending;

    /// <summary>Alıcı adresi: e-posta, telefon ya da kullanıcı kimliği.</summary>
    public string Recipient { get; private set; } = null!;

    /// <summary>Panel kullanıcısı alıcıysa kimliği (uygulama içi bildirim için).</summary>
    public Guid? UserId { get; private set; }

    /// <summary>Müşteri alıcıysa kişi kaydı.</summary>
    public Guid? ContactId { get; private set; }

    public string? Subject { get; private set; }
    public string Body { get; private set; } = null!;

    /// <summary>İlgili kayıt (sipariş, fatura, sefer) — bildirimden kaynağa gitmek için.</summary>
    public Guid? SourceId { get; private set; }
    public string? SourceType { get; private set; }

    public int Attempts { get; private set; }
    public DateTime? SentAt { get; private set; }
    public DateTime? ReadAt { get; private set; }

    /// <summary>Sağlayıcının verdiği mesaj kimliği — teslim sorgusu ve fatura eşleştirmesi için.</summary>
    public string? ProviderMessageId { get; private set; }

    public string? Error { get; private set; }

    private Notification() { }

    public static Notification Create(
        NotificationEvent notificationEvent, NotificationChannel channel, string recipient,
        string body, string? subject = null, Guid? userId = null, Guid? contactId = null,
        Guid? sourceId = null, string? sourceType = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipient);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

        return new Notification
        {
            PublicId = PublicIdGenerator.New("ntf"),
            Event = notificationEvent,
            Channel = channel,
            Recipient = recipient.Trim(),
            Body = body.Trim(),
            Subject = subject?.Trim(),
            UserId = userId,
            ContactId = contactId,
            SourceId = sourceId,
            SourceType = sourceType,
        };
    }

    public void MarkSent(DateTime utcNow, string? providerMessageId = null)
    {
        Status = NotificationStatus.Sent;
        SentAt = utcNow;
        ProviderMessageId = providerMessageId;
        Attempts++;
        Error = null;
    }

    public void MarkDelivered() => Status = NotificationStatus.Delivered;

    /// <summary>
    /// Başarısız denemeyi kaydeder. Deneme hakkı dolunca durum kalıcı olarak
    /// <see cref="NotificationStatus.Failed"/> olur; öncesinde kuyrukta kalır.
    /// </summary>
    public void MarkFailed(string error, bool permanent = false)
    {
        Attempts++;
        Error = error.Length > 512 ? error[..512] : error;

        Status = permanent || Attempts >= MaxAttempts
            ? NotificationStatus.Failed
            : NotificationStatus.Pending;
    }

    /// <summary>Alıcının tercihi ya da eksik iletişim bilgisi nedeniyle gönderilmedi.</summary>
    public void MarkSkipped(string reason)
    {
        Status = NotificationStatus.Skipped;
        Error = reason;
    }

    public void MarkRead(DateTime utcNow) => ReadAt ??= utcNow;

    /// <summary>Yeniden denemeye uygun mu?</summary>
    public bool CanRetry => Status == NotificationStatus.Pending && Attempts < MaxAttempts;
}

/// <summary>
/// Bildirim tercihi — bir olayın hangi kanallardan gönderileceği. Kayıt yoksa
/// <see cref="Defaults"/> geçerlidir.
///
/// <para>SMS ücretli olduğu için varsayılan olarak yalnızca müşterinin gerçekten önemsediği
/// olaylarda açıktır (yola çıktı, teslim edildi, gecikme). Her durum değişikliğinde SMS
/// atmak hem maliyet hem rahatsızlıktır.</para>
/// </summary>
public sealed class NotificationPreference : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public NotificationEvent Event { get; private set; }

    public bool EmailEnabled { get; private set; }
    public bool SmsEnabled { get; private set; }
    public bool PushEnabled { get; private set; }
    public bool InAppEnabled { get; private set; } = true;

    private NotificationPreference() { }

    public static NotificationPreference Create(
        NotificationEvent notificationEvent,
        bool emailEnabled = false, bool smsEnabled = false,
        bool pushEnabled = false, bool inAppEnabled = true) =>
        new()
        {
            Event = notificationEvent,
            EmailEnabled = emailEnabled,
            SmsEnabled = smsEnabled,
            PushEnabled = pushEnabled,
            InAppEnabled = inAppEnabled,
        };

    public void Update(bool emailEnabled, bool smsEnabled, bool pushEnabled, bool inAppEnabled)
    {
        EmailEnabled = emailEnabled;
        SmsEnabled = smsEnabled;
        PushEnabled = pushEnabled;
        InAppEnabled = inAppEnabled;
    }

    public bool IsEnabled(NotificationChannel channel) => channel switch
    {
        NotificationChannel.Email => EmailEnabled,
        NotificationChannel.Sms => SmsEnabled,
        NotificationChannel.Push => PushEnabled,
        _ => InAppEnabled,
    };

    /// <summary>
    /// Tercih kaydı yokken uygulanan varsayılanlar. SMS yalnızca müşterinin beklediği üç
    /// olayda açık; gerisi e-posta ve uygulama içi.
    /// </summary>
    public static (bool Email, bool Sms, bool Push, bool InApp) Defaults(NotificationEvent e) => e switch
    {
        NotificationEvent.OrderDispatched or NotificationEvent.OrderCompleted
            or NotificationEvent.DelayNotice => (true, true, true, true),

        NotificationEvent.DeliveryReminder => (true, true, false, true),

        NotificationEvent.DriverAssigned => (false, true, true, true),

        NotificationEvent.InvoiceIssued or NotificationEvent.InvoiceOverdue => (true, false, false, true),

        _ => (true, false, false, true),
    };
}
