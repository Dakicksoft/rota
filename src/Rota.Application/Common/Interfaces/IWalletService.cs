using Rota.Domain.Entities;

namespace Rota.Application.Common.Interfaces;

/// <summary>Cüzdan işlemi sonucu — başarısızlık sebebi kullanıcıya gösterilebilir.</summary>
public sealed record WalletOperationResult(
    bool Success, Guid? TransactionId = null, long Balance = 0, string? ErrorMessage = null)
{
    public static WalletOperationResult Ok(Guid transactionId, long balance) =>
        new(true, transactionId, balance);

    public static WalletOperationResult Failure(string message) => new(false, ErrorMessage: message);
}

/// <summary>
/// Cüzdan bakiyelerinin <b>tek</b> değişim yolu. Her işlem hem bir <see cref="Transaction"/> hem de
/// ona bağlı bir yevmiye kaydı üretir; bakiye ile muhasebe defteri hiçbir zaman ayrışmaz.
/// </summary>
public interface IWalletService
{
    Task<LedgerWallet> GetOrCreateWalletAsync(
        Guid subjectId, string subjectType, string name = "Ana Cüzdan", CancellationToken cancellationToken = default);

    /// <summary>Para girişi — borç kasa/banka, alacak cüzdan (pasif).</summary>
    Task<WalletOperationResult> DepositAsync(
        Guid walletId, long amount, string type = "deposit", string? description = null,
        string cashAccountCode = ChartOfAccounts.Cash, Guid? sourceId = null, string? sourceType = null,
        CancellationToken cancellationToken = default);

    /// <summary>Para çıkışı — borç cüzdan (pasif), alacak kasa/banka. Yetersiz bakiyede reddeder.</summary>
    Task<WalletOperationResult> WithdrawAsync(
        Guid walletId, long amount, string type = "withdrawal", string? description = null,
        string cashAccountCode = ChartOfAccounts.Cash, Guid? sourceId = null, string? sourceType = null,
        CancellationToken cancellationToken = default);

    /// <summary>Cüzdanlar arası transfer — kasa etkilenmez, borç sahip değiştirir.</summary>
    Task<WalletOperationResult> TransferAsync(
        Guid fromWalletId, Guid toWalletId, long amount, string? description = null,
        CancellationToken cancellationToken = default);

    /// <summary>Sürücü sefer hakedişini cüzdana yazar.</summary>
    Task<WalletOperationResult> CreditEarningsAsync(
        Guid walletId, long amount, Guid? orderId = null, string? description = null,
        CancellationToken cancellationToken = default);

    /// <summary>Hakediş ödemesi (banka üzerinden çıkış).</summary>
    Task<WalletOperationResult> PayoutAsync(
        Guid walletId, long amount, string? description = null, CancellationToken cancellationToken = default);

    /// <summary>Bakiyeyi tamamlanmış işlemlerden yeniden hesaplar (mutabakat).</summary>
    Task<long> RecalculateBalanceAsync(Guid walletId, CancellationToken cancellationToken = default);
}
