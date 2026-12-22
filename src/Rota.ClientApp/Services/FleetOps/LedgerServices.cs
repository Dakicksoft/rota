using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Hesap planı ve yevmiye ───────────────────────────────────────────────────
public sealed record LedgerAccountDto(
    Guid Id, string PublicId, string Code, string Name, string? Description,
    string Type, long Balance, string Currency, bool IsSystemAccount, bool IsActive);

public sealed record LedgerJournalDto(
    Guid Id, string PublicId, string Number, Guid DebitAccountId, Guid CreditAccountId,
    string? DebitAccountCode, string? CreditAccountCode, long Amount, string Currency,
    string? Description, DateOnly EntryDate, string Type, string? Reference);

public sealed class LedgerAccountService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<LedgerAccountDto>?> GetAccountsAsync(string? type = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<LedgerAccountDto>>(
            "/int/v1/ledger/accounts" + (string.IsNullOrWhiteSpace(type) ? "" : $"?type={type}"), ct);

    /// <summary>Tekdüzen hesap planını kurar; kaç hesabın eklendiğini döndürür.</summary>
    public async Task<int> ProvisionAsync(CancellationToken ct = default)
    {
        var response = await Http.PostAsync("/int/v1/ledger/accounts/provision", null, ct);
        if (!response.IsSuccessStatusCode) return 0;

        var result = await response.Content.ReadFromJsonAsync<ProvisionResult>(ct);
        return result?.Created ?? 0;
    }

    public async Task<bool> RecalculateAsync(Guid accountId, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/ledger/accounts/{accountId}/recalculate", null, ct)).IsSuccessStatusCode;

    private sealed record ProvisionResult(int Created);
}

public sealed class LedgerJournalService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<LedgerJournalDto>?> GetJournalsAsync(
        int page = 1, int pageSize = 50, string? type = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PagedResult<LedgerJournalDto>>(
            $"/int/v1/ledger/journals?page={page}&pageSize={pageSize}"
            + (string.IsNullOrWhiteSpace(type) ? "" : $"&type={type}"), ct);

    public async Task<bool> CreateManualAsync(
        string debitAccountCode, string creditAccountCode, long amount,
        string? description, DateOnly? entryDate, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/ledger/journals",
            new { debitAccountCode, creditAccountCode, amount, description, entryDate }, ct);
        return response.IsSuccessStatusCode;
    }
}

// ── Faturalar ────────────────────────────────────────────────────────────────
public sealed record LedgerInvoiceDto(
    Guid Id, string PublicId, string Number, Guid? CustomerId, string? CustomerType, Guid? OrderId,
    DateOnly IssueDate, DateOnly? DueDate, long Subtotal, long TaxTotal, long Total,
    long AmountPaid, long Balance, string Currency, string Status,
    bool RevenueRecognized, string? EInvoiceStatus, Guid? Ettn, DateTime? Created,
    string? WithholdingCode, int WithholdingNumerator, int WithholdingDenominator,
    long WithheldVat, long CollectedVat);

public sealed record VatWithholdingPresetDto(string Code, string Name, int Numerator, int Denominator);

public sealed record InvoiceItemDto(
    Guid Id, string Description, decimal Quantity, string? Unit, long UnitPrice,
    long Discount, decimal TaxRate, long LineTotal, long TaxAmount, int Sequence);

public sealed record LedgerInvoiceDetailDto(LedgerInvoiceDto Invoice, IReadOnlyList<InvoiceItemDto> Items);

public sealed record InvoiceLinePayload(
    string Description, long UnitPrice, decimal Quantity, decimal TaxRate, long Discount, string? Unit);

public sealed class LedgerInvoiceService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<LedgerInvoiceDto>?> GetInvoicesAsync(
        int page = 1, int pageSize = 50, string? status = null, string? search = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PagedResult<LedgerInvoiceDto>>(
            $"/int/v1/ledger/invoices?page={page}&pageSize={pageSize}"
            + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={status}")
            + (string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}"), ct);

    public async Task<LedgerInvoiceDetailDto?> GetInvoiceAsync(Guid id, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<LedgerInvoiceDetailDto>($"/int/v1/ledger/invoices/{id}", ct);

    public async Task<bool> CreateAsync(
        IReadOnlyList<InvoiceLinePayload> lines, Guid? customerId, string? customerType,
        DateOnly? dueDate, string? notes, VatWithholdingPresetDto? withholding = null,
        CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/ledger/invoices",
            new
            {
                lines, customerId, customerType, dueDate, notes,
                withholding = withholding is null
                    ? null
                    : new { withholding.Code, withholding.Numerator, withholding.Denominator },
            }, ct);

        return response.IsSuccessStatusCode;
    }

    public async Task<List<VatWithholdingPresetDto>?> GetWithholdingPresetsAsync(
        CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<VatWithholdingPresetDto>>(
            "/int/v1/ledger/invoices/withholding-presets", ct);

    public async Task<bool> SetWithholdingAsync(
        Guid invoiceId, string? code, int numerator, int denominator, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/ledger/invoices/{invoiceId}/withholding",
            new { code, numerator, denominator }, ct)).IsSuccessStatusCode;

    public async Task<bool> CreateFromOrderAsync(Guid orderId, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/ledger/invoices/from-order/{orderId}", null, ct)).IsSuccessStatusCode;

    public async Task<bool> RecogniseRevenueAsync(Guid id, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/ledger/invoices/{id}/recognise-revenue", null, ct)).IsSuccessStatusCode;

    public async Task<bool> RecordPaymentAsync(Guid id, long amount, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/ledger/invoices/{id}/payments",
            new { invoiceId = id, amount }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Faturanın UBL-TR XML'ini önizleme için getirir.</summary>
    public async Task<string?> GetEInvoiceXmlAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.GetAsync($"/int/v1/ledger/invoices/{id}/e-invoice/xml", ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct) : null;
    }

    public async Task<bool> SendEInvoiceAsync(Guid id, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/ledger/invoices/{id}/e-invoice/send", null, ct)).IsSuccessStatusCode;
}

// ── Cüzdanlar ────────────────────────────────────────────────────────────────
public sealed record LedgerWalletDto(
    Guid Id, string PublicId, Guid SubjectId, string SubjectType, string Name,
    long Balance, string Currency, string Status);

public sealed record WalletTransactionDto(
    Guid Id, string PublicId, Guid? WalletId, string Direction, string Status,
    long Amount, string Currency, long? BalanceAfter, string Type, string? Description, DateTime? SettledAt);

public sealed class LedgerWalletService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<LedgerWalletDto>?> GetWalletsAsync(string? subjectType = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<LedgerWalletDto>>(
            "/int/v1/ledger/wallets" + (string.IsNullOrWhiteSpace(subjectType) ? "" : $"?subjectType={subjectType}"), ct);

    public async Task<PagedResult<WalletTransactionDto>?> GetTransactionsAsync(
        Guid walletId, int page = 1, int pageSize = 50, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PagedResult<WalletTransactionDto>>(
            $"/int/v1/ledger/wallets/{walletId}/transactions?page={page}&pageSize={pageSize}", ct);

    public async Task<bool> DepositAsync(Guid walletId, long amount, string? description, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/ledger/wallets/{walletId}/deposit",
            new { walletId, amount, description }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> WithdrawAsync(Guid walletId, long amount, string? description, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/ledger/wallets/{walletId}/withdraw",
            new { walletId, amount, description }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> FreezeAsync(Guid walletId, bool freeze, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/ledger/wallets/{walletId}/freeze?freeze={freeze.ToString().ToLowerInvariant()}", null, ct))
            .IsSuccessStatusCode;
}

// ── Raporlar ─────────────────────────────────────────────────────────────────
public sealed record TrialBalanceRow(string Code, string Name, string Type, long Debit, long Credit, long Balance);

public sealed record TrialBalanceResult(
    IReadOnlyList<TrialBalanceRow> Rows, long TotalDebit, long TotalCredit, bool IsBalanced,
    DateOnly? From, DateOnly? To);

public sealed record BalanceSheetLine(string Code, string Name, long Balance);

public sealed record BalanceSheetResult(
    IReadOnlyList<BalanceSheetLine> Assets, IReadOnlyList<BalanceSheetLine> Liabilities,
    IReadOnlyList<BalanceSheetLine> Equity, long TotalAssets, long TotalLiabilities,
    long TotalEquity, long NetIncome, bool IsBalanced, DateOnly AsOf);

public sealed record IncomeStatementLine(string Code, string Name, long Amount);

public sealed record IncomeStatementResult(
    IReadOnlyList<IncomeStatementLine> Revenues, IReadOnlyList<IncomeStatementLine> Expenses,
    long TotalRevenue, long TotalExpense, long NetIncome, DateOnly From, DateOnly To);

public sealed record ArAgingBucket(string Label, int InvoiceCount, long Amount);

public sealed record ArAgingResult(
    IReadOnlyList<ArAgingBucket> Buckets, long TotalOutstanding, int TotalInvoices, DateOnly AsOf);

// ── KDV mahsubu ve şüpheli alacak ────────────────────────────────────────────

public sealed record VatSettlementDto(
    int Year, int Month, bool Posted, long CalculatedVat, long DeductibleVat, long CarriedIn,
    long Payable, long CarriedForward, string? Error);

public sealed record DoubtfulDto(
    Guid Id, string Number, DateOnly IssueDate, DateOnly? DueDate, long Total, long Balance,
    long ProvisionAmount, DateTime? DoubtfulAt, string? Reason, DateTime? WrittenOffAt,
    bool IsDoubtful);

public sealed class TaxClientService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<VatSettlementDto?> PreviewVatAsync(
        int year, int month, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<VatSettlementDto>($"/int/v1/ledger/vat/{year}/{month}", ct);

    public async Task<VatSettlementDto?> SettleVatAsync(
        int year, int month, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/ledger/vat/{year}/{month}", null, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<VatSettlementDto>(ct)
            : new VatSettlementDto(year, month, false, 0, 0, 0, 0, 0, await ErrorAsync(response, ct));
    }

    public async Task<List<DoubtfulDto>?> GetDoubtfulAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<DoubtfulDto>>("/int/v1/ledger/doubtful/", ct);

    public async Task<string?> MarkDoubtfulAsync(
        Guid invoiceId, string reason, long? provisionAmount = null, CancellationToken ct = default) =>
        await SendAsync(Http.PostAsJsonAsync($"/int/v1/ledger/doubtful/{invoiceId}",
            new { reason, provisionAmount }, ct), ct);

    public async Task<string?> RecoverDoubtfulAsync(
        Guid invoiceId, long amount, CancellationToken ct = default) =>
        await SendAsync(Http.PostAsJsonAsync($"/int/v1/ledger/doubtful/{invoiceId}/recover",
            new { amount, cashAccountCode = (string?)null }, ct), ct);

    public async Task<string?> WriteOffAsync(Guid invoiceId, CancellationToken ct = default) =>
        await SendAsync(Http.PostAsync($"/int/v1/ledger/doubtful/{invoiceId}/write-off", null, ct), ct);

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

public sealed class LedgerReportService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<TrialBalanceResult?> GetTrialBalanceAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<TrialBalanceResult>("/int/v1/ledger/reports/trial-balance", ct);

    public async Task<BalanceSheetResult?> GetBalanceSheetAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<BalanceSheetResult>("/int/v1/ledger/reports/balance-sheet", ct);

    public async Task<IncomeStatementResult?> GetIncomeStatementAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<IncomeStatementResult>("/int/v1/ledger/reports/income-statement", ct);

    public async Task<ArAgingResult?> GetArAgingAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<ArAgingResult>("/int/v1/ledger/reports/ar-aging", ct);
}

// ── e-İrsaliye (Adım 1) ──────────────────────────────────────────────────────
// Tür ve durum sunucudaki enum adlarıyla string olarak taşınır (Sevk/Matbudan,
// Draft/Prepared/Sent/Accepted/Rejected/Cancelled).
public sealed record DespatchAdviceDto(
    Guid Id, string PublicId, string Number, Guid Ettn, string Type, string Status,
    Guid? OrderId, Guid? InvoiceId, DateTime DespatchedAt,
    string CustomerTitle, string? CustomerVkn, string? CustomerTckn,
    string? VehiclePlate, string? TrailerPlate,
    string? DriverFirstName, string? DriverLastName, string? DriverTckn,
    string? CarrierTitle, DateTime? SentAt, string? GibStatus, string? GibMessage,
    int LineCount, DateTime? Created);

public sealed record DespatchAdviceLineDto(
    Guid Id, int Sequence, string Name, string? Sku, decimal Quantity, string Unit,
    long? DeclaredValue, string? Description);

public sealed record DespatchAdviceDetailDto(
    DespatchAdviceDto Advice, IReadOnlyList<DespatchAdviceLineDto> Lines);

public sealed class DespatchAdviceService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<DespatchAdviceDto>?> GetAdvicesAsync(
        int page = 1, int pageSize = 50, string? status = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PagedResult<DespatchAdviceDto>>(
            $"/int/v1/despatch-advices?page={page}&pageSize={pageSize}"
            + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={status}"), ct);

    public async Task<DespatchAdviceDetailDto?> GetAdviceAsync(Guid id, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<DespatchAdviceDetailDto>($"/int/v1/despatch-advices/{id}", ct);

    /// <summary>Siparişten irsaliye üretir; üretilemezse sebebi döner.</summary>
    public async Task<(bool Ok, string? Error)> CreateFromOrderAsync(
        Guid orderId, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/despatch-advices/from-order?orderId={orderId}", null, ct);
        if (response.IsSuccessStatusCode) return (true, null);

        var error = await response.Content.ReadFromJsonAsync<ErrorBody>(ct);
        return (false, error?.Error ?? "İrsaliye üretilemedi.");
    }

    public async Task<(bool Ok, string? Error)> UpdateTransportAsync(
        Guid id, string? plate, string? firstName, string? lastName, string? tckn, string? trailerPlate,
        CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync($"/int/v1/despatch-advices/{id}/transport",
            new { vehiclePlate = plate, driverFirstName = firstName, driverLastName = lastName,
                  driverTckn = tckn, trailerPlate }, ct);

        if (response.IsSuccessStatusCode) return (true, null);
        var error = await response.Content.ReadFromJsonAsync<ErrorBody>(ct);
        return (false, error?.Error ?? "Güncellenemedi.");
    }

    public async Task<string?> GetXmlAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.GetAsync($"/int/v1/despatch-advices/{id}/xml", ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct) : null;
    }

    public async Task<(bool Ok, string? Error)> SendAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/despatch-advices/{id}/send", null, ct);
        if (response.IsSuccessStatusCode) return (true, null);

        var error = await response.Content.ReadFromJsonAsync<ErrorBody>(ct);
        return (false, error?.Error ?? "Gönderilemedi.");
    }

    public async Task<(bool Ok, string? Error)> CancelAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/despatch-advices/{id}/cancel", null, ct);
        if (response.IsSuccessStatusCode) return (true, null);

        var error = await response.Content.ReadFromJsonAsync<ErrorBody>(ct);
        return (false, error?.Error ?? "İptal edilemedi.");
    }

    private sealed record ErrorBody(string? Error);
}

// ── Taşıyıcı hakedişi (Adım 5) ───────────────────────────────────────────────
// Durum ve satır tipi sunucudaki enum adlarıyla string olarak taşınır.
public sealed record SettlementLineDto(
    Guid Id, int Sequence, string Type, string Description,
    decimal Quantity, long UnitPrice, long Amount, bool IsDeduction,
    Guid? ManifestId, Guid? OrderId, string? Notes);

public sealed record SettlementDto(
    Guid Id, string PublicId, string Number, Guid VendorId, string VendorName,
    DateOnly PeriodStart, DateOnly PeriodEnd, string Status,
    DateOnly IssueDate, DateOnly? DueDate,
    long Subtotal, long DeductionTotal, long Total, long AmountPaid, long Outstanding,
    string Currency, DateTime? ApprovedAt, DateTime? PaidAt, string? PaymentReference,
    int LineCount, string? Notes, DateTime? Created);

public sealed record SettlementDetailDto(SettlementDto Settlement, IReadOnlyList<SettlementLineDto> Lines);

public sealed class CarrierSettlementService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<SettlementDto>?> GetSettlementsAsync(
        int page = 1, int pageSize = 50, string? status = null, Guid? vendorId = null,
        CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PagedResult<SettlementDto>>(
            $"/int/v1/carrier-settlements?page={page}&pageSize={pageSize}"
            + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={status}")
            + (vendorId is null ? "" : $"&vendorId={vendorId}"), ct);

    public async Task<SettlementDetailDto?> GetSettlementAsync(Guid id, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<SettlementDetailDto>($"/int/v1/carrier-settlements/{id}", ct);

    public async Task<(bool Ok, string? Error, Guid? Id)> BuildDraftAsync(
        Guid vendorId, DateOnly periodStart, DateOnly periodEnd, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/carrier-settlements/draft",
            new { vendorId, periodStart, periodEnd }, ct);

        if (response.IsSuccessStatusCode)
        {
            var ok = await response.Content.ReadFromJsonAsync<DraftPayload>(ct);
            return (true, null, ok?.Id);
        }

        var error = await response.Content.ReadFromJsonAsync<ErrorPayload>(ct);
        return (false, error?.Error ?? "Taslak üretilemedi.", null);
    }

    public async Task<bool> AddLineAsync(
        Guid settlementId, string type, string description, long amount, decimal quantity = 1,
        string? notes = null, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"/int/v1/carrier-settlements/{settlementId}/lines",
            new { type, description, amount, quantity, notes }, ct)).IsSuccessStatusCode;

    public async Task<bool> RemoveLineAsync(Guid lineId, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/carrier-settlements/lines/{lineId}", ct)).IsSuccessStatusCode;

    public async Task<(bool Ok, string? Error)> ApproveAsync(Guid id, CancellationToken ct = default) =>
        await PostAsync($"/int/v1/carrier-settlements/{id}/approve", null, ct);

    public async Task<(bool Ok, string? Error)> PayAsync(
        Guid id, long amount, bool fromBank = true, string? reference = null,
        CancellationToken ct = default) =>
        await PostAsync($"/int/v1/carrier-settlements/{id}/payments",
            new { amount, fromBank, reference }, ct);

    public async Task<(bool Ok, string? Error)> CancelAsync(Guid id, CancellationToken ct = default) =>
        await PostAsync($"/int/v1/carrier-settlements/{id}/cancel", null, ct);

    private async Task<(bool Ok, string? Error)> PostAsync(string url, object? body, CancellationToken ct)
    {
        var response = body is null
            ? await Http.PostAsync(url, null, ct)
            : await Http.PostAsJsonAsync(url, body, ct);

        if (response.IsSuccessStatusCode) return (true, null);

        var error = await response.Content.ReadFromJsonAsync<ErrorPayload>(ct);
        return (false, error?.Error ?? "İşlem tamamlanamadı.");
    }

    private sealed record DraftPayload(Guid? Id, long Total);
    private sealed record ErrorPayload(string? Error);
}

// ── Sefer kârlılığı (Adım 6) ─────────────────────────────────────────────────
public sealed record TripExpenseDto(
    Guid Id, string PublicId, Guid ManifestId, string Type, string Description,
    long Amount, string Currency, DateTime IncurredAt, Guid? DriverId,
    bool IsReimbursable, bool IsReimbursed, Guid? ReceiptFileId, string? Notes);

public sealed record StandardCostDto(
    Guid Id, string PublicId, string OriginCity, string DestinationCity, string? BodyType,
    double StandardDistanceKm, double StandardFuelLitres, long StandardFuelCost,
    long StandardTollCost, long StandardDriverCost, long StandardOtherCost,
    long StandardRevenue, long StandardTotalCost, long StandardProfit,
    bool IsActive, string? Notes);

public sealed record ProfitabilityLineDto(string Category, string Description, long Amount, bool IsRevenue);

public sealed record StandardComparisonDto(
    Guid StandardCostId, double StandardDistanceKm, double? ActualDistanceKm,
    long StandardFuelCost, long ActualFuelCost, long StandardTollCost, long ActualTollCost,
    long StandardDriverCost, long ActualDriverCost, long StandardTotalCost, long ActualTotalCost,
    long StandardRevenue, long ActualRevenue, long CostVariance, long RevenueVariance);

public sealed record TripProfitabilityDto(
    Guid ManifestId, string ManifestPublicId, DateTime? CompletedAt,
    string? OriginCity, string? DestinationCity, string? VehiclePlate, int OrderCount,
    long InvoicedRevenue, long UninvoicedRevenue, long TotalRevenue,
    long FuelCost, long TollCost, long DriverCost, long OtherExpenses,
    long CarrierCost, long TotalCost, long Profit, decimal MarginPercent,
    IReadOnlyList<ProfitabilityLineDto> Breakdown, StandardComparisonDto? Standard);

public sealed record RouteProfitabilityDto(
    string Route, int TripCount, long Revenue, long Cost, long Profit, decimal MarginPercent);

public sealed record ProfitabilitySummaryDto(
    int TripCount, long TotalRevenue, long TotalCost, long TotalProfit,
    decimal AverageMarginPercent, IReadOnlyList<RouteProfitabilityDto> ByRoute);

public sealed class ProfitabilityService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    // ── Sefer giderleri ──────────────────────────────────────────────────────
    public async Task<List<TripExpenseDto>?> GetExpensesAsync(Guid manifestId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<TripExpenseDto>>($"/int/v1/manifests/{manifestId}/expenses", ct);

    public async Task<bool> AddExpenseAsync(
        Guid manifestId, string type, long amount, DateTime? incurredAt = null,
        string? description = null, bool isReimbursable = false, string? notes = null,
        CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"/int/v1/manifests/{manifestId}/expenses",
            new { type, amount, incurredAt, description, driverId = (Guid?)null, isReimbursable, notes }, ct))
            .IsSuccessStatusCode;

    public async Task<bool> DeleteExpenseAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/trip-expenses/{id}", ct)).IsSuccessStatusCode;

    // ── Standart maliyet ─────────────────────────────────────────────────────
    public async Task<List<StandardCostDto>?> GetStandardCostsAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<StandardCostDto>>("/int/v1/standard-costs", ct);

    public async Task<bool> CreateStandardCostAsync(
        string originCity, string destinationCity, double standardDistanceKm,
        string? bodyType, double standardFuelLitres, long standardFuelCost, long standardTollCost,
        long standardDriverCost, long standardOtherCost, long standardRevenue,
        CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync("/int/v1/standard-costs", new
        {
            originCity, destinationCity, standardDistanceKm, bodyType, standardFuelLitres,
            standardFuelCost, standardTollCost, standardDriverCost, standardOtherCost, standardRevenue,
        }, ct)).IsSuccessStatusCode;

    public async Task<bool> DeleteStandardCostAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/standard-costs/{id}", ct)).IsSuccessStatusCode;

    // ── Kârlılık ─────────────────────────────────────────────────────────────
    public async Task<TripProfitabilityDto?> GetTripAsync(Guid manifestId, CancellationToken ct = default)
    {
        var response = await Http.GetAsync($"/int/v1/profitability/trips/{manifestId}", ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<TripProfitabilityDto>(ct)
            : null;
    }

    public async Task<ProfitabilitySummaryDto?> GetSummaryAsync(
        DateTime from, DateTime to, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<ProfitabilitySummaryDto>(
            $"/int/v1/profitability/summary?from={from:O}&to={to:O}", ct);
}
