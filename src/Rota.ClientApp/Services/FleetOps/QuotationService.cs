using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Kurumsal fiyat teklifi ───────────────────────────────────────────────────

public sealed record QuotationDto(
    Guid Id, string Number, int Revision, Guid CustomerId, string CustomerName, string Title,
    string Status, string StatusLabel, DateOnly IssueDate, DateOnly ValidUntil,
    long Subtotal, long TaxTotal, long Total, string Currency,
    string LossReason, string LossReasonLabel, string? LossNote,
    DateTime? SentAt, DateTime? RespondedAt, bool IsEditable);

public sealed record QuotationStatsDto(
    int Total, int Open, int Accepted, int Rejected, int Expired,
    long AcceptedValue, long OpenValue, decimal WinRate,
    List<LossReasonDto> LossReasons);

public sealed record LossReasonDto(string Reason, int Count);

public sealed class QuotationClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/quotations";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<QuotationDto>?> ListAsync(
        string? status = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<QuotationDto>>(
            $"{Root}/" + (string.IsNullOrWhiteSpace(status) ? "" : $"?status={status}"), ct);

    public async Task<QuotationStatsDto?> StatsAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<QuotationStatsDto>($"{Root}/stats", ct);

    public Task<string?> SendAsync(Guid id, CancellationToken ct = default) =>
        PostAsync($"{Root}/{id}/send", null, ct);

    public Task<string?> AcceptAsync(Guid id, CancellationToken ct = default) =>
        PostAsync($"{Root}/{id}/accept", null, ct);

    public Task<string?> RejectAsync(
        Guid id, string reason, string? note = null, CancellationToken ct = default) =>
        PostAsync($"{Root}/{id}/reject", new { reason, note }, ct);

    public Task<string?> WithdrawAsync(Guid id, string? reason = null, CancellationToken ct = default) =>
        PostAsync($"{Root}/{id}/withdraw", new { reason }, ct);

    private async Task<string?> PostAsync(string url, object? body, CancellationToken ct)
    {
        var response = body is null
            ? await Http.PostAsync(url, null, ct)
            : await Http.PostAsJsonAsync(url, body, ct);

        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}
