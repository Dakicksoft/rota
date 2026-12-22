using Rota.Domain.Entities;

namespace Rota.Tests.Ledger;

[TestFixture]
public sealed class WalletTests
{
    private static LedgerWallet NewWallet(long initialBalance = 0)
    {
        var wallet = LedgerWallet.Create(Guid.CreateVersion7(), "driver", "Ana Cüzdan");
        if (initialBalance > 0) wallet.Credit(initialBalance);
        return wallet;
    }

    [Test]
    public void Credit_increases_balance()
    {
        var wallet = NewWallet();

        Assert.Multiple(() =>
        {
            Assert.That(wallet.Credit(25_000), Is.True);
            Assert.That(wallet.Balance, Is.EqualTo(25_000));
        });
    }

    [Test]
    public void Debit_beyond_balance_is_rejected()
    {
        var wallet = NewWallet(10_000);

        Assert.Multiple(() =>
        {
            Assert.That(wallet.Debit(10_001), Is.False, "Bakiyeden fazla çekim reddedilmeli.");
            Assert.That(wallet.Balance, Is.EqualTo(10_000), "Reddedilen çekim bakiyeyi değiştirmemeli.");
        });
    }

    [Test]
    public void Balance_never_goes_negative()
    {
        var wallet = NewWallet(5_000);

        wallet.Debit(5_000);
        wallet.Debit(1);

        Assert.That(wallet.Balance, Is.Zero);
    }

    [Test]
    public void Frozen_wallet_accepts_credits_but_blocks_debits()
    {
        var wallet = NewWallet(10_000);
        wallet.Freeze();

        Assert.Multiple(() =>
        {
            Assert.That(wallet.Credit(5_000), Is.True, "Donmuş cüzdana para girişi serbest.");
            Assert.That(wallet.Debit(1_000), Is.False, "Donmuş cüzdandan çekim engellenir.");
            Assert.That(wallet.Balance, Is.EqualTo(15_000));
        });
    }

    [Test]
    public void Closed_wallet_blocks_both_directions()
    {
        var wallet = NewWallet(10_000);
        wallet.Close();

        Assert.Multiple(() =>
        {
            Assert.That(wallet.Credit(1_000), Is.False);
            Assert.That(wallet.Debit(1_000), Is.False);
            Assert.That(wallet.Balance, Is.EqualTo(10_000));
        });
    }

    [Test]
    public void Unfreeze_restores_debits()
    {
        var wallet = NewWallet(10_000);
        wallet.Freeze();
        wallet.Unfreeze();

        Assert.That(wallet.Debit(4_000), Is.True);
    }

    [Test]
    public void Wallet_account_code_lives_under_other_payables()
    {
        var wallet = NewWallet();

        Assert.That(wallet.AccountCode, Does.StartWith(ChartOfAccounts.OtherPayables + "."));
    }

    [Test]
    public void Transaction_rejects_non_positive_amount()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Transaction.Create(0, TransactionDirection.Credit, "deposit"));
    }

    [Test]
    public void Completing_a_transaction_records_balance_after()
    {
        var at = new DateTime(2026, 4, 1, 9, 0, 0, DateTimeKind.Utc);
        var transaction = Transaction.Create(7_500, TransactionDirection.Credit, "earning");

        transaction.Complete(at, balanceAfter: 42_500);

        Assert.Multiple(() =>
        {
            Assert.That(transaction.Status, Is.EqualTo(TransactionStatus.Completed));
            Assert.That(transaction.SettledAt, Is.EqualTo(at));
            Assert.That(transaction.BalanceAfter, Is.EqualTo(42_500));
        });
    }
}
