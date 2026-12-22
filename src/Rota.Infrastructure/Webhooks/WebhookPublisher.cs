using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Infrastructure.Webhooks;

/// <summary>
/// Webhook gönderimi: imzalar, gönderir, sonucu kaydeder, gerekirse kuyruğa alır.
/// </summary>
public sealed class WebhookPublisher(
    IApplicationDbContext db,
    HttpClient http,
    IDateTime dateTime,
    ILogger<WebhookPublisher> logger) : IWebhookPublisher
{
    private static readonly JsonSerializerOptions PayloadOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<WebhookPublishResult> PublishAsync(
        Guid companyId, string eventName, object payload, CancellationToken ct = default)
    {
        var endpoints = await db.WebhookEndpoints
            .Where(e => e.CompanyId == companyId && e.IsActive)
            .ToListAsync(ct);

        // Desen eşleşmesi bellekte: "order.*" gibi joker desenler SQL'e çevrilemez.
        var targets = endpoints.Where(e => e.Subscribes(eventName)).ToList();
        if (targets.Count == 0) return WebhookPublishResult.None;

        var body = Serialize(eventName, payload);
        int delivered = 0, failed = 0;

        foreach (var endpoint in targets)
        {
            var delivery = WebhookDelivery.Create(endpoint.Id, eventName, body, dateTime.Now);
            delivery.CompanyId = companyId;
            db.WebhookDeliveries.Add(delivery);

            if (await SendAsync(endpoint, delivery, ct)) delivered++;
            else failed++;
        }

        await db.SaveChangesAsync(ct);
        return new WebhookPublishResult(targets.Count, delivered, failed);
    }

    public async Task<WebhookPublishResult> RetryDueAsync(int limit = 100, CancellationToken ct = default)
    {
        var now = dateTime.Now;

        var due = await db.WebhookDeliveries
            .Where(d => d.Status == WebhookDeliveryStatus.Pending
                        && d.Attempts < WebhookDelivery.MaxAttempts
                        && d.NextAttemptAt != null && d.NextAttemptAt <= now)
            .OrderBy(d => d.NextAttemptAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(ct);

        if (due.Count == 0) return WebhookPublishResult.None;

        var endpointIds = due.Select(d => d.EndpointId).Distinct().ToList();
        var endpoints = await db.WebhookEndpoints
            .Where(e => endpointIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, ct);

        int delivered = 0, failed = 0;

        foreach (var delivery in due)
        {
            if (!endpoints.TryGetValue(delivery.EndpointId, out var endpoint))
            {
                // Uç silinmiş: kuyrukta sonsuza kadar dönmesin.
                delivery.MarkFailed("Webhook ucu silinmiş.", now, permanent: true);
                failed++;
                continue;
            }

            if (!endpoint.IsActive)
            {
                delivery.MarkFailed("Webhook ucu kapalı.", now, permanent: true);
                failed++;
                continue;
            }

            if (await SendAsync(endpoint, delivery, ct)) delivered++;
            else failed++;
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "Webhook yeniden deneme: {Delivered} başarılı, {Failed} başarısız", delivered, failed);

        return new WebhookPublishResult(due.Count, delivered, failed);
    }

    public async Task<WebhookPublishResult> PingAsync(Guid endpointId, CancellationToken ct = default)
    {
        var endpoint = await db.WebhookEndpoints.FirstOrDefaultAsync(e => e.Id == endpointId, ct);
        if (endpoint is null) return WebhookPublishResult.None;

        var body = Serialize(WebhookEvents.Ping, new { endpoint = endpoint.PublicId, message = "Rota bağlantı denemesi" });

        var delivery = WebhookDelivery.Create(endpoint.Id, WebhookEvents.Ping, body, dateTime.Now);
        delivery.CompanyId = endpoint.CompanyId;
        db.WebhookDeliveries.Add(delivery);

        var ok = await SendAsync(endpoint, delivery, ct);
        await db.SaveChangesAsync(ct);

        return new WebhookPublishResult(1, ok ? 1 : 0, ok ? 0 : 1);
    }

    // ── Gönderim ────────────────────────────────────────────────────────────────

    private async Task<bool> SendAsync(
        WebhookEndpoint endpoint, WebhookDelivery delivery, CancellationToken ct)
    {
        var now = dateTime.Now;
        var timestamp = new DateTimeOffset(now, TimeSpan.Zero).ToUnixTimeSeconds();
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint.Url)
            {
                Content = new StringContent(delivery.Payload, Encoding.UTF8, "application/json"),
            };

            request.Headers.TryAddWithoutValidation(
                WebhookSignature.HeaderName,
                WebhookSignature.BuildHeader(endpoint.Secret, timestamp, delivery.Payload));

            request.Headers.TryAddWithoutValidation("X-Rota-Event", delivery.Event);
            request.Headers.TryAddWithoutValidation("X-Rota-Delivery", delivery.PublicId);

            using var response = await http.SendAsync(request, ct);
            stopwatch.Stop();

            var elapsed = (int)stopwatch.ElapsedMilliseconds;
            var status = (int)response.StatusCode;

            if (response.IsSuccessStatusCode)
            {
                delivery.MarkDelivered(status, elapsed, now);
                endpoint.RecordSuccess(now);
                return true;
            }

            var responseBody = await ReadBodyAsync(response, ct);

            // 4xx alıcının kalıcı reddi (yanlış adres, kapalı kimlik) — tekrar denemek
            // yalnızca gecikmeyi uzatır. 429 istisna: "şimdi değil" demektir, sonra dene.
            var permanent = status is >= 400 and < 500 && status != (int)HttpStatusCode.TooManyRequests;

            delivery.MarkFailed(
                $"HTTP {status}", now, status, responseBody, permanent, elapsed);
            endpoint.RecordFailure(now);

            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            stopwatch.Stop();

            // Ağ hatası ve zaman aşımı geçicidir: alıcı sistem birazdan dönebilir.
            delivery.MarkFailed(ex.Message, now, durationMs: (int)stopwatch.ElapsedMilliseconds);
            endpoint.RecordFailure(now);

            logger.LogWarning(ex, "Webhook gönderilemedi ({Endpoint})", endpoint.PublicId);
            return false;
        }
    }

    private static async Task<string?> ReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            return body.Length > 1000 ? body[..1000] : body;
        }
        catch
        {
            // Yanıt gövdesi okunamazsa gönderim sonucu yine de kaydedilmeli.
            return null;
        }
    }

    /// <summary>
    /// Zarf her olayda aynı: alıcı <c>event</c> alanına bakıp <c>data</c>'yı kendi tipine
    /// çözer. <c>id</c> tekrarlanan gönderimleri ayırt etmeye yarar (idempotency).
    /// </summary>
    private string Serialize(string eventName, object payload) =>
        JsonSerializer.Serialize(new
        {
            id = PublicIdGenerator.New("evt"),
            @event = eventName,
            created_at = dateTime.Now,
            data = payload,
        }, PayloadOptions);
}
