using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>
/// Harici referansın türü — hangi sistemin numarası olduğu.
/// </summary>
public enum OrderReferenceType
{
    /// <summary>Müşterinin kendi sipariş numarası. Telefonda en çok bu söylenir.</summary>
    CustomerOrder = 0,

    /// <summary>Satınalma sipariş numarası (PO).</summary>
    PurchaseOrder = 1,

    /// <summary>EDI mesaj kimliği.</summary>
    Edi = 2,

    /// <summary>Depo yönetim sistemi referansı.</summary>
    Wms = 3,

    /// <summary>Müşterinin ERP kaydı.</summary>
    Erp = 4,

    /// <summary>Konşimento numarası.</summary>
    Bol = 5,

    /// <summary>Konteyner numarası.</summary>
    Container = 6,

    /// <summary>Dış sistemde üretilmiş irsaliye numarası.</summary>
    Waybill = 7,

    Other = 99,
}

/// <summary>
/// Siparişe bağlı harici referans numarası.
///
/// <para><b>Neden gerekli:</b> müşteri arayıp "12345 no'lu siparişim nerede" dediğinde
/// aradığı numara bizim <c>PublicId</c>'miz değil, kendi sistemindeki numaradır. Bu
/// numarayı tutmayan sistemde operatör siparişi tarih ve adresten bulmaya çalışır.</para>
///
/// <para>Ayrı tablo çünkü bir siparişin birden çok referansı olur: müşterinin sipariş
/// numarası, PO'su, EDI kimliği ve konteyner numarası aynı anda bulunabilir.</para>
/// </summary>
public sealed class OrderReference : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public Guid OrderId { get; private set; }

    public OrderReferenceType Type { get; private set; }

    /// <summary>Kullanıcının girdiği hâli — ekranda ve belgede böyle görünür.</summary>
    public string Value { get; private set; } = null!;

    /// <summary>
    /// Arama için sadeleştirilmiş hâl: büyük harf, harf ve rakam dışındaki her şey atılmış.
    /// Müşteri "SIP-12345" yazdığı numarayı telefonda "sip 12345" diye söyler.
    /// </summary>
    public string NormalizedValue { get; private set; } = null!;

    /// <summary>Numaranın geldiği sistem/kanal — birden çok müşteri entegrasyonunda ayırt eder.</summary>
    public string? Source { get; private set; }

    private OrderReference() { }

    public static OrderReference Create(
        Guid orderId, OrderReferenceType type, string value, string? source = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        var trimmed = value.Trim();
        var normalized = Normalize(trimmed);

        if (normalized.Length == 0)
            throw new ArgumentException("Referans en az bir harf ya da rakam içermeli.", nameof(value));

        return new OrderReference
        {
            OrderId = orderId,
            Type = type,
            Value = trimmed,
            NormalizedValue = normalized,
            Source = source?.Trim(),
        };
    }

    /// <summary>
    /// Arama anahtarı: büyütür, Türkçe harfleri sadeleştirir, harf/rakam dışındakileri atar.
    /// Böylece "SIP-12345", "sip 12345" ve "Sip/12345" aynı anahtara düşer.
    ///
    /// <para><b>Neden aksan sadeleştirmesi şart:</b> Türkçe kurallarıyla büyütmek "sip"i
    /// "SİP" yapar, "SIP" ise "SIP" kalır — aynı numara iki farklı anahtara düşer ve
    /// müşterinin aradığı sipariş bulunamaz.</para>
    /// </summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var upper = value.Trim().ToUpperInvariant();

        return new string(upper
            .Where(char.IsLetterOrDigit)
            .Select(c => c switch
            {
                'İ' => 'I',
                'Ş' => 'S',
                'Ğ' => 'G',
                'Ü' => 'U',
                'Ö' => 'O',
                'Ç' => 'C',
                _ => c,
            })
            .ToArray());
    }

    public static string Label(OrderReferenceType type) => type switch
    {
        OrderReferenceType.CustomerOrder => "Müşteri sipariş no",
        OrderReferenceType.PurchaseOrder => "Satınalma no (PO)",
        OrderReferenceType.Edi => "EDI kimliği",
        OrderReferenceType.Wms => "Depo (WMS) referansı",
        OrderReferenceType.Erp => "ERP kaydı",
        OrderReferenceType.Bol => "Konşimento no",
        OrderReferenceType.Container => "Konteyner no",
        OrderReferenceType.Waybill => "İrsaliye no",
        _ => "Diğer",
    };
}
