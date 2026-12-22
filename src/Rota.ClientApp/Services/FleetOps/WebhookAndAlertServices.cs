using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Webhook (Adım 9) ─────────────────────────────────────────────────────────
public sealed record WebhookEndpointDto(
    Guid Id, string PublicId, string Url, string Events, string? Description,
    bool IsActive, string MaskedSecret, int ConsecutiveFailures,
    DateTime? LastSuccessAt, DateTime? LastFailureAt, string? DisabledReason, DateTime? Created);

public sealed record WebhookDeliveryDto(
    Guid Id, string PublicId, Guid EndpointId, string Event, string Status,
    int Attempts, int? ResponseStatusCode, string? Error, int? DurationMs,
    DateTime? NextAttemptAt, DateTime? DeliveredAt, DateTime? Created);

public sealed record WebhookDeliveryDetailDto(
    WebhookDeliveryDto Delivery, string Payload, string? ResponseBody);

public sealed record CreateWebhookEndpointResultDto(Guid Id, string PublicId, string Secret);

public sealed record WebhookPublishResultDto(int Queued, int Delivered, int Failed);

public sealed class WebhookService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<string>?> GetEventCatalogAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<string>>("/int/v1/webhooks/events", ct);

    public async Task<List<WebhookEndpointDto>?> GetEndpointsAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<WebhookEndpointDto>>("/int/v1/webhooks/endpoints", ct);

    /// <summary>İmza sırrı yalnızca bu yanıtta açık döner; sonrasında maskelenir.</summary>
    public async Task<CreateWebhookEndpointResultDto?> CreateEndpointAsync(
        string url, string? events, string? description, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            "/int/v1/webhooks/endpoints", new { url, events, description }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<CreateWebhookEndpointResultDto>(ct)
            : null;
    }

    public async Task<bool> UpdateEndpointAsync(
        Guid id, string url, string? events, string? description, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/webhooks/endpoints/{id}",
            new { url, events, description }, ct)).IsSuccessStatusCode;

    public async Task<bool> SetActiveAsync(Guid id, bool active, CancellationToken ct = default) =>
        (await Http.PutAsync(
            $"/int/v1/webhooks/endpoints/{id}/active?active={(active ? "true" : "false")}", null, ct))
            .IsSuccessStatusCode;

    public async Task<string?> RotateSecretAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/webhooks/endpoints/{id}/rotate-secret", null, ct);
        if (!response.IsSuccessStatusCode) return null;

        var payload = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return payload?.GetValueOrDefault("secret");
    }

    public async Task<WebhookPublishResultDto?> PingAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/webhooks/endpoints/{id}/ping", null, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<WebhookPublishResultDto>(ct)
            : null;
    }

    public async Task<bool> DeleteEndpointAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/webhooks/endpoints/{id}", ct)).IsSuccessStatusCode;

    public async Task<PagedResult<WebhookDeliveryDto>?> GetDeliveriesAsync(
        Guid? endpointId = null, string? status = null, int page = 1, int pageSize = 25,
        CancellationToken ct = default)
    {
        var url = $"/int/v1/webhooks/deliveries?page={page}&pageSize={pageSize}"
                  + (endpointId is null ? "" : $"&endpointId={endpointId}")
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={status}");

        return await Http.GetFromJsonAsync<PagedResult<WebhookDeliveryDto>>(url, ct);
    }

    public async Task<WebhookDeliveryDetailDto?> GetDeliveryAsync(Guid id, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<WebhookDeliveryDetailDto>($"/int/v1/webhooks/deliveries/{id}", ct);

    public async Task<bool> RedeliverAsync(Guid id, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/webhooks/deliveries/{id}/redeliver", null, ct)).IsSuccessStatusCode;

    public async Task<WebhookPublishResultDto?> RetryDueAsync(int limit = 100, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/webhooks/deliveries/retry?limit={limit}", null, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<WebhookPublishResultDto>(ct)
            : null;
    }
}

// ── Uyarı motoru (Adım 9) ────────────────────────────────────────────────────
public sealed record AlertRuleDto(
    Guid Id, string PublicId, string Type, string Name, string Severity, bool IsActive,
    int ThresholdMinutes, int CooldownMinutes, bool NotifyEnabled, bool WebhookEnabled,
    DateTime? LastEvaluatedAt, int OpenIncidents);

public sealed record AlertIncidentDto(
    Guid Id, string PublicId, Guid RuleId, string Type, string Severity, string Status,
    Guid? SubjectId, string? SubjectType, string? SubjectLabel, string Message,
    int? OverdueMinutes, DateTime TriggeredAt, DateTime? AcknowledgedAt, DateTime? ResolvedAt);

public sealed record AlertSummaryDto(int Open, int Acknowledged, int Critical, int Warning, int Info);

public sealed record AlertEvaluationResultDto(
    int RulesEvaluated, int IncidentsCreated, int Suppressed, int AutoResolved, List<string> Notes);

public sealed class AlertService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<AlertIncidentDto>?> GetIncidentsAsync(
        string? status = null, string? type = null, string? severity = null,
        int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        var url = $"/int/v1/alerts?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={status}")
                  + (string.IsNullOrWhiteSpace(type) ? "" : $"&type={type}")
                  + (string.IsNullOrWhiteSpace(severity) ? "" : $"&severity={severity}");

        return await Http.GetFromJsonAsync<PagedResult<AlertIncidentDto>>(url, ct);
    }

    public async Task<AlertSummaryDto?> GetSummaryAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<AlertSummaryDto>("/int/v1/alerts/summary", ct);

    public async Task<bool> AcknowledgeAsync(Guid id, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/alerts/{id}/acknowledge", null, ct)).IsSuccessStatusCode;

    public async Task<bool> ResolveAsync(Guid id, string? note = null, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"/int/v1/alerts/{id}/resolve", new { note }, ct)).IsSuccessStatusCode;

    public async Task<AlertEvaluationResultDto?> EvaluateAsync(CancellationToken ct = default)
    {
        var response = await Http.PostAsync("/int/v1/alerts/evaluate", null, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<AlertEvaluationResultDto>(ct)
            : null;
    }

    public async Task<List<AlertRuleDto>?> GetRulesAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<AlertRuleDto>>("/int/v1/alerts/rules", ct);

    public async Task<bool> UpsertRuleAsync(
        string type, string name, int thresholdMinutes, string severity, int cooldownMinutes,
        bool notifyEnabled, bool webhookEnabled, bool isActive, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync("/int/v1/alerts/rules", new
        {
            type, name, thresholdMinutes, severity, cooldownMinutes,
            notifyEnabled, webhookEnabled, isActive,
        }, ct)).IsSuccessStatusCode;

    public async Task<int> EnsureDefaultRulesAsync(CancellationToken ct = default)
    {
        var response = await Http.PostAsync("/int/v1/alerts/rules/defaults", null, ct);
        if (!response.IsSuccessStatusCode) return 0;

        var payload = await response.Content.ReadFromJsonAsync<Dictionary<string, int>>(ct);
        return payload?.GetValueOrDefault("added") ?? 0;
    }
}
