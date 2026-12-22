using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Masraf fişi ve avans ─────────────────────────────────────────────────────
public sealed record ExpenseLineDto(
    Guid Id, string Category, string CategoryLabel, string Description, DateOnly IncurredOn,
    long NetAmount, decimal VatRate, long VatAmount, long GrossAmount,
    string DocumentKind, string DocumentKindLabel, string? DocumentNo,
    string? SupplierName, bool IsVatDeductible, string LedgerAccountCode, Guid? ReceiptFileId);

public sealed record ExpenseClaimDto(
    Guid Id, string PublicId, string Number, string Title, DateOnly ClaimDate,
    string Status, string StatusLabel, string PaymentMethod, string PaymentMethodLabel,
    long Subtotal, long DeductibleVat, long NonDeductibleVat, long Total, string Currency,
    Guid? DriverId, string? DriverName, Guid? VehicleId, Guid? CashAdvanceId,
    string? AdvanceNumber, string? RejectionReason, bool Posted, bool RequiresPayout,
    List<ExpenseLineDto> Lines);

public sealed record CashAdvanceDto(
    Guid Id, string PublicId, string Number, string HolderName, Guid? DriverId,
    DateOnly IssuedOn, long Amount, long SettledAmount, long RefundedAmount, long Outstanding,
    string Currency, string Status, string StatusLabel, string SourceAccountCode, string? Notes);

public sealed record CategoryTotalDto(string Category, string Label, long Amount);

public sealed record ExpenseSummaryDto(
    long PendingTotal, int PendingCount, long ApprovedUnpaid, long MonthTotal,
    long OpenAdvances, int OpenAdvanceCount, List<CategoryTotalDto> ByCategory);

/// <summary>Yeni fiş kalemi — sunucu sözleşmesiyle aynı alanlar.</summary>
public sealed record NewExpenseLine(
    string Category, string Description, DateOnly IncurredOn, long NetAmount,
    decimal VatRate, string DocumentKind, string? DocumentNo, string? SupplierName,
    bool? VatDeductible);

public sealed class ExpenseClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/expenses";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<ExpenseClaimDto>?> GetClaimsAsync(
        string? status = null, int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        var url = $"{Root}/claims?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={status}");

        return await Http.GetFromJsonAsync<PagedResult<ExpenseClaimDto>>(url, ct);
    }

    public async Task<ExpenseSummaryDto?> GetSummaryAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<ExpenseSummaryDto>($"{Root}/summary", ct);

    public async Task<List<CashAdvanceDto>?> GetAdvancesAsync(
        bool openOnly = false, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<CashAdvanceDto>>(
            $"{Root}/advances?openOnly={openOnly.ToString().ToLowerInvariant()}", ct);

    public async Task<bool> CreateClaimAsync(
        string title, DateOnly claimDate, List<NewExpenseLine> lines, string paymentMethod,
        Guid? cashAdvanceId, string? notes, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/claims", new
        {
            title, claimDate, lines, paymentMethod, cashAdvanceId,
            driverId = (Guid?)null, vehicleId = (Guid?)null, notes,
        }, ct)).IsSuccessStatusCode;

    /// <summary>İşlem: submit | approve | reject | pay</summary>
    public async Task<string?> ActAsync(
        Guid claimId, string action, string? reason = null, string? cashAccountCode = null,
        CancellationToken ct = default) =>
        await PostAsync($"{Root}/claims/{claimId}/{action}",
            new { reason, cashAccountCode }, ct);

    public async Task<bool> IssueAdvanceAsync(
        string holderName, long amount, DateOnly issuedOn, string? sourceAccountCode,
        string? notes, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/advances", new
        {
            holderName, amount, issuedOn, driverId = (Guid?)null,
            manifestId = (Guid?)null, sourceAccountCode, notes,
        }, ct)).IsSuccessStatusCode;

    public Task<string?> RefundAdvanceAsync(
        Guid advanceId, long amount, CancellationToken ct = default) =>
        PostAsync($"{Root}/advances/{advanceId}/refund",
            new { amount, cashAccountCode = (string?)null }, ct);

    /// <summary>Başarısızsa sunucunun gerekçesini döndürür; başarılıysa null.</summary>
    private async Task<string?> PostAsync(string url, object body, CancellationToken ct)
    {
        var response = await Http.PostAsJsonAsync(url, body, ct);
        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}
