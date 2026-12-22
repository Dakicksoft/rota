using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;

namespace Rota.Infrastructure.Notifications;

/// <summary>SMS sağlayıcı ayarları (<c>Sms</c> yapılandırma bölümü).</summary>
public sealed class SmsSettings
{
    public const string Key = "Sms";

    /// <summary>Gönderim kapalıysa hiçbir istek çıkmaz (geliştirme varsayılanı).</summary>
    public bool Enabled { get; set; }

    /// <summary>Sağlayıcı: <c>netgsm</c> (varsayılan) ya da <c>iletimerkezi</c>.</summary>
    public string Provider { get; set; } = "netgsm";

    /// <summary>Netgsm abone numarası ya da İletiMerkezi anahtarı.</summary>
    public string? Username { get; set; }

    public string? Password { get; set; }

    /// <summary>Onaylı mesaj başlığı — gönderici olarak görünür.</summary>
    public string? Header { get; set; }

    public string BaseUrl { get; set; } = "https://api.netgsm.com.tr";
}

/// <summary>
/// Netgsm SMS gönderimi (TR'nin yaygın sağlayıcılarından).
///
/// <para><b>Durum:</b> istek biçimi Netgsm REST v2 sözleşmesine göre yazıldı ama <b>canlı
/// hesap olmadan uçtan uca doğrulanmadı</b> — e-Fatura entegratörüyle aynı durum.
/// <c>Sms:Enabled=false</c> iken dışarı istek gitmez ve gönderim atlanır, böylece
/// geliştirmede kredi harcanmaz.</para>
///
/// <para>Numara normalizasyonu servis dışında (<see cref="ISmsService.NormalizePhone"/>)
/// yapılır; sağlayıcıya her zaman 10 haneli TR cep numarası gider.</para>
/// </summary>
public sealed class NetgsmSmsService(
    HttpClient httpClient,
    IOptions<SmsSettings> options,
    ILogger<NetgsmSmsService> logger) : ISmsService
{
    private readonly SmsSettings _settings = options.Value;

    public bool IsConfigured =>
        _settings.Enabled
        && !string.IsNullOrWhiteSpace(_settings.Username)
        && !string.IsNullOrWhiteSpace(_settings.Header);

    public async Task<SmsResult> SendAsync(string phoneNumber, string message, CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            logger.LogInformation("SMS gönderimi kapalı; {Phone} numarasına mesaj atlandı.", Mask(phoneNumber));
            return SmsResult.Permanent("SMS sağlayıcısı yapılandırılmamış.");
        }

        if (ISmsService.NormalizePhone(phoneNumber) is not { } normalized)
            return SmsResult.Permanent("Geçersiz telefon numarası.");

        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                msgheader = _settings.Header,
                messages = new[] { new { msg = message, no = normalized } },
                encoding = "TR",
            });

            using var request = new HttpRequestMessage(
                HttpMethod.Post, _settings.BaseUrl.TrimEnd('/') + "/sms/rest/v2/send")
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json"),
            };

            request.Headers.TryAddWithoutValidation("Authorization",
                "Basic " + Convert.ToBase64String(
                    Encoding.UTF8.GetBytes($"{_settings.Username}:{_settings.Password}")));

            using var response = await httpClient.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                // 4xx sağlayıcının isteği reddetmesi (yetki, bakiye, numara) — tekrar denemek
                // aynı sonucu verir. 5xx geçici sayılır.
                var permanent = (int)response.StatusCode is >= 400 and < 500;
                var error = $"Netgsm hatası ({(int)response.StatusCode}).";

                logger.LogWarning("SMS gönderimi başarısız: {Status} {Body}", response.StatusCode, body);
                return permanent ? SmsResult.Permanent(error) : SmsResult.Transient(error);
            }

            return new SmsResult(true, ExtractMessageId(body));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(ex, "SMS sağlayıcısına ulaşılamadı");
            return SmsResult.Transient("SMS sağlayıcısına ulaşılamadı.");
        }
    }

    /// <summary>Yanıttan mesaj kimliğini çıkarır; biçim tanınmazsa null (gönderim yine başarılıdır).</summary>
    private static string? ExtractMessageId(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("jobid", out var jobId)
                ? jobId.ToString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Log'da numarayı maskeler — kişisel veri gereksiz yere yazılmasın.</summary>
    private static string Mask(string phone) =>
        phone.Length <= 4 ? "***" : string.Concat("***", phone.AsSpan(phone.Length - 4));
}
