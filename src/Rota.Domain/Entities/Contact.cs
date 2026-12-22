using Rota.Domain.Common;
using Rota.Domain.Credit;

namespace Rota.Domain.Entities;

/// <summary>
/// Kişi (Fleetbase <c>Contact</c>) — müşteri veya tedarikçi personeli olabilir. Müşteri =
/// <see cref="Type"/> "customer" (Fleetbase'de Customer, Contact'ın ince uzantısıdır). Adres
/// (<see cref="PlaceId"/>) ve opsiyonel portal kullanıcı bağı (<see cref="UserId"/>). Şirkete bağlıdır.
/// </summary>
public sealed class Contact : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string? Title { get; private set; }
    public string? Email { get; private set; }
    public string? Phone { get; private set; }
    public string Type { get; private set; } = "contact";   // "contact" | "customer"
    public string Status { get; private set; } = "active";
    public Guid? PlaceId { get; private set; }
    public Guid? UserId { get; private set; }
    public string? Notes { get; private set; }

    // ── Cari risk (vadeli çalışan müşteri) ──────────────────────────────────
    /// <summary>
    /// Kredi limiti (kuruş). null ise limitsiz — peşin çalışan müşteride limit
    /// tanımlamanın anlamı yok.
    /// </summary>
    public long? CreditLimit { get; private set; }

    /// <summary>Vade günü (fatura tarihinden itibaren). null ise peşin.</summary>
    public int? PaymentTermDays { get; private set; }

    public BillingStatus BillingStatus { get; private set; } = BillingStatus.Current;

    /// <summary>Cari neden bloke edildi — operasyona gösterilir.</summary>
    public string? CreditHoldReason { get; private set; }

    public DateTime? CreditReviewedAt { get; private set; }

    private Contact() { }

    public static Contact Create(
        string name, string type = "contact", string? email = null, string? phone = null,
        string? title = null, Guid? placeId = null, string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new Contact
        {
            PublicId = PublicIdGenerator.New("contact"),
            Name = name.Trim(),
            Type = string.IsNullOrWhiteSpace(type) ? "contact" : type.Trim().ToLowerInvariant(),
            Email = email?.Trim(),
            Phone = phone?.Trim(),
            Title = title?.Trim(),
            PlaceId = placeId,
            Notes = notes?.Trim(),
            Status = "active",
        };
    }

    public void Update(string name, string? title, string? email, string? phone, Guid? placeId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Title = title?.Trim();
        Email = email?.Trim();
        Phone = phone?.Trim();
        PlaceId = placeId;
        Notes = notes?.Trim();
    }

    public void SetType(string type)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        Type = type.Trim().ToLowerInvariant();
    }

    public void SetStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        Status = status.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Cari risk ayarlarını günceller. Bloke dışına çıkarken gerekçe temizlenir; eski
    /// gerekçenin ekranda kalması "hâlâ bloke mi" sorusunu doğurur.
    /// </summary>

    // ── Vergi kimliği ───────────────────────────────────────────────────────────

    /// <summary>
    /// VKN (10 hane) ya da TCKN (11 hane). Form Ba/Bs bildirimi cari bazında vergi
    /// numarasıyla verilir; numarası olmayan cari bildirime giremez.
    /// </summary>
    public string? TaxNumber { get; private set; }

    public string? TaxOffice { get; private set; }

    // ── KDV tevkifatı ───────────────────────────────────────────────────────────

    /// <summary>
    /// Bu cariye kesilen faturalarda uygulanacak tevkifat kodu. Belirlenmiş alıcı olmak
    /// carinin özelliğidir, faturanın değil; her fatura kesiminde operatörün hatırlamasını
    /// beklemek tevkifatın en sık atlandığı yerdir.
    /// </summary>
    public string? WithholdingCode { get; private set; }

    /// <summary>Tevkifat oranının payı (2/10'daki 2). Sıfır ise bu cariye tevkifat uygulanmaz.</summary>
    public int WithholdingNumerator { get; private set; }

    public int WithholdingDenominator { get; private set; }

    /// <summary>Carinin varsayılan tevkifatını belirler.</summary>
    public void SetWithholding(string? code, int numerator, int denominator)
    {
        if (!Rota.Domain.Ledger.VatWithholding.IsValidRate(numerator, denominator))
            throw new ArgumentException("Tevkifat oranı geçersiz.", nameof(numerator));

        WithholdingCode = string.IsNullOrWhiteSpace(code) ? null : code.Trim();
        WithholdingNumerator = numerator;
        WithholdingDenominator = denominator;
    }

    /// <summary>Vergi kimliğini belirler; boşluk ve tire ayıklanır.</summary>
    public void SetTaxIdentity(string? taxNumber, string? taxOffice)
    {
        TaxNumber = NormalizeTaxNumber(taxNumber);
        TaxOffice = string.IsNullOrWhiteSpace(taxOffice) ? null : taxOffice.Trim();
    }

    /// <summary>Karşılaştırma ve bildirim için yalnızca rakamlar tutulur.</summary>
    public static string? NormalizeTaxNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var digits = new string(value.Where(char.IsDigit).ToArray());
        return digits.Length is 10 or 11 ? digits : null;
    }

    public void SetCreditTerms(
        long? creditLimit, int? paymentTermDays, BillingStatus billingStatus,
        string? holdReason, DateTime? reviewedAt = null)
    {
        if (creditLimit is { } limit) ArgumentOutOfRangeException.ThrowIfNegative(limit);
        if (paymentTermDays is { } days) ArgumentOutOfRangeException.ThrowIfNegative(days);

        CreditLimit = creditLimit;
        PaymentTermDays = paymentTermDays;
        BillingStatus = billingStatus;
        CreditHoldReason = billingStatus is BillingStatus.OnHold or BillingStatus.Blacklisted
            ? holdReason?.Trim()
            : null;
        CreditReviewedAt = reviewedAt;
    }

    public bool IsCustomer => Type == "customer";
}
