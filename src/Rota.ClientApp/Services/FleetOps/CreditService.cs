using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Cari risk ────────────────────────────────────────────────────────────────
// Durum ve karar sunucudaki enum adlarıyla string olarak taşınır.
public sealed record CustomerCreditDto(
    Guid CustomerId, string Name, long? CreditLimit, int? PaymentTermDays,
    string BillingStatus, string? CreditHoldReason, DateTime? CreditReviewedAt,
    string Decision, string Reason, long Exposure, long? Available,
    double UtilizationPercent, long OpenBalance, long OverdueBalance,
    int OverdueInvoiceCount, int OldestOverdueDays);

/// <summary>Riske giren tek fatura — "bu tutar nereden geliyor" sorusunun cevabı.</summary>
/// <param name="BaseAmount">Yerel para karşılığı; limitle karşılaştırılan tutar budur.</param>
public sealed record CreditInvoiceDto(
    Guid Id, string Number, DateOnly? DueDate, int OverdueDays,
    long Balance, string Currency, decimal Rate, long BaseAmount)
{
    public bool IsForeignCurrency =>
        !string.IsNullOrWhiteSpace(Currency)
        && !Currency.Equals("TRY", StringComparison.OrdinalIgnoreCase);

    public bool IsOverdue => OverdueDays > 0;

    /// <summary>
    /// Belgenin kendi tutarı ve kuru — "12.500,00 USD × 33,715". Yalnızca çevrilmiş tutar
    /// gösterilseydi operatör 421.437,50 TL'lik satırın neyden geldiğini anlayamazdı.
    /// </summary>
    public string OriginalText => IsForeignCurrency
        ? $"{Balance / 100m:N2} {Currency} × {Rate:0.####}"
        : "";
}

public sealed class CreditService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<CustomerCreditDto>?> GetWatchlistAsync(
        int limit = 50, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<CustomerCreditDto>>(
            $"/int/v1/credit/watchlist?limit={limit}", ct);

    public async Task<CustomerCreditDto?> GetCustomerAsync(
        Guid customerId, long newOrderAmount = 0, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<CustomerCreditDto>(
            $"/int/v1/credit/customers/{customerId}?newOrderAmount={newOrderAmount}", ct);

    /// <summary>Riske giren açık faturalar; kur ve TL karşılığıyla.</summary>
    public async Task<List<CreditInvoiceDto>?> GetInvoicesAsync(
        Guid customerId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<CreditInvoiceDto>>(
            $"/int/v1/credit/customers/{customerId}/invoices", ct);

    public async Task<bool> SetTermsAsync(
        Guid customerId, long? creditLimit, int? paymentTermDays, string billingStatus,
        string? holdReason, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/credit/customers/{customerId}",
            new { creditLimit, paymentTermDays, billingStatus, holdReason }, ct)).IsSuccessStatusCode;
}
