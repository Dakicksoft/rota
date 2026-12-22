using Rota.Domain.Common;
using Rota.Domain.Enums;

namespace Rota.Domain.Entities;

/// <summary>Cüzdan durumu.</summary>
public enum WalletStatus
{
    /// <summary>Normal — hem alacak hem borç hareketine açık.</summary>
    Active = 0,

    /// <summary>Donmuş — <b>alacak</b> (para girişi) kabul edilir, <b>borç</b> (çekim) engellenir.</summary>
    Frozen = 1,

    /// <summary>Kapalı — hiçbir hareket kabul edilmez.</summary>
    Closed = 2,
}

/// <summary>İşlem yönü.</summary>
public enum TransactionDirection
{
    /// <summary>Para girişi (cüzdan bakiyesi artar).</summary>
    Credit = 0,

    /// <summary>Para çıkışı (cüzdan bakiyesi azalır).</summary>
    Debit = 1,
}

/// <summary>İşlem durumu.</summary>
public enum TransactionStatus
{
    Pending = 0,
    Completed = 1,
    Failed = 2,
    Reversed = 3,
}

/// <summary>
/// Dijital cüzdan (Fleetbase Ledger <c>Wallet</c>). Sürücü hakedişi, müşteri bakiyesi veya şirket
/// operasyon kasası olabilir (<see cref="SubjectType"/> polimorfik). Muhasebede her cüzdan bir
/// <b>pasif</b> (borç) hesabıdır: para şirkete girer ama sahibine aittir.
///
/// <para><b>Değişmez kural:</b> bakiye asla doğrudan değiştirilmez — her hareket bir
/// <see cref="Transaction"/> ve ona bağlı bir <see cref="LedgerJournal"/> üretir.</para>
/// </summary>
public sealed class LedgerWallet : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Cüzdan sahibi (sürücü, müşteri/contact veya şirketin kendisi).</summary>
    public Guid SubjectId { get; private set; }

    /// <summary>Sahip tipi: <c>driver</c> | <c>contact</c> | <c>company</c>.</summary>
    public string SubjectType { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }

    /// <summary>Bakiye (kuruş). Yalnızca <c>WalletService</c> üzerinden hareket eder.</summary>
    public long Balance { get; private set; }

    public string Currency { get; private set; } = "TRY";
    public WalletStatus Status { get; private set; } = WalletStatus.Active;

    private LedgerWallet() { }

    public static LedgerWallet Create(
        Guid subjectId, string subjectType, string name, string currency = "TRY", string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subjectType);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new LedgerWallet
        {
            PublicId = PublicIdGenerator.New("wallet"),
            SubjectId = subjectId,
            SubjectType = subjectType.Trim().ToLowerInvariant(),
            Name = name.Trim(),
            Description = description?.Trim(),
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
        };
    }

    /// <summary>Cüzdanın muhasebe hesabı kodu — her cüzdan kendi alt hesabını taşır (336 altında).</summary>
    public string AccountCode => $"{ChartOfAccounts.OtherPayables}.{PublicId}";

    /// <summary>Para girişi. Donmuş cüzdan girişi kabul eder; kapalı cüzdan etmez.</summary>
    public bool Credit(long amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        if (Status == WalletStatus.Closed) return false;

        Balance += amount;
        return true;
    }

    /// <summary>
    /// Para çıkışı. Yetersiz bakiyede, donmuş veya kapalı cüzdanda reddeder — bakiye asla
    /// negatife düşmez.
    /// </summary>
    public bool Debit(long amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        if (Status != WalletStatus.Active || amount > Balance) return false;

        Balance -= amount;
        return true;
    }

    public void Freeze() => Status = WalletStatus.Frozen;
    public void Unfreeze() => Status = WalletStatus.Active;
    public void Close() => Status = WalletStatus.Closed;

    /// <summary>Mutabakat sonrası bakiyeyi yazar (işlemlerden yeniden hesaplanmış).</summary>
    public void SetBalance(long balance) => Balance = balance;
}

/// <summary>
/// Para hareketi kaydı (Fleetbase çekirdek <c>Transaction</c>). Cüzdan hareketleri, fatura
/// tahsilatları ve geçit ödemeleri burada izlenir; her tamamlanmış işlemin bir yevmiye karşılığı
/// vardır. Kayıt değiştirilmez — iptal, ters kayıtla yapılır.
/// </summary>
public sealed class Transaction : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>İşlemin ait olduğu cüzdan (cüzdan dışı işlemlerde null).</summary>
    public Guid? WalletId { get; private set; }

    public TransactionDirection Direction { get; private set; }
    public TransactionStatus Status { get; private set; } = TransactionStatus.Pending;

    /// <summary>Tutar (kuruş).</summary>
    public long Amount { get; private set; }

    public string Currency { get; private set; } = "TRY";

    /// <summary>İşlem sonrası cüzdan bakiyesi (kuruş) — denetim izi.</summary>
    public long? BalanceAfter { get; private set; }

    /// <summary>İşlem türü: <c>deposit</c>/<c>withdrawal</c>/<c>transfer_in</c>/<c>transfer_out</c>/<c>earning</c>/<c>payout</c>/<c>invoice_payment</c>.</summary>
    public string Type { get; private set; } = null!;

    public string? Description { get; private set; }
    public string? Reference { get; private set; }

    /// <summary>Kaynak belge (fatura, sipariş, checkout) kimliği ve türü.</summary>
    public Guid? SourceId { get; private set; }
    public string? SourceType { get; private set; }

    /// <summary>Transfer/iade eşleştirmesi için üst işlem.</summary>
    public Guid? ParentTransactionId { get; private set; }

    public string? PaymentMethod { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTime? SettledAt { get; private set; }
    public string? Meta { get; private set; }

    private Transaction() { }

    public static Transaction Create(
        long amount, TransactionDirection direction, string type, Guid? walletId = null,
        string currency = "TRY", string? description = null, string? reference = null,
        Guid? sourceId = null, string? sourceType = null, Guid? parentTransactionId = null,
        string? paymentMethod = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        ArgumentException.ThrowIfNullOrWhiteSpace(type);

        return new Transaction
        {
            PublicId = PublicIdGenerator.New("txn"),
            Amount = amount,
            Direction = direction,
            Type = type.Trim().ToLowerInvariant(),
            WalletId = walletId,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            Description = description?.Trim(),
            Reference = reference?.Trim(),
            SourceId = sourceId,
            SourceType = sourceType?.Trim().ToLowerInvariant(),
            ParentTransactionId = parentTransactionId,
            PaymentMethod = paymentMethod?.Trim(),
        };
    }

    public void Complete(DateTime at, long? balanceAfter = null)
    {
        Status = TransactionStatus.Completed;
        SettledAt = at;
        BalanceAfter = balanceAfter;
    }

    public void Fail(string? reason)
    {
        Status = TransactionStatus.Failed;
        FailureReason = reason?.Trim();
    }

    public void Reverse() => Status = TransactionStatus.Reversed;
}
