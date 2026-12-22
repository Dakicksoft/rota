using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Sözleşmeler ──────────────────────────────────────────────────────────────
public sealed record ContractTermDto(string Type, string Label, long Value, bool IsMonetary);

public sealed record ContractDto(
    Guid Id, string PublicId, string Number, string Title, string Kind, string KindLabel,
    Guid PartyId, string PartyName, DateOnly StartsOn, DateOnly? EndsOn, int? DaysToExpiry,
    bool AutoRenews, int RenewalMonths, string Status, string StatusLabel, bool IsEffective,
    Guid? FreightTariffId, string? TariffName, string Currency, DateTime? SignedAt,
    string? TerminationReason, string? Notes, Guid? FileId, List<ContractTermDto> Terms);

public sealed record ContractAlertDto(
    Guid ContractId, string Number, string Title, string PartyName, string Kind,
    DateOnly? EndsOn, int? DaysToExpiry, bool AutoRenews, DateOnly? NoticeDeadline,
    bool NoticeDeadlinePassed);

public sealed record ContractOverviewDto(
    int ActiveCount, int ExpiringCount, int NoticeDuePastCount, int DraftCount,
    List<ContractAlertDto> Alerts);

public sealed class ContractClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/contracts";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<ContractDto>?> GetAsync(
        string? kind = null, string? status = null, CancellationToken ct = default)
    {
        var url = $"{Root}/?"
                  + (string.IsNullOrWhiteSpace(kind) ? "" : $"kind={kind}&")
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"status={status}");

        return await Http.GetFromJsonAsync<List<ContractDto>>(url, ct);
    }

    public async Task<ContractOverviewDto?> GetOverviewAsync(
        int withinDays = 60, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<ContractOverviewDto>(
            $"{Root}/overview?withinDays={withinDays}", ct);

    /// <summary>İşlem: activate | renew | terminate</summary>
    public async Task<string?> ActAsync(
        Guid contractId, string action, string? reason = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"{Root}/{contractId}/{action}", new { reason }, ct);
        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}
