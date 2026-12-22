using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Muhasebe dönemi ve yıl sonu kapanışı ─────────────────────────────────────

public sealed record PeriodDto(
    int Year, int Month, string MonthName, string Status, string StatusLabel,
    bool AcceptsEntries, DateTimeOffset? ClosedAt, string? ClosedBy,
    DateTimeOffset? LockedAt, int ReopenCount, string? ReopenReason, string? Notes,
    int EntryCount, long Turnover);

public sealed record PeriodYearDto(
    int Year, bool Closed, bool Transferred, long NetProfit, long NetLoss,
    List<PeriodDto> Periods);

public sealed record ClosingLineDto(
    string DebitAccountCode, string CreditAccountCode, long Amount, string Description);

public sealed record YearEndCloseDto(
    int Year, bool Posted, long GrossProfit, long TaxProvision, long NetProfit,
    List<ClosingLineDto> Lines, string? Error);

public sealed class AccountingPeriodClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/ledger/periods";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PeriodYearDto?> GetYearAsync(int year, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PeriodYearDto>($"{Root}/?year={year}", ct);

    public async Task<string?> CloseAsync(
        int year, int month, bool hardLock, string? notes = null, CancellationToken ct = default) =>
        await SendAsync(Http.PostAsJsonAsync($"{Root}/close",
            new { year, month, hardLock, notes }, ct), ct);

    public async Task<string?> ReopenAsync(
        int year, int month, string reason, CancellationToken ct = default) =>
        await SendAsync(Http.PostAsJsonAsync($"{Root}/reopen",
            new { year, month, reason }, ct), ct);

    public async Task<YearEndCloseDto?> PreviewYearEndAsync(
        int year, long taxProvision, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<YearEndCloseDto>(
            $"{Root}/{year}/year-end?taxProvision={taxProvision}", ct);

    public async Task<YearEndCloseDto?> PostYearEndAsync(
        int year, long taxProvision, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"{Root}/{year}/year-end", new { taxProvision }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<YearEndCloseDto>(ct)
            : new YearEndCloseDto(year, false, 0, 0, 0, [], await ErrorAsync(response, ct));
    }

    public async Task<string?> TransferAsync(int year, CancellationToken ct = default) =>
        await SendAsync(Http.PostAsync($"{Root}/{year}/transfer", null, ct), ct);

    /// <summary>Başarıda <c>null</c>, hatada sunucunun gerekçesi.</summary>
    private static async Task<string?> SendAsync(Task<HttpResponseMessage> call, CancellationToken ct)
    {
        var response = await call;
        return response.IsSuccessStatusCode ? null : await ErrorAsync(response, ct);
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}
