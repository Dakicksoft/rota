using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Banka hesabı ve ekstre eşleştirme ────────────────────────────────────────
public sealed record BankAccountDto(
    Guid Id, string PublicId, string Name, string BankName, string? Branch,
    string? Iban, string Currency, string LedgerAccountCode, long Balance,
    DateOnly? LastStatementDate, bool IsActive, int UnmatchedCount);

public sealed record BankTransactionDto(
    Guid Id, Guid BankAccountId, DateOnly TransactionDate, string Description,
    string? Reference, long Amount, bool IsIncoming, long? BalanceAfter,
    string MatchStatus, string MatchStatusLabel,
    Guid? MatchedId, string? MatchedType, string? MatchNote);

public sealed record MatchSuggestionDto(
    Guid TargetId, string TargetType, string DocumentNo, string PartyName,
    long OutstandingAmount, DateOnly? DueDate, int Score, string Reason, bool IsConfident);

public sealed record StatementImportResultDto(
    int Imported, int Duplicates, int AutoMatched, List<string> Errors);

public sealed class BankingClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/ledger/banking";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<BankAccountDto>?> GetAccountsAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<BankAccountDto>>($"{Root}/accounts", ct);

    public async Task<bool> CreateAccountAsync(
        string name, string bankName, string? branch, string? iban,
        string? accountNumber, long openingBalance, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/accounts", new
        {
            name, bankName, branch, iban, accountNumber,
            currency = "TRY", ledgerAccountCode = (string?)null, openingBalance,
        }, ct)).IsSuccessStatusCode;

    public async Task<PagedResult<BankTransactionDto>?> GetTransactionsAsync(
        Guid? bankAccountId = null, string? status = null,
        int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        var url = $"{Root}/transactions?page={page}&pageSize={pageSize}"
                  + (bankAccountId is { } id ? $"&bankAccountId={id}" : "")
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={status}");

        return await Http.GetFromJsonAsync<PagedResult<BankTransactionDto>>(url, ct);
    }

    public async Task<StatementImportResultDto?> ImportAsync(
        Guid accountId, string csv, bool autoMatch = true, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            $"{Root}/accounts/{accountId}/import", new { csv, autoMatch }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<StatementImportResultDto>(ct)
            : null;
    }

    public async Task<List<MatchSuggestionDto>?> GetSuggestionsAsync(
        Guid transactionId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<MatchSuggestionDto>>(
            $"{Root}/transactions/{transactionId}/suggestions", ct);

    public Task<string?> MatchAsync(Guid transactionId, Guid targetId, string targetType, CancellationToken ct = default) =>
        PostAsync($"{Root}/transactions/{transactionId}/match", new { targetId, targetType }, ct);

    public Task<string?> UnmatchAsync(Guid transactionId, CancellationToken ct = default) =>
        PostAsync($"{Root}/transactions/{transactionId}/unmatch", new { }, ct);

    public Task<string?> IgnoreAsync(Guid transactionId, string reason, CancellationToken ct = default) =>
        PostAsync($"{Root}/transactions/{transactionId}/ignore", new { reason }, ct);

    /// <summary>Başarısızsa sunucunun gerekçesini döndürür; başarılıysa null.</summary>
    private async Task<string?> PostAsync(string url, object body, CancellationToken ct)
    {
        var response = await Http.PostAsJsonAsync(url, body, ct);
        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}
