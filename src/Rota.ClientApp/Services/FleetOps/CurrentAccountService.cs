using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Cari hesap ───────────────────────────────────────────────────────────────
// Taraf tipi sunucudaki enum adıyla string olarak taşınır.
/// <summary>Cari hesap ekstresinin bir satırı.</summary>
/// <param name="Debit">Yerel para biriminde; yabancı para belgesi çevrilmiş gelir.</param>
public sealed record StatementLineDto(
    DateOnly Date, string Kind, string KindLabel, string DocumentNo, string Description,
    long Debit, long Credit, long RunningBalance,
    string? OriginalCurrency = null, long OriginalAmount = 0, decimal Rate = 1m)
{
    public bool IsForeignCurrency =>
        !string.IsNullOrWhiteSpace(OriginalCurrency)
        && !OriginalCurrency.Equals("TRY", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Belgenin kendi tutarı ve kuru — "12.500,00 USD × 34,2000". Yabancı para faturasında
    /// müşteri kendi rakamını görmeli, yoksa ekstreyi tanıyamaz ve mutabakat tartışmaya
    /// döner.
    /// </summary>
    public string OriginalText => IsForeignCurrency
        ? $"{OriginalAmount / 100m:N2} {OriginalCurrency} × {Rate:0.####}"
        : "";
}

public sealed record CurrentAccountStatementDto(
    Guid PartyId, string PartyName, string Kind, DateOnly From, DateOnly To,
    long OpeningBalance, List<StatementLineDto> Lines,
    long TotalDebit, long TotalCredit, long ClosingBalance,
    long BalanceAmount, string BalanceLabel, string Currency);

public sealed record CurrentAccountSummaryDto(
    Guid PartyId, string PartyName, string Kind, long Balance,
    long BalanceAmount, string BalanceLabel, DateOnly? LastMovementAt);

/// <summary>Cari hesabın açılış bakiyesi.</summary>
/// <param name="Amount">Kuruş, yerel para. Pozitif borç bakiye, negatif alacak bakiye.</param>
public sealed record CurrentAccountOpeningDto(
    Guid PartyId, string Kind, long Amount, DateOnly AsOf, string? Notes);

public sealed class CurrentAccountService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<CurrentAccountSummaryDto>?> GetAccountsAsync(
        string? kind = null, bool openOnly = true, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<CurrentAccountSummaryDto>>(
            $"/int/v1/ledger/current-accounts?openOnly={(openOnly ? "true" : "false")}"
            + (string.IsNullOrWhiteSpace(kind) ? "" : $"&kind={kind}"), ct);

    public async Task<CurrentAccountStatementDto?> GetStatementAsync(
        Guid partyId, string kind, DateOnly? from = null, DateOnly? to = null,
        CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<CurrentAccountStatementDto>(
            $"/int/v1/ledger/current-accounts/{partyId}?kind={kind}"
            + (from is null ? "" : $"&from={from:yyyy-MM-dd}")
            + (to is null ? "" : $"&to={to:yyyy-MM-dd}"), ct);

    /// <summary>
    /// Cari devri. Devir yoksa sunucu 204 döndüğü için null gelir — çağıran taraf bunu
    /// "devir tanımlı değil" diye okumalı, hata olarak değil.
    /// </summary>
    public async Task<CurrentAccountOpeningDto?> GetOpeningAsync(
        Guid partyId, string kind, CancellationToken ct = default)
    {
        var response = await Http.GetAsync(
            $"/int/v1/ledger/current-accounts/{partyId}/opening?kind={kind}", ct);

        return response.StatusCode == System.Net.HttpStatusCode.NoContent || !response.IsSuccessStatusCode
            ? null
            : await response.Content.ReadFromJsonAsync<CurrentAccountOpeningDto>(ct);
    }

    /// <summary>Devri kaydeder; sıfır tutar devri kaldırır.</summary>
    public async Task<bool> SetOpeningAsync(
        Guid partyId, string kind, long amount, DateOnly asOf, string? notes = null,
        CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync(
            $"/int/v1/ledger/current-accounts/{partyId}/opening",
            new { kind, amount, asOf, notes }, ct)).IsSuccessStatusCode;

    /// <summary>
    /// Cari dekontu oluşturur. Sunucu yevmiyeyi de yazıyor; karşı hesap zorunlu.
    /// </summary>
    public async Task<bool> CreateAdjustmentAsync(
        Guid partyId, string kind, long amount, DateOnly entryDate,
        string description, string counterAccountCode, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync(
            $"/int/v1/ledger/current-accounts/{partyId}/adjustments",
            new { kind, amount, entryDate, description, counterAccountCode }, ct))
            .IsSuccessStatusCode;

    /// <summary>Ekstre belgesi — dosya adı sunucudan gelir.</summary>
    public async Task<DownloadedReport?> ExportAsync(
        Guid partyId, string kind, string format, DateOnly? from = null, DateOnly? to = null,
        CancellationToken ct = default)
    {
        var url = $"/int/v1/ledger/current-accounts/{partyId}/export?kind={kind}&format={format}"
                  + (from is null ? "" : $"&from={from:yyyy-MM-dd}")
                  + (to is null ? "" : $"&to={to:yyyy-MM-dd}");

        var response = await Http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode) return null;

        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
                       ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                       ?? $"cari-ekstre.{(format == "Excel" ? "xlsx" : "pdf")}";

        return new DownloadedReport(await response.Content.ReadAsStreamAsync(ct), fileName);
    }
}
