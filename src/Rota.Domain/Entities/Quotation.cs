using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>Kurumsal fiyat teklifinin durumu.</summary>
public enum QuotationStatus
{
    /// <summary>Hazırlanıyor; müşteri görmedi.</summary>
    Draft = 0,

    /// <summary>Müşteriye gönderildi, cevap bekleniyor.</summary>
    Sent = 1,

    /// <summary>Müşteri kabul etti; siparişe/sözleşmeye dönüşebilir.</summary>
    Accepted = 2,

    /// <summary>Müşteri reddetti — kayıp nedeni kaydedilir.</summary>
    Rejected = 3,

    /// <summary>Geçerlilik süresi cevapsız doldu.</summary>
    Expired = 4,

    /// <summary>
    /// Yerine yeni sürüm çıkarıldı. Eski sürüm silinmez: pazarlık geçmişi hangi
    /// fiyattan başlanıp nereye inildiğini gösterir ve iskonto disiplininin tek kaydıdır.
    /// </summary>
    Superseded = 5,

    /// <summary>Teklif geri çekildi (kapasite yok, müşteri riskli).</summary>
    Withdrawn = 6,
}

/// <summary>Teklifin kaybedilme nedeni — kazanma oranı analizinin girdisi.</summary>
public enum QuotationLossReason
{
    None = 0,

    /// <summary>Fiyat yüksek bulundu.</summary>
    Price = 1,

    /// <summary>Kapasite ya da termin uymadı.</summary>
    Capacity = 2,

    /// <summary>Rakip tercih edildi.</summary>
    Competitor = 3,

    /// <summary>Müşteri işten vazgeçti.</summary>
    Cancelled = 4,

    /// <summary>Cevap alınamadı.</summary>
    NoResponse = 5,

    Other = 99,
}

/// <summary>
/// Kurumsal fiyat teklifi.
///
/// <para><b>Neden gerekli:</b> kurumsal satışın gerçek akışı talep → teklif → pazarlık →
/// kabul → sipariş. Bu zincirin ortası sistem dışındaydı: teklif Excel'de ve e-postada
/// yaşıyordu. Sonuç, iki ölçülemez soru: <i>tekliflerin kaçta kaçı kazanılıyor</i> ve
/// <i>kaybedilenler neden kaybedildi</i>. Mevcut <see cref="ServiceQuote"/> kurye anlık
/// fiyatı için doğru bir kavram ama kurumsal teklifi taşıyamaz — onun durumu, revizyonu
/// ve geçerlilik süresi yok.</para>
///
/// <para><b>Revizyon zinciri:</b> pazarlıkta fiyat değişince teklif <i>güncellenmez</i>,
/// yeni sürüm çıkarılır ve eskisi <see cref="QuotationStatus.Superseded"/> olur. Üzerine
/// yazmak, hangi fiyattan başlanıp nereye inildiğini siler; iskonto disiplininin tek
/// kaydı bu zincirdir.</para>
/// </summary>
public sealed class Quotation : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Teklif numarası (<c>TKF-2026-0001</c>). Revizyonda numara korunur.</summary>
    public string Number { get; private set; } = null!;

    /// <summary>Revizyon sırası; ilk teklif 1.</summary>
    public int Revision { get; private set; } = 1;

    /// <summary>Bu teklifin yerini aldığı önceki sürüm.</summary>
    public Guid? SupersedesId { get; private set; }

    public Guid CustomerId { get; private set; }
    public string CustomerName { get; private set; } = null!;

    public string Title { get; private set; } = null!;

    public QuotationStatus Status { get; private set; } = QuotationStatus.Draft;

    public DateOnly IssueDate { get; private set; }

    /// <summary>
    /// Geçerlilik bitişi. Süresiz teklif, aylar sonra bugünkü maliyetle bağlanmak
    /// demektir; yakıt ve kur değiştiğinde zarar taşıyıcıda kalır.
    /// </summary>
    public DateOnly ValidUntil { get; private set; }

    /// <summary>KDV hariç toplam (kuruş).</summary>
    public long Subtotal { get; private set; }

    public long TaxTotal { get; private set; }

    public long Total { get; private set; }

    public string Currency { get; private set; } = "TRY";

    /// <summary>Tekliften üretilen sözleşme; kabul sonrası dolar.</summary>
    public Guid? ContractId { get; private set; }

    /// <summary>Tekliften doğan ilk sipariş.</summary>
    public Guid? OrderId { get; private set; }

    /// <summary>Fiyatın dayandığı navlun tarifesi; teklif satırları buradan ön-dolduruldu.</summary>
    public Guid? FreightTariffId { get; private set; }

    public DateTime? SentAt { get; private set; }
    public DateTime? RespondedAt { get; private set; }

    public QuotationLossReason LossReason { get; private set; } = QuotationLossReason.None;
    public string? LossNote { get; private set; }

    public string? Terms { get; private set; }
    public string? Notes { get; private set; }

    private Quotation() { }

    public static Quotation Create(
        string number, Guid customerId, string customerName, string title,
        DateOnly issueDate, DateOnly validUntil, string currency = "TRY",
        Guid? freightTariffId = null, string? terms = null, string? notes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentException.ThrowIfNullOrWhiteSpace(customerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        if (validUntil < issueDate)
            throw new ArgumentException(
                "Geçerlilik bitişi düzenleme tarihinden önce olamaz.", nameof(validUntil));

        return new Quotation
        {
            PublicId = PublicIdGenerator.New("quote"),
            Number = number.Trim(),
            CustomerId = customerId,
            CustomerName = customerName.Trim(),
            Title = title.Trim(),
            IssueDate = issueDate,
            ValidUntil = validUntil,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            FreightTariffId = freightTariffId,
            Terms = terms?.Trim(),
            Notes = notes?.Trim(),
        };
    }

    /// <summary>Satırlardan toplamları hesaplar. Yalnızca taslakta değiştirilebilir.</summary>
    public bool Recalculate(IEnumerable<QuotationLine> lines)
    {
        if (Status != QuotationStatus.Draft) return false;

        Subtotal = lines.Sum(l => l.LineTotal);
        TaxTotal = lines.Sum(l => l.TaxAmount);
        Total = Subtotal + TaxTotal;
        return true;
    }

    public bool IsEditable => Status == QuotationStatus.Draft;

    /// <summary>Cevap bekleyen ve süresi dolmamış teklif.</summary>
    public bool IsOpen => Status == QuotationStatus.Sent;

    public bool Send(DateTime at)
    {
        if (Status != QuotationStatus.Draft || Total <= 0) return false;

        Status = QuotationStatus.Sent;
        SentAt = at;
        return true;
    }

    /// <summary>
    /// Müşteri kabul etti. Süresi dolmuş teklif kabul edilemez: fiyat artık geçerli
    /// değil, kabul edilirse eski fiyata bağlanılır.
    /// </summary>
    public bool Accept(DateTime at, DateOnly today)
    {
        if (Status != QuotationStatus.Sent || ValidUntil < today) return false;

        Status = QuotationStatus.Accepted;
        RespondedAt = at;
        return true;
    }

    /// <summary>
    /// Müşteri reddetti. Kayıp nedeni zorunlu: nedeni kaydedilmeyen ret, kazanma oranı
    /// analizini anlamsız kılar — "neden kaybediyoruz" sorusunun tek girdisi budur.
    /// </summary>
    public bool Reject(QuotationLossReason reason, string? note, DateTime at)
    {
        if (Status != QuotationStatus.Sent || reason == QuotationLossReason.None) return false;

        Status = QuotationStatus.Rejected;
        LossReason = reason;
        LossNote = note?.Trim();
        RespondedAt = at;
        return true;
    }

    /// <summary>Geçerlilik süresi cevapsız doldu; gece turu işaretler.</summary>
    public bool ExpireIfDue(DateOnly today)
    {
        if (Status != QuotationStatus.Sent || ValidUntil >= today) return false;

        Status = QuotationStatus.Expired;
        LossReason = QuotationLossReason.NoResponse;
        return true;
    }

    public bool Withdraw(string? reason, DateTime at)
    {
        if (Status is not (QuotationStatus.Draft or QuotationStatus.Sent)) return false;

        Status = QuotationStatus.Withdrawn;
        LossNote = reason?.Trim();
        RespondedAt = at;
        return true;
    }

    /// <summary>Yerine yeni sürüm çıkarıldı.</summary>
    public bool MarkSuperseded()
    {
        if (Status is QuotationStatus.Accepted or QuotationStatus.Superseded) return false;

        Status = QuotationStatus.Superseded;
        return true;
    }

    /// <summary>Bu teklifin revizyonunu kurar; numara korunur, sıra bir artar.</summary>
    public Quotation CreateRevision(DateOnly issueDate, DateOnly validUntil)
    {
        var revision = Create(
            Number, CustomerId, CustomerName, Title, issueDate, validUntil,
            Currency, FreightTariffId, Terms, Notes);

        revision.CompanyId = CompanyId;
        revision.Revision = Revision + 1;
        revision.SupersedesId = Id;

        return revision;
    }

    /// <summary>Kabul edilen teklifi sözleşme ve siparişe bağlar.</summary>
    public void Link(Guid? contractId, Guid? orderId)
    {
        ContractId ??= contractId;
        OrderId ??= orderId;
    }

    public static string Label(QuotationStatus status) => status switch
    {
        QuotationStatus.Draft => "Taslak",
        QuotationStatus.Sent => "Gönderildi",
        QuotationStatus.Accepted => "Kabul edildi",
        QuotationStatus.Rejected => "Reddedildi",
        QuotationStatus.Expired => "Süresi doldu",
        QuotationStatus.Superseded => "Revize edildi",
        QuotationStatus.Withdrawn => "Geri çekildi",
        _ => status.ToString(),
    };

    public static string Label(QuotationLossReason reason) => reason switch
    {
        QuotationLossReason.Price => "Fiyat",
        QuotationLossReason.Capacity => "Kapasite / termin",
        QuotationLossReason.Competitor => "Rakip tercih edildi",
        QuotationLossReason.Cancelled => "Müşteri vazgeçti",
        QuotationLossReason.NoResponse => "Cevap alınamadı",
        QuotationLossReason.Other => "Diğer",
        _ => "—",
    };
}

/// <summary>Teklif satırı — güzergâh bazlı fiyat kalemi.</summary>
public sealed class QuotationLine : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid QuotationId { get; private set; }

    public string Description { get; private set; } = null!;

    /// <summary>Yükleme ili — güzergâh bazlı tekliflerde doldurulur.</summary>
    public string? OriginCity { get; private set; }

    public string? DestinationCity { get; private set; }

    /// <summary>Miktar (binde) — sefer sayısı ya da ton.</summary>
    public long Quantity { get; private set; }

    public string? Unit { get; private set; }

    /// <summary>Birim fiyat (kuruş).</summary>
    public long UnitPrice { get; private set; }

    public decimal TaxRate { get; private set; }

    public int Sequence { get; private set; }

    private QuotationLine() { }

    public static QuotationLine Create(
        Guid quotationId, string description, long quantity, long unitPrice,
        decimal taxRate = VatRates.Standard, string? originCity = null, string? destinationCity = null,
        string? unit = null, int sequence = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        return new QuotationLine
        {
            QuotationId = quotationId,
            Description = description.Trim(),
            Quantity = quantity,
            UnitPrice = unitPrice,
            TaxRate = taxRate,
            OriginCity = originCity?.Trim(),
            DestinationCity = destinationCity?.Trim(),
            Unit = unit?.Trim(),
            Sequence = sequence,
        };
    }

    /// <summary>KDV hariç satır tutarı (kuruş); miktar bindede tutulduğu için 1000'e bölünür.</summary>
    public long LineTotal =>
        (long)Math.Round(Quantity / 1000m * UnitPrice, MidpointRounding.AwayFromZero);

    /// <summary>
    /// KDV tutarı. Oran <b>yüzde</b> tutuluyor (20 = %20) — defterle aynı birim.
    /// Teklif kesir (0,20) kullansaydı ortak <c>VatRates</c> sabitlerini teklife
    /// geçiren her çağrı ya taşar ya da yüz kat küçük vergi hesaplardı.
    /// </summary>
    public long TaxAmount =>
        (long)Math.Round(LineTotal * TaxRate / 100m, MidpointRounding.AwayFromZero);
}
