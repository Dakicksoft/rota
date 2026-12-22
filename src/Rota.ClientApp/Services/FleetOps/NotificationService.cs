using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Bildirim merkezi (Adım 8) ────────────────────────────────────────────────
// Olay, kanal ve durum sunucudaki enum adlarıyla string olarak taşınır.
public sealed record NotificationDto(
    Guid Id, string PublicId, string Event, string Channel, string Status,
    string Recipient, string? Subject, string Body, Guid? SourceId, string? SourceType,
    int Attempts, DateTime? SentAt, DateTime? ReadAt, string? Error, DateTime? Created);

public sealed record NotificationTemplateDto(
    Guid Id, string PublicId, string Event, string Channel, string? Subject, string Body, bool IsActive);

public sealed record NotificationPreferenceDto(
    string Event, bool EmailEnabled, bool SmsEnabled, bool PushEnabled, bool InAppEnabled, bool IsDefault);

public sealed record NotificationResultDto(int Sent, int Skipped, int Failed, List<string> Notes);

public sealed class NotificationApiService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    /// <summary>Bildirimleri sayfa sayfa getirir.</summary>
    /// <param name="mine">
    /// Yalnızca oturumdaki kullanıcıya adreslenmiş bildirimler. Hangi kullanıcı olduğu
    /// sunucuda oturumdan çözülür; istemci bir kimlik göndermez.
    /// </param>
    public async Task<PagedResult<NotificationDto>?> GetAsync(
        int page = 1, int pageSize = 20, string? channel = null, string? status = null,
        bool unreadOnly = false, bool mine = false, CancellationToken ct = default)
    {
        var url = $"/int/v1/notifications?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(channel) ? "" : $"&channel={channel}")
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={status}")
                  + (unreadOnly ? "&unreadOnly=true" : "")
                  + (mine ? "&mine=true" : "");
        return await Http.GetFromJsonAsync<PagedResult<NotificationDto>>(url, ct);
    }

    public async Task<bool> MarkReadAsync(Guid id, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/notifications/{id}/read", null, ct)).IsSuccessStatusCode;

    public async Task<NotificationResultDto?> RetryFailedAsync(int limit = 50, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/notifications/retry?limit={limit}", null, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<NotificationResultDto>(ct)
            : null;
    }

    public async Task<NotificationResultDto?> NotifyOrderAsync(
        Guid orderId, string notificationEvent, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            $"/int/v1/orders/{orderId}/notify", new { @event = notificationEvent }, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<NotificationResultDto>(ct)
            : null;
    }

    // ── Şablonlar ────────────────────────────────────────────────────────────
    public async Task<List<NotificationTemplateDto>?> GetTemplatesAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<NotificationTemplateDto>>("/int/v1/notifications/templates", ct);

    public async Task<bool> UpsertTemplateAsync(
        string notificationEvent, string channel, string body, string? subject = null,
        CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync("/int/v1/notifications/templates",
            new { @event = notificationEvent, channel, body, subject }, ct)).IsSuccessStatusCode;

    // ── Tercihler ────────────────────────────────────────────────────────────
    public async Task<List<NotificationPreferenceDto>?> GetPreferencesAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<NotificationPreferenceDto>>("/int/v1/notifications/preferences", ct);

    public async Task<bool> UpdatePreferenceAsync(
        string notificationEvent, bool emailEnabled, bool smsEnabled, bool pushEnabled, bool inAppEnabled,
        CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync("/int/v1/notifications/preferences",
            new { @event = notificationEvent, emailEnabled, smsEnabled, pushEnabled, inAppEnabled }, ct))
            .IsSuccessStatusCode;
}
