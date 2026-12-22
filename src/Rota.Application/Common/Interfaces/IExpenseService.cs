using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>İşlemin sonucu; başarısızsa gerekçesi.</summary>
public sealed record ExpenseResult(bool Success, string? Error = null)
{
    public static ExpenseResult Ok { get; } = new(true);
    public static ExpenseResult Fail(string error) => new(false, error);
}

/// <summary>Masraf fişi kalemi girdisi.</summary>
public sealed record ExpenseLineInput(
    ExpenseCategory Category, string Description, DateOnly IncurredOn, long NetAmount,
    decimal VatRate = 0.20m, ExpenseDocumentKind DocumentKind = ExpenseDocumentKind.Invoice,
    string? DocumentNo = null, string? SupplierName = null, string? SupplierTaxNumber = null,
    bool? VatDeductible = null, Guid? ReceiptFileId = null);

/// <summary>
/// Masraf fişi ve personel avansı.
///
/// <para><b>Neden servis:</b> onay ve ödeme adımlarının her biri ayrı bir yevmiye kaydı
/// doğurur. Onay giderleştirir, ödeme borcu kapatır, avanstan mahsup ise personelden
/// alacağı düşürür. Bu eşlemeyi ekranda tekrarlamak iki yerde iki farklı muhasebe
/// üretirdi.</para>
/// </summary>
public interface IExpenseService
{
    /// <summary>Taslak fiş oluşturur; numarayı kendisi üretir.</summary>
    Task<ExpenseClaim> CreateClaimAsync(
        string title, DateOnly claimDate, IReadOnlyList<ExpenseLineInput> lines,
        ExpensePaymentMethod paymentMethod = ExpensePaymentMethod.Reimbursable,
        Guid? driverId = null, Guid? vehicleId = null, Guid? cashAdvanceId = null,
        string? notes = null, CancellationToken ct = default);

    /// <summary>Onaya gönderir — bundan sonra fiş değiştirilemez.</summary>
    Task<ExpenseResult> SubmitAsync(Guid claimId, CancellationToken ct = default);

    /// <summary>
    /// Onaylar ve giderleştirir: gider hesabı ve indirilebilir KDV borçlanır, karşı
    /// hesap (335/100/102/320/196) alacaklanır. İndirilemeyen KDV gidere eklenir.
    /// </summary>
    Task<ExpenseResult> ApproveAsync(Guid claimId, CancellationToken ct = default);

    /// <summary>Reddeder; gerekçe sahibine döner. Muhasebe kaydı doğmaz.</summary>
    Task<ExpenseResult> RejectAsync(Guid claimId, string reason, CancellationToken ct = default);

    /// <summary>
    /// Personele geri ödeme yapar: 335 borçlanır, kasa/banka alacaklanır. Şirketin
    /// kendi ödediği masrafta ödeme adımı yoktur, fiş onayla kapanır.
    /// </summary>
    Task<ExpenseResult> PayAsync(
        Guid claimId, string cashAccountCode = ChartOfAccounts.Bank, CancellationToken ct = default);

    // ── Avans ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Avans verir: 196 Personel Avansları borçlanır, kasa/banka alacaklanır. Bu bir
    /// gider değildir — personelden alacaktır.
    /// </summary>
    Task<CashAdvance> IssueAdvanceAsync(
        string holderName, long amount, DateOnly issuedOn, Guid? driverId = null,
        Guid? manifestId = null, string? sourceAccountCode = null, string? notes = null,
        CancellationToken ct = default);

    /// <summary>Harcanmayan avansı nakden geri alır: kasa/banka borçlanır, 196 alacaklanır.</summary>
    Task<ExpenseResult> RefundAdvanceAsync(
        Guid advanceId, long amount, string cashAccountCode = ChartOfAccounts.Cash,
        CancellationToken ct = default);
}
