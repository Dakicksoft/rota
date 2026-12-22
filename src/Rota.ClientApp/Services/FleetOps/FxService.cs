using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Döviz kuru ve kur farkı ──────────────────────────────────────────────────
public sealed record ExchangeRateDto(
    Guid Id, string Currency, DateOnly RateDate, int Unit,
    decimal? ForexBuying, decimal? ForexSelling, decimal? BanknoteBuying, decimal? BanknoteSelling,
    string Source, string? BulletinNo);

public sealed record RevaluationLineDto(
    Guid DocumentId, string DocumentType, string DocumentNo, string PartyName,
    string Currency, long OpenAmount, decimal BookedRate, decimal ValuationRate,
    long DifferenceBase, bool IsGain);

public sealed record RevaluationDto(
    DateOnly AsOf, List<RevaluationLineDto> Lines, long TotalGain, long TotalLoss,
    long Net, int Posted, List<string> Skipped);

public sealed record RateSyncResultDto(
    bool Success, DateOnly? RateDate, int Imported, int Updated, string? Error);

public sealed class FxClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/ledger/fx";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<ExchangeRateDto>?> GetRatesAsync(
        DateOnly? from = null, DateOnly? to = null, string? currency = null,
        CancellationToken ct = default)
    {
        var url = $"{Root}/rates?"
                  + (from is { } f ? $"from={f:yyyy-MM-dd}&" : "")
                  + (to is { } t ? $"to={t:yyyy-MM-dd}&" : "")
                  + (string.IsNullOrWhiteSpace(currency) ? "" : $"currency={currency}");

        return await Http.GetFromJsonAsync<List<ExchangeRateDto>>(url, ct);
    }

    public async Task<RateSyncResultDto?> SyncAsync(DateOnly? date = null, CancellationToken ct = default)
    {
        var url = $"{Root}/rates/sync" + (date is { } d ? $"?date={d:yyyy-MM-dd}" : "");
        var response = await Http.PostAsync(url, null, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<RateSyncResultDto>(ct)
            : new RateSyncResultDto(false, null, 0, 0, await ErrorAsync(response, ct));
    }

    public async Task<bool> UpsertRateAsync(
        string currency, DateOnly date, decimal forexBuying, decimal? forexSelling,
        int unit = 1, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/rates", new
        {
            currency, date, forexBuying, forexSelling,
            banknoteBuying = (decimal?)null, banknoteSelling = (decimal?)null, unit,
        }, ct)).IsSuccessStatusCode;

    public async Task<RevaluationDto?> PreviewRevaluationAsync(
        DateOnly? asOf = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<RevaluationDto>(
            $"{Root}/revaluation" + (asOf is { } d ? $"?asOf={d:yyyy-MM-dd}" : ""), ct);

    public async Task<RevaluationDto?> PostRevaluationAsync(
        DateOnly? asOf = null, CancellationToken ct = default)
    {
        var url = $"{Root}/revaluation" + (asOf is { } d ? $"?asOf={d:yyyy-MM-dd}" : "");
        var response = await Http.PostAsync(url, null, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<RevaluationDto>(ct)
            : null;
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}
