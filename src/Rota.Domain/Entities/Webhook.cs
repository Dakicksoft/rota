using System.Security.Cryptography;
using System.Text;
using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Dışarıya yayınlanan olayların kataloğu. Enum değil string: müşterinin entegrasyonu
/// bizim sürüm numaramıza bağlı olmasın, yeni olay eklemek eski aboneleri bozmasın.
/// </summary>
public static class WebhookEvents
{
    public const string OrderCreated = "order.created";
    public const string OrderDispatched = "order.dispatched";
    public const string OrderStarted = "order.started";
    public const string OrderCompleted = "order.completed";
    public const string OrderCancelled = "order.cancelled";
    public const string OrderDriverAssigned = "order.driver_assigned";

    public const string WaypointArrived = "waypoint.arrived";
    public const string WaypointDeparted = "waypoint.departed";

    public const string InvoiceIssued = "invoice.issued";
    public const string InvoicePaid = "invoice.paid";

    public const string AlertTriggered = "alert.triggered";

    /// <summary>Sevkiyat istisnası — hasar, eksik teslim, ret…</summary>
    public const string ShipmentException = "shipment.exception";

    /// <summary>Yükleme planındaki bütün kalemler araca yüklendi.</summary>
    public const string LoadingCompleted = "loading.completed";

    /// <summary>Tamamlandığı bildirilen yükleme yeniden açıldı (işaret kalktı ya da kalem eklendi).</summary>
    public const string LoadingReopened = "loading.reopened";

    /// <summary>Uç noktanın kurulumunu doğrulamak için elle gönderilen deneme olayı.</summary>
    public const string Ping = "ping";

    public static IReadOnlyList<string> All { get; } =
    [
        OrderCreated, OrderDispatched, OrderStarted, OrderCompleted, OrderCancelled,
        OrderDriverAssigned, WaypointArrived, WaypointDeparted,
        InvoiceIssued, InvoicePaid, AlertTriggered, ShipmentException,
        LoadingCompleted, LoadingReopened, Ping,
    ];

    /// <summary>
    /// Abonelik deseni olayla eşleşiyor mu? <c>*</c> her şeyi, <c>order.*</c> bir ailenin
    /// tamamını kapsar. Desen olmadan her yeni olay için aboneliğin elle güncellenmesi
    /// gerekirdi.
    /// </summary>
    public static bool Matches(string pattern, string eventName)
    {
        if (string.IsNullOrWhiteSpace(pattern) || string.IsNullOrWhiteSpace(eventName)) return false;

        pattern = pattern.Trim();
        if (pattern == "*") return true;

        if (pattern.EndsWith(".*", StringComparison.Ordinal))
        {
            var prefix = pattern[..^1]; // "order." — noktayı koru ki "orders.x" eşleşmesin
            return eventName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(pattern, eventName, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Webhook imzası. Gövde hem zaman damgasıyla birlikte imzalanır: imza tek başına olsaydı
/// saldırgan eski bir isteği aynen tekrar gönderebilirdi (replay).
///
/// <para>Başlık biçimi Stripe'ınkiyle aynı — müşteri entegrasyonlarının çoğu bu deseni
/// zaten tanıyor: <c>X-Rota-Signature: t=1735689600,v1=&lt;hex&gt;</c></para>
/// </summary>
public static class WebhookSignature
{
    public const string HeaderName = "X-Rota-Signature";

    /// <summary>Zaman damgası bu kadar eskiyse istek reddedilmeli.</summary>
    public static readonly TimeSpan DefaultTolerance = TimeSpan.FromMinutes(5);

    public static string Compute(string secret, long timestamp, string payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var signed = hmac.ComputeHash(Encoding.UTF8.GetBytes($"{timestamp}.{payload}"));

        return Convert.ToHexStringLower(signed);
    }

    public static string BuildHeader(string secret, long timestamp, string payload) =>
        $"t={timestamp},v1={Compute(secret, timestamp, payload)}";

    /// <summary>
    /// Alıcı tarafın doğrulaması — kendi entegrasyonumuzda ve testte kullanılır.
    /// Karşılaştırma sabit zamanlıdır; <c>==</c> ile yapılan karşılaştırma imzayı
    /// karakter karakter tahmin etmeye açık kapı bırakır.
    /// </summary>
    public static bool Verify(
        string secret, string header, string payload, DateTime utcNow, TimeSpan? tolerance = null)
    {
        if (string.IsNullOrWhiteSpace(header)) return false;

        long? timestamp = null;
        string? signature = null;

        foreach (var part in header.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0) continue;

            var key = part[..separator];
            var value = part[(separator + 1)..];

            if (key == "t" && long.TryParse(value, out var parsed)) timestamp = parsed;
            else if (key == "v1") signature = value;
        }

        if (timestamp is not { } ts || signature is null) return false;

        var age = utcNow - DateTimeOffset.FromUnixTimeSeconds(ts).UtcDateTime;
        if (age.Duration() > (tolerance ?? DefaultTolerance)) return false;

        var expected = Compute(secret, ts, payload);

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(signature));
    }
}

/// <summary>
/// Müşterinin webhook uç noktası. Her şirket kendi uçlarını tanımlar ve hangi olaylara
/// abone olacağını seçer.
/// </summary>
public sealed class WebhookEndpoint : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    /// <summary>Bu kadar ardışık başarısızlıktan sonra uç kendiliğinden kapatılır.</summary>
    public const int MaxConsecutiveFailures = 10;

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Url { get; private set; } = null!;
    public string? Description { get; private set; }

    /// <summary>İmzalama sırrı. Yalnızca oluşturma ve döndürme anında açık gösterilir.</summary>
    public string Secret { get; private set; } = null!;

    /// <summary>Abone olunan olay desenleri, virgülle ayrılmış: <c>order.*,invoice.paid</c></summary>
    public string Events { get; private set; } = "*";

    public bool IsActive { get; private set; } = true;

    public int ConsecutiveFailures { get; private set; }
    public DateTime? LastSuccessAt { get; private set; }
    public DateTime? LastFailureAt { get; private set; }
    public DateTime? DisabledAt { get; private set; }
    public string? DisabledReason { get; private set; }

    private WebhookEndpoint() { }

    public static WebhookEndpoint Create(string url, string? events = null, string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Webhook adresi http veya https olmalı.", nameof(url));

        return new WebhookEndpoint
        {
            PublicId = PublicIdGenerator.New("whk"),
            Url = url.Trim(),
            Events = NormalizeEvents(events),
            Description = description?.Trim(),
            Secret = GenerateSecret(),
        };
    }

    public void Update(string url, string? events, string? description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        Url = url.Trim();
        Events = NormalizeEvents(events);
        Description = description?.Trim();
    }

    /// <summary>Sır sızdıysa değiştirilir; eski sırla imzalanmış istekler artık doğrulanmaz.</summary>
    public string RotateSecret()
    {
        Secret = GenerateSecret();
        return Secret;
    }

    public bool Subscribes(string eventName) =>
        Events.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(pattern => WebhookEvents.Matches(pattern, eventName));

    public void RecordSuccess(DateTime utcNow)
    {
        ConsecutiveFailures = 0;
        LastSuccessAt = utcNow;
    }

    /// <summary>
    /// Başarısızlığı sayar; eşiği aşınca ucu kapatır. Ölü bir adrese sonsuza kadar istek
    /// atmak hem bizim kaynağımızı hem müşterinin log'unu boşuna doldurur.
    /// </summary>
    public void RecordFailure(DateTime utcNow)
    {
        ConsecutiveFailures++;
        LastFailureAt = utcNow;

        if (ConsecutiveFailures >= MaxConsecutiveFailures)
            Disable($"{MaxConsecutiveFailures} ardışık başarısız gönderim.", utcNow);
    }

    public void Disable(string reason, DateTime utcNow)
    {
        IsActive = false;
        DisabledAt = utcNow;
        DisabledReason = reason;
    }

    /// <summary>Kullanıcı sorunu giderdikten sonra ucu tekrar açar; sayaç sıfırlanır.</summary>
    public void Enable()
    {
        IsActive = true;
        ConsecutiveFailures = 0;
        DisabledAt = null;
        DisabledReason = null;
    }

    /// <summary>Sırrın yalnızca son dört hanesi gösterilir; tamamı listede durmamalı.</summary>
    public string MaskedSecret =>
        Secret.Length <= 8 ? new string('•', 8) : $"whsec_••••{Secret[^4..]}";

    private static string GenerateSecret() =>
        $"whsec_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24))}";

    private static string NormalizeEvents(string? events)
    {
        if (string.IsNullOrWhiteSpace(events)) return "*";

        var patterns = events
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.ToLowerInvariant())
            .Distinct()
            .ToArray();

        return patterns.Length == 0 ? "*" : string.Join(',', patterns);
    }
}

public enum WebhookDeliveryStatus
{
    /// <summary>Kuyrukta ya da yeniden deneme bekliyor.</summary>
    Pending = 0,

    Delivered = 1,

    /// <summary>Deneme hakkı doldu ya da kalıcı hata alındı.</summary>
    Failed = 2,
}

/// <summary>
/// Tek bir webhook gönderimi. Her deneme kayda işlenir: "bu olayı size gönderdik mi"
/// tartışması entegrasyonlarda sürekli çıkar ve yanıtı tahminle verilemez.
/// </summary>
public sealed class WebhookDelivery : BaseAuditableEntity, ICompanyScoped
{
    public const int MaxAttempts = 5;

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public Guid EndpointId { get; private set; }
    public string Event { get; private set; } = null!;

    /// <summary>Gönderilen JSON gövdesi — yeniden gönderim aynı gövdeyi kullanır.</summary>
    public string Payload { get; private set; } = null!;

    public WebhookDeliveryStatus Status { get; private set; } = WebhookDeliveryStatus.Pending;
    public int Attempts { get; private set; }

    public int? ResponseStatusCode { get; private set; }
    public string? ResponseBody { get; private set; }
    public string? Error { get; private set; }
    public int? DurationMs { get; private set; }

    public DateTime? NextAttemptAt { get; private set; }
    public DateTime? DeliveredAt { get; private set; }

    private WebhookDelivery() { }

    public static WebhookDelivery Create(Guid endpointId, string eventName, string payload, DateTime utcNow)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);

        return new WebhookDelivery
        {
            PublicId = PublicIdGenerator.New("whd"),
            EndpointId = endpointId,
            Event = eventName.Trim(),
            Payload = payload,
            NextAttemptAt = utcNow,
        };
    }

    public void MarkDelivered(int statusCode, int durationMs, DateTime utcNow)
    {
        Attempts++;
        Status = WebhookDeliveryStatus.Delivered;
        ResponseStatusCode = statusCode;
        DurationMs = durationMs;
        DeliveredAt = utcNow;
        NextAttemptAt = null;
        Error = null;
    }

    /// <summary>
    /// Başarısız denemeyi işler. Kalıcı hatada (4xx — adres yanlış, kimlik reddedildi)
    /// yeniden denemek anlamsızdır; geçici hatada üstel gecikmeyle tekrar kuyruğa alınır.
    /// </summary>
    public void MarkFailed(
        string error, DateTime utcNow, int? statusCode = null, string? responseBody = null,
        bool permanent = false, int? durationMs = null)
    {
        Attempts++;
        ResponseStatusCode = statusCode;
        ResponseBody = Truncate(responseBody, 1000);
        Error = Truncate(error, 512);
        DurationMs = durationMs;

        if (permanent || Attempts >= MaxAttempts)
        {
            Status = WebhookDeliveryStatus.Failed;
            NextAttemptAt = null;
            return;
        }

        Status = WebhookDeliveryStatus.Pending;
        NextAttemptAt = utcNow + BackoffFor(Attempts);
    }

    /// <summary>Elle yeniden gönderim: başarısız kaydı kuyruğa geri alır.</summary>
    public void Requeue(DateTime utcNow)
    {
        Status = WebhookDeliveryStatus.Pending;
        Attempts = 0;
        NextAttemptAt = utcNow;
        Error = null;
    }

    public bool IsDue(DateTime utcNow) =>
        Status == WebhookDeliveryStatus.Pending &&
        Attempts < MaxAttempts &&
        NextAttemptAt <= utcNow;

    /// <summary>
    /// Üstel geri çekilme: 1 dk, 5 dk, 30 dk, 2 sa. Alıcı sistem çökmüşse saniyede bir
    /// denemek onu daha da zorlar; toplam pencere ~2,5 saat, çoğu kesinti bu sürede biter.
    /// </summary>
    public static TimeSpan BackoffFor(int attempt) => attempt switch
    {
        <= 1 => TimeSpan.FromMinutes(1),
        2 => TimeSpan.FromMinutes(5),
        3 => TimeSpan.FromMinutes(30),
        _ => TimeSpan.FromHours(2),
    };

    private static string? Truncate(string? value, int max) =>
        value is null ? null : value.Length <= max ? value : value[..max];
}
