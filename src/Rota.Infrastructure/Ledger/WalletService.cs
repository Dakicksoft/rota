using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Cüzdan işlemlerinin tek giriş noktası. Değişmez kural: <b>her bakiye değişimi hem bir
/// <see cref="Transaction"/> hem de ona bağlı bir yevmiye kaydı üretir.</b> Cüzdanlar muhasebede
/// pasif (336 Diğer Çeşitli Borçlar altında) hesaplardır — para şirketin kasasındadır ama sahibine
/// borçtur.
/// </summary>
public sealed class WalletService(
    IApplicationDbContext db,
    ILedgerService ledger,
    IDateTime dateTime) : IWalletService
{
    public async Task<LedgerWallet> GetOrCreateWalletAsync(
        Guid subjectId, string subjectType, string name = "Ana Cüzdan", CancellationToken cancellationToken = default)
    {
        var type = subjectType.Trim().ToLowerInvariant();

        var wallet = await db.LedgerWallets.FirstOrDefaultAsync(
            w => w.SubjectId == subjectId && w.SubjectType == type && w.Name == name, cancellationToken);

        if (wallet is not null) return wallet;

        wallet = LedgerWallet.Create(subjectId, type, name);
        db.LedgerWallets.Add(wallet);
        await db.SaveChangesAsync(cancellationToken);
        return wallet;
    }

    public async Task<WalletOperationResult> DepositAsync(
        Guid walletId, long amount, string type = "deposit", string? description = null,
        string cashAccountCode = ChartOfAccounts.Cash, Guid? sourceId = null, string? sourceType = null,
        CancellationToken cancellationToken = default)
    {
        var wallet = await db.LedgerWallets.FirstOrDefaultAsync(w => w.Id == walletId, cancellationToken);
        if (wallet is null) return WalletOperationResult.Failure("Cüzdan bulunamadı.");

        if (!wallet.Credit(amount))
            return WalletOperationResult.Failure("Kapalı cüzdana para girişi yapılamaz.");

        var transaction = Transaction.Create(
            amount, TransactionDirection.Credit, type, wallet.Id, wallet.Currency,
            description, sourceId: sourceId, sourceType: sourceType);

        db.Transactions.Add(transaction);
        transaction.Complete(dateTime.Now, wallet.Balance);

        // Para kasaya girer (aktif artar), cüzdan sahibine borç doğar (pasif artar).
        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            cashAccountCode, wallet.AccountCode, amount,
            description ?? $"{wallet.Name} — para girişi", JournalEntryType.WalletTransaction,
            DateOnly.FromDateTime(dateTime.Now), wallet.Currency,
            transaction.PublicId, transaction.Id, "wallet", transaction.Id), cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        return WalletOperationResult.Ok(transaction.Id, wallet.Balance);
    }

    public async Task<WalletOperationResult> WithdrawAsync(
        Guid walletId, long amount, string type = "withdrawal", string? description = null,
        string cashAccountCode = ChartOfAccounts.Cash, Guid? sourceId = null, string? sourceType = null,
        CancellationToken cancellationToken = default)
    {
        var wallet = await db.LedgerWallets.FirstOrDefaultAsync(w => w.Id == walletId, cancellationToken);
        if (wallet is null) return WalletOperationResult.Failure("Cüzdan bulunamadı.");

        if (!wallet.Debit(amount))
            return WalletOperationResult.Failure(
                wallet.Status != WalletStatus.Active ? "Cüzdan dondurulmuş veya kapalı." : "Yetersiz bakiye.");

        var transaction = Transaction.Create(
            amount, TransactionDirection.Debit, type, wallet.Id, wallet.Currency,
            description, sourceId: sourceId, sourceType: sourceType);

        db.Transactions.Add(transaction);
        transaction.Complete(dateTime.Now, wallet.Balance);

        // Borç kapanır (pasif azalır), kasadan para çıkar (aktif azalır).
        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            wallet.AccountCode, cashAccountCode, amount,
            description ?? $"{wallet.Name} — para çıkışı", JournalEntryType.WalletTransaction,
            DateOnly.FromDateTime(dateTime.Now), wallet.Currency,
            transaction.PublicId, transaction.Id, "wallet", transaction.Id), cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        return WalletOperationResult.Ok(transaction.Id, wallet.Balance);
    }

    public async Task<WalletOperationResult> TransferAsync(
        Guid fromWalletId, Guid toWalletId, long amount, string? description = null,
        CancellationToken cancellationToken = default)
    {
        if (fromWalletId == toWalletId)
            return WalletOperationResult.Failure("Kaynak ve hedef cüzdan aynı olamaz.");

        var from = await db.LedgerWallets.FirstOrDefaultAsync(w => w.Id == fromWalletId, cancellationToken);
        var to = await db.LedgerWallets.FirstOrDefaultAsync(w => w.Id == toWalletId, cancellationToken);
        if (from is null || to is null) return WalletOperationResult.Failure("Cüzdan bulunamadı.");

        if (!from.Debit(amount))
            return WalletOperationResult.Failure(
                from.Status != WalletStatus.Active ? "Kaynak cüzdan dondurulmuş veya kapalı." : "Yetersiz bakiye.");

        if (!to.Credit(amount))
        {
            from.Credit(amount);   // borçlandırmayı geri al — hedef kabul etmiyorsa transfer olmaz
            return WalletOperationResult.Failure("Hedef cüzdan kapalı.");
        }

        var outgoing = Transaction.Create(
            amount, TransactionDirection.Debit, "transfer_out", from.Id, from.Currency, description);
        db.Transactions.Add(outgoing);
        outgoing.Complete(dateTime.Now, from.Balance);

        var incoming = Transaction.Create(
            amount, TransactionDirection.Credit, "transfer_in", to.Id, to.Currency, description,
            parentTransactionId: outgoing.Id);
        db.Transactions.Add(incoming);
        incoming.Complete(dateTime.Now, to.Balance);

        // Kasa etkilenmez: borç bir sahipten diğerine geçer.
        await ledger.CreateJournalEntryAsync(new JournalEntryRequest(
            from.AccountCode, to.AccountCode, amount,
            description ?? $"{from.Name} → {to.Name} transfer", JournalEntryType.Transfer,
            DateOnly.FromDateTime(dateTime.Now), from.Currency,
            outgoing.PublicId, outgoing.Id, "wallet", outgoing.Id), cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        return WalletOperationResult.Ok(outgoing.Id, from.Balance);
    }

    public Task<WalletOperationResult> CreditEarningsAsync(
        Guid walletId, long amount, Guid? orderId = null, string? description = null,
        CancellationToken cancellationToken = default) =>
        DepositAsync(walletId, amount, "earning", description ?? "Sefer hakedişi",
            ChartOfAccounts.Cash, orderId, orderId is null ? null : "order", cancellationToken);

    public Task<WalletOperationResult> PayoutAsync(
        Guid walletId, long amount, string? description = null, CancellationToken cancellationToken = default) =>
        WithdrawAsync(walletId, amount, "payout", description ?? "Hakediş ödemesi",
            ChartOfAccounts.Bank, cancellationToken: cancellationToken);

    public async Task<long> RecalculateBalanceAsync(Guid walletId, CancellationToken cancellationToken = default)
    {
        var wallet = await db.LedgerWallets.FirstOrDefaultAsync(w => w.Id == walletId, cancellationToken);
        if (wallet is null) return 0;

        // Yalnızca tamamlanmış işlemler sayılır — bekleyen/başarısız hareketler bakiyeye girmez.
        var credits = await db.Transactions
            .Where(t => t.WalletId == walletId && t.Status == TransactionStatus.Completed
                        && t.Direction == TransactionDirection.Credit)
            .SumAsync(t => (long?)t.Amount, cancellationToken) ?? 0;

        var debits = await db.Transactions
            .Where(t => t.WalletId == walletId && t.Status == TransactionStatus.Completed
                        && t.Direction == TransactionDirection.Debit)
            .SumAsync(t => (long?)t.Amount, cancellationToken) ?? 0;

        var balance = credits - debits;
        wallet.SetBalance(balance);
        await db.SaveChangesAsync(cancellationToken);
        return balance;
    }
}
