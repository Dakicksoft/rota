using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Avansın durumu.</summary>
public enum CashAdvanceStatus
{
    /// <summary>Verildi, henüz mahsup edilmedi.</summary>
    Open = 0,

    /// <summary>Kısmen mahsup edildi.</summary>
    PartiallySettled = 1,

    /// <summary>Tamamı mahsup edildi ya da iade alındı.</summary>
    Closed = 2,
}

/// <summary>
/// Personel/sürücü avansı — yol avansı.
///
/// <para><b>Neden ayrı kayıt:</b> nakliyede sürücüye sefer öncesi para verilir; yakıt,
/// geçiş ve yemek oradan harcanır. Bu para gider değildir, personelden alacaktır (196).
/// Gidere dönüşmesi ancak masraf fişiyle mahsup edildiğinde olur. Avans takip edilmezse
/// sürücüye verilen para ya iki kez giderleşir ya da hiç kapanmaz.</para>
/// </summary>
public sealed class CashAdvance : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial, IVersioned
{
    /// <summary>
    /// İyimser kilit sürümü. Kaydetme sırasında interceptor artırır; iki eşzamanlı
    /// güncellemeden ikincisi <c>DbUpdateConcurrencyException</c> alır ve sessizce
    /// üzerine yazamaz.
    /// </summary>
    public int Version { get; set; }

    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Avans numarası (<c>AVN-2026-0001</c>).</summary>
    public string Number { get; private set; } = null!;

    public Guid? DriverId { get; private set; }
    public Guid? UserId { get; private set; }

    /// <summary>Kime verildiği — ekranda gösterilecek ad.</summary>
    public string HolderName { get; private set; } = null!;

    /// <summary>Sefere bağlı yol avansıysa sefer kaydı.</summary>
    public Guid? ManifestId { get; private set; }

    public DateOnly IssuedOn { get; private set; }

    /// <summary>Verilen tutar (kuruş).</summary>
    public long Amount { get; private set; }

    /// <summary>Masraf fişleriyle mahsup edilen tutar (kuruş).</summary>
    public long SettledAmount { get; private set; }

    /// <summary>Nakden iade alınan tutar (kuruş).</summary>
    public long RefundedAmount { get; private set; }

    public string Currency { get; private set; } = "TRY";
    public CashAdvanceStatus Status { get; private set; } = CashAdvanceStatus.Open;

    /// <summary>Ödemenin çıktığı hesap: 100 Kasa ya da 102 Bankalar.</summary>
    public string SourceAccountCode { get; private set; } = ChartOfAccounts.Cash;

    public string? Notes { get; private set; }
    public DateTime? ClosedAt { get; private set; }

    private CashAdvance() { }

    public static CashAdvance Create(
        string number, string holderName, long amount, DateOnly issuedOn,
        Guid? driverId = null, Guid? userId = null, Guid? manifestId = null,
        string? sourceAccountCode = null, string currency = "TRY", string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(holderName);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);

        return new CashAdvance
        {
            PublicId = PublicIdGenerator.New("advance"),
            Number = number.Trim(),
            HolderName = holderName.Trim(),
            Amount = amount,
            IssuedOn = issuedOn,
            DriverId = driverId,
            UserId = userId,
            ManifestId = manifestId,
            SourceAccountCode = string.IsNullOrWhiteSpace(sourceAccountCode)
                ? ChartOfAccounts.Cash
                : sourceAccountCode.Trim(),
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            Notes = notes?.Trim(),
        };
    }

    /// <summary>Henüz kapanmamış tutar (kuruş).</summary>
    public long Outstanding => Amount - SettledAmount - RefundedAmount;

    /// <summary>
    /// Masraf fişini avanstan düşer. Kalandan fazlası mahsup edilemez — aksi hâlde
    /// personelden alacak negatife düşer ve 196 anlamsızlaşır.
    /// </summary>
    public bool Settle(long amount, DateTime at)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        if (amount > Outstanding) return false;

        SettledAmount += amount;
        UpdateStatus(at);
        return true;
    }

    /// <summary>Mahsubu geri alır — reddedilen ya da düzeltilen fiş için.</summary>
    public void ReverseSettlement(long amount)
    {
        SettledAmount = Math.Max(0, SettledAmount - amount);

        if (Status == CashAdvanceStatus.Closed && Outstanding > 0)
        {
            Status = SettledAmount + RefundedAmount > 0
                ? CashAdvanceStatus.PartiallySettled
                : CashAdvanceStatus.Open;

            ClosedAt = null;
        }
    }

    /// <summary>Harcanmayan avansı nakden geri alır.</summary>
    public bool Refund(long amount, DateTime at)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        if (amount > Outstanding) return false;

        RefundedAmount += amount;
        UpdateStatus(at);
        return true;
    }

    private void UpdateStatus(DateTime at)
    {
        if (Outstanding == 0)
        {
            Status = CashAdvanceStatus.Closed;
            ClosedAt = at;
            return;
        }

        Status = SettledAmount + RefundedAmount > 0
            ? CashAdvanceStatus.PartiallySettled
            : CashAdvanceStatus.Open;
    }

    public static string Label(CashAdvanceStatus status) => status switch
    {
        CashAdvanceStatus.Open => "Açık",
        CashAdvanceStatus.PartiallySettled => "Kısmen mahsup",
        CashAdvanceStatus.Closed => "Kapandı",
        _ => status.ToString(),
    };
}
