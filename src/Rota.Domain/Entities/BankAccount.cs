using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Ekstre satırının eşleşme durumu.</summary>
public enum BankMatchStatus
{
    /// <summary>Henüz eşleştirilmedi — muhasebeye yazılmadı.</summary>
    Unmatched = 0,

    /// <summary>Motor önerdi, kullanıcı onaylamadı.</summary>
    Suggested = 1,

    /// <summary>Eşleştirildi ve muhasebeleşti.</summary>
    Matched = 2,

    /// <summary>Eşleşmesi olmayan hareket — banka masrafı, faiz, virman.</summary>
    Ignored = 3,
}

/// <summary>
/// Banka hesabı.
///
/// <para>Kasa/cüzdan hareketi <see cref="LedgerWallet"/> ile tutuluyordu ama banka hesabı
/// tanımı yoktu: gelen ödemenin hangi hesaba düştüğü ve hangi faturayı kapattığı elle
/// işleniyordu. Elle işlenen her satır hata riskidir.</para>
/// </summary>
public sealed class BankAccount : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial, IVersioned
{
    /// <summary>
    /// İyimser kilit sürümü. Kaydetme sırasında interceptor artırır; iki eşzamanlı
    /// güncellemeden ikincisi <c>DbUpdateConcurrencyException</c> alır ve sessizce
    /// üzerine yazamaz.
    /// </summary>
    public int Version { get; set; }

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string BankName { get; private set; } = null!;
    public string? Branch { get; private set; }

    /// <summary>IBAN — normalleştirilmiş (boşluksuz, büyük harf).</summary>
    public string? Iban { get; private set; }

    public string? AccountNumber { get; private set; }
    public string Currency { get; private set; } = "TRY";

    /// <summary>
    /// Tekdüzen hesap kodu. Birden çok banka hesabı 102'nin alt hesaplarına ayrılabilir;
    /// verilmezse 102 kullanılır.
    /// </summary>
    public string LedgerAccountCode { get; private set; } = ChartOfAccounts.Bank;

    /// <summary>Ekstreden hesaplanan güncel bakiye (kuruş).</summary>
    public long Balance { get; private set; }

    public DateOnly? LastStatementDate { get; private set; }
    public bool IsActive { get; private set; } = true;

    private BankAccount() { }

    public static BankAccount Create(
        string name, string bankName, string? branch = null, string? iban = null,
        string? accountNumber = null, string? currency = null,
        string? ledgerAccountCode = null, long openingBalance = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(bankName);

        return new BankAccount
        {
            PublicId = PublicIdGenerator.New("bank"),
            Name = name.Trim(),
            BankName = bankName.Trim(),
            Branch = branch?.Trim(),
            Iban = NormalizeIban(iban),
            AccountNumber = accountNumber?.Trim(),
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            LedgerAccountCode = string.IsNullOrWhiteSpace(ledgerAccountCode)
                ? ChartOfAccounts.Bank
                : ledgerAccountCode.Trim(),
            Balance = openingBalance,
        };
    }

    public void Update(string name, string bankName, string? branch, string? iban, string? accountNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(bankName);

        Name = name.Trim();
        BankName = bankName.Trim();
        Branch = branch?.Trim();
        Iban = NormalizeIban(iban);
        AccountNumber = accountNumber?.Trim();
    }

    public void SetActive(bool active) => IsActive = active;

    /// <summary>Ekstre işlendikçe bakiye ve son ekstre tarihi ilerler.</summary>
    public void ApplyStatement(long netAmount, DateOnly statementDate)
    {
        Balance += netAmount;

        if (LastStatementDate is null || statementDate > LastStatementDate)
            LastStatementDate = statementDate;
    }

    /// <summary>IBAN karşılaştırması boşluk ve küçük harf farkını yok sayar.</summary>
    public static string? NormalizeIban(string? iban)
    {
        if (string.IsNullOrWhiteSpace(iban)) return null;

        var normalized = new string(iban.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return normalized.Length == 0 ? null : normalized;
    }
}

/// <summary>
/// Banka ekstresindeki tek hareket.
///
/// <para>Hareket kaydı değiştirilmez: banka ne yazdıysa odur. Eşleştirme ayrı alanlarda
/// tutulur ki geri alınabilsin.</para>
/// </summary>
public sealed class BankTransaction : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid BankAccountId { get; private set; }

    public DateOnly TransactionDate { get; private set; }
    public string Description { get; private set; } = null!;

    /// <summary>Bankanın verdiği referans/dekont numarası.</summary>
    public string? Reference { get; private set; }

    /// <summary>İşaretli tutar: artı gelen, eksi giden (kuruş).</summary>
    public long Amount { get; private set; }

    /// <summary>İşlem sonrası bakiye — bankadan geliyorsa mutabakatta kullanılır.</summary>
    public long? BalanceAfter { get; private set; }

    /// <summary>
    /// Mükerrer içe aktarmayı engelleyen parmak izi: hesap + tarih + tutar + açıklama.
    /// Aynı ekstre iki kez yüklenirse satırlar çoğalmamalı.
    /// </summary>
    public string Fingerprint { get; private set; } = null!;

    public BankMatchStatus MatchStatus { get; private set; } = BankMatchStatus.Unmatched;

    /// <summary>Eşleşilen kayıt (fatura, hakediş, çek).</summary>
    public Guid? MatchedId { get; private set; }
    public string? MatchedType { get; private set; }
    public string? MatchNote { get; private set; }
    public DateTime? MatchedAt { get; private set; }

    private BankTransaction() { }

    public static BankTransaction Create(
        Guid bankAccountId, DateOnly transactionDate, string description, long amount,
        string? reference = null, long? balanceAfter = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);

        if (amount == 0)
            throw new ArgumentException("Sıfır tutarlı hareket olmaz.", nameof(amount));

        return new BankTransaction
        {
            BankAccountId = bankAccountId,
            TransactionDate = transactionDate,
            Description = description.Trim(),
            Reference = reference?.Trim(),
            Amount = amount,
            BalanceAfter = balanceAfter,
            Fingerprint = BuildFingerprint(bankAccountId, transactionDate, amount, description),
        };
    }

    public void Match(Guid targetId, string targetType, DateTime at, string? note = null)
    {
        MatchedId = targetId;
        MatchedType = targetType.Trim().ToLowerInvariant();
        MatchStatus = BankMatchStatus.Matched;
        MatchNote = note?.Trim();
        MatchedAt = at;
    }

    /// <summary>Motorun önerisi — kullanıcı onaylayana kadar muhasebeye yazılmaz.</summary>
    public void Suggest(Guid targetId, string targetType, string? note = null)
    {
        if (MatchStatus == BankMatchStatus.Matched) return;

        MatchedId = targetId;
        MatchedType = targetType.Trim().ToLowerInvariant();
        MatchStatus = BankMatchStatus.Suggested;
        MatchNote = note?.Trim();
    }

    public void Unmatch()
    {
        MatchedId = null;
        MatchedType = null;
        MatchStatus = BankMatchStatus.Unmatched;
        MatchNote = null;
        MatchedAt = null;
    }

    /// <summary>Banka masrafı, faiz, virman — eşleşecek belgesi yoktur.</summary>
    public void Ignore(string reason)
    {
        MatchStatus = BankMatchStatus.Ignored;
        MatchNote = reason?.Trim();
        MatchedId = null;
        MatchedType = null;
    }

    public bool IsIncoming => Amount > 0;

    public static string BuildFingerprint(
        Guid bankAccountId, DateOnly date, long amount, string description)
    {
        var normalized = new string(description.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        return $"{bankAccountId:N}|{date:yyyyMMdd}|{amount}|{normalized}";
    }

    public static string Label(BankMatchStatus status) => status switch
    {
        BankMatchStatus.Unmatched => "Eşleşmedi",
        BankMatchStatus.Suggested => "Öneri var",
        BankMatchStatus.Matched => "Eşleşti",
        BankMatchStatus.Ignored => "Yok sayıldı",
        _ => status.ToString(),
    };
}
