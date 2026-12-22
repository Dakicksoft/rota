using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── U-ETDS eşya bildirimi ────────────────────────────────────────────────────

public sealed record UetdsNotificationDto(
    Guid Id, string PublicId, Guid ManifestId, string? ManifestNumber,
    string Status, string StatusLabel, long? SeferReferansNo, string? TakipNo,
    string? PlateNumber, string? TrailerPlate, string? DriverName,
    int LoadCount, decimal TotalWeightKg,
    DateTime? DepartureAt, DateTime? SentAt, DateTime? ConfirmedAt,
    int Attempts, DateTime? NextAttemptAt, string? Error,
    List<string> Missing, bool IsLate);

public sealed record UetdsBoardDto(
    int Total, int Pending, int Confirmed, int Failed, int Late,
    List<UetdsNotificationDto> Notifications);

public sealed record UetdsRunDto(int Processed, int Sent, int Confirmed, int Failed);

public sealed record UetdsQueueError(string? Error, List<string>? Missing);

public sealed class UetdsClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/uetds";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<UetdsBoardDto?> GetBoardAsync(string? status = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<UetdsBoardDto>(
            $"{Root}/" + (string.IsNullOrWhiteSpace(status) ? "" : $"?status={status}"), ct);

    public async Task<UetdsNotificationDto?> GetForManifestAsync(
        Guid manifestId, CancellationToken ct = default)
    {
        var response = await Http.GetAsync($"{Root}/manifests/{manifestId}", ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<UetdsNotificationDto>(ct)
            : null;
    }

    public async Task<UetdsQueueError?> QueueAsync(Guid manifestId, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"{Root}/manifests/{manifestId}/queue", null, ct);
        if (response.IsSuccessStatusCode) return null;

        return await response.Content.ReadFromJsonAsync<UetdsQueueError>(ct)
               ?? new UetdsQueueError("Bildirim kuyruğa alınamadı.", null);
    }

    public async Task<string?> RequeueAsync(Guid notificationId, CancellationToken ct = default) =>
        await ErrorOrNullAsync(await Http.PostAsync($"{Root}/{notificationId}/requeue", null, ct), ct);

    public async Task<string?> CancelAsync(
        Guid manifestId, string? reason, CancellationToken ct = default) =>
        await ErrorOrNullAsync(
            await Http.PostAsJsonAsync($"{Root}/manifests/{manifestId}/cancel", new { reason }, ct), ct);

    public async Task<UetdsRunDto?> ProcessAsync(CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"{Root}/process", null, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<UetdsRunDto>(ct)
            : null;
    }

    private static async Task<string?> ErrorOrNullAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}
