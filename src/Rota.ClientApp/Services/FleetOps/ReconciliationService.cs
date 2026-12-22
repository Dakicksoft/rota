using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Mutabakat ve Ba/Bs ───────────────────────────────────────────────────────
public sealed record ReconciliationDto(
    Guid Id, string Number, string Kind, string KindLabel, Guid PartyId, string PartyType,
    string PartyName, string? PartyTaxNumber, string? PartyEmail, int Year, int Month,
    long OurAmount, long? TheirAmount, long? Difference, string Status, string StatusLabel,
    DateTime? SentAt, DateTime? RespondedAt, DateTime ExpiresAt, string? ResponseNote, string Token);

public sealed record BaBsLineDto(string TaxNumber, string PartyName, int DocumentCount, long TotalAmount);

public sealed record BaBsSectionDto(
    string Kind, string KindLabel, int Year, int Month, long Threshold,
    List<BaBsLineDto> Lines, long Total, int DocumentCount,
    int BelowThreshold, int Excluded, List<string> MissingTaxNumber);

public sealed record BaBsReportDto(BaBsSectionDto Purchases, BaBsSectionDto Sales, DateOnly DueDate);

public sealed class ReconciliationClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/ledger/reconciliation";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<ReconciliationDto>?> GetAsync(
        string? status = null, int? year = null, int? month = null, CancellationToken ct = default)
    {
        var url = $"{Root}/?"
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"status={status}&")
                  + (year is { } y ? $"year={y}&" : "")
                  + (month is { } m ? $"month={m}" : "");

        return await Http.GetFromJsonAsync<List<ReconciliationDto>>(url, ct);
    }

    public async Task<List<ReconciliationDto>?> GenerateAsync(
        string kind, int year, int month, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"{Root}/generate",
            new { kind, year, month }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<List<ReconciliationDto>>(ct)
            : null;
    }

    public async Task<string?> SendAsync(Guid requestId, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"{Root}/{requestId}/send", null, ct);
        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }

    public async Task<BaBsReportDto?> GetBaBsAsync(
        int? year = null, int? month = null, bool excludeElectronic = true,
        CancellationToken ct = default)
    {
        var url = "/int/v1/ledger/babs/?"
                  + (year is { } y ? $"year={y}&" : "")
                  + (month is { } m ? $"month={m}&" : "")
                  + $"excludeElectronic={excludeElectronic.ToString().ToLowerInvariant()}";

        return await Http.GetFromJsonAsync<BaBsReportDto>(url, ct);
    }
}
