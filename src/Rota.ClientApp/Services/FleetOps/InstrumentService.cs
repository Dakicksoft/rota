using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Çek ve senet portföyü ────────────────────────────────────────────────────
// Tür, yön ve durum sunucudaki enum adlarıyla string olarak taşınır.
public sealed record InstrumentDto(
    Guid Id, string PublicId, string Kind, string KindLabel, string Direction, string DirectionLabel,
    string Status, string StatusLabel, string SerialNumber, long Amount, string Currency,
    DateOnly IssueDate, DateOnly DueDate, int DaysToDue, bool IsOverdue,
    string DrawerName, string? BankName, string? BankBranch,
    Guid? PartyId, string? PartyName, string? CollectionBank,
    DateTime? CollectedAt, DateTime? BouncedAt, string? BounceReason, string? Notes);

public sealed record MaturityBucketDto(string Label, int Count, long Amount);

public sealed record InstrumentPortfolioDto(
    long InPortfolio, long AtBank, long OverdueAmount, int OverdueCount,
    long CollectedThisMonth, long BouncedOpen, long IssuedOpen,
    List<MaturityBucketDto> Maturities);

public sealed class InstrumentClientService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<InstrumentDto>?> GetAsync(
        string? direction = null, string? status = null, bool openOnly = false,
        int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        var url = $"/int/v1/ledger/instruments?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(direction) ? "" : $"&direction={direction}")
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={status}")
                  + (openOnly ? "&openOnly=true" : "");

        return await Http.GetFromJsonAsync<PagedResult<InstrumentDto>>(url, ct);
    }

    public async Task<InstrumentPortfolioDto?> GetPortfolioAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<InstrumentPortfolioDto>("/int/v1/ledger/instruments/portfolio", ct);

    public async Task<bool> RegisterAsync(
        string kind, string direction, string serialNumber, long amount,
        DateOnly issueDate, DateOnly dueDate, string drawerName,
        string? bankName, Guid? partyId, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync("/int/v1/ledger/instruments", new
        {
            kind, direction, serialNumber, amount, issueDate, dueDate, drawerName,
            partyId, partyType = partyId is null ? null : "contact",
            bankName, bankBranch = (string?)null, drawerTaxNumber = (string?)null,
            currency = "TRY", notes = (string?)null,
        }, ct)).IsSuccessStatusCode;

    /// <summary>İşlem: collection | collect | bounce | endorse | return | pay</summary>
    public async Task<string?> ActAsync(
        Guid id, string action, string? bank = null, string? reason = null,
        Guid? vendorId = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/ledger/instruments/{id}/{action}",
            new { bank, reason, vendorId, cashAccountCode = (string?)null }, ct);

        if (response.IsSuccessStatusCode) return null;

        // Sunucu geçişi reddettiyse gerekçesini gösterelim: "yapılamadı" yetmez.
        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}
