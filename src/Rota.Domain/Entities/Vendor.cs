using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Tedarikçi/taşıyıcı (Fleetbase <c>Vendor</c>) — sipariş kolaylaştırıcısı ya da müşterisi olabilir.
/// Adres (<see cref="PlaceId"/>), iş kimliği (<see cref="BusinessId"/> = VKN). Şirkete bağlıdır.
/// Üçüncü-taraf entegrasyon (IntegratedVendor / Lalamove) Faz 9'a ertelendi.
/// </summary>
public sealed class Vendor : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string? Type { get; private set; }
    public string Status { get; private set; } = "active";
    public string? Email { get; private set; }
    public string? Phone { get; private set; }
    public string? Website { get; private set; }
    public string? BusinessId { get; private set; }   // VKN
    public Guid? PlaceId { get; private set; }
    public string? Notes { get; private set; }

    private Vendor() { }


    // ── Vergi kimliği ───────────────────────────────────────────────────────────

    /// <summary>
    /// VKN (10 hane) ya da TCKN (11 hane). Form Ba/Bs bildirimi cari bazında vergi
    /// numarasıyla verilir; numarası olmayan cari bildirime giremez.
    /// </summary>
    public string? TaxNumber { get; private set; }

    public string? TaxOffice { get; private set; }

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

    public static Vendor Create(
        string name, string? type = null, string? email = null, string? phone = null,
        string? website = null, string? businessId = null, Guid? placeId = null, string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new Vendor
        {
            PublicId = PublicIdGenerator.New("vendor"),
            Name = name.Trim(),
            Type = type?.Trim(),
            Email = email?.Trim(),
            Phone = phone?.Trim(),
            Website = website?.Trim(),
            BusinessId = businessId?.Trim(),
            PlaceId = placeId,
            Notes = notes?.Trim(),
            Status = "active",
        };
    }

    public void Update(string name, string? type, string? email, string? phone, string? website, string? businessId, Guid? placeId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Type = type?.Trim();
        Email = email?.Trim();
        Phone = phone?.Trim();
        Website = website?.Trim();
        BusinessId = businessId?.Trim();
        PlaceId = placeId;
        Notes = notes?.Trim();
    }

    public void SetStatus(string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        Status = status.Trim().ToLowerInvariant();
    }
}
