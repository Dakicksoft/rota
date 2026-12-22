using Rota.Domain.Common;

namespace Rota.Domain.Entities;

/// <summary>İndirimin nasıl hesaplanacağı.</summary>
public enum DiscountType
{
    /// <summary>Sepet tutarının yüzdesi.</summary>
    Percent = 0,

    /// <summary>Sabit tutar (kuruş).</summary>
    Amount = 1,

    /// <summary>Teslimat ücreti bedava — ürün tutarına dokunulmaz.</summary>
    FreeDelivery = 2,
}

/// <summary>Kuponun neden kullanılamadığı.</summary>
public enum DiscountRejection
{
    None = 0,

    /// <summary>Böyle bir kupon yok.</summary>
    NotFound = 1,

    /// <summary>Kupon kapatılmış.</summary>
    Inactive = 2,

    /// <summary>Geçerlilik penceresi başlamadı.</summary>
    NotStarted = 3,

    /// <summary>Geçerlilik penceresi bitti.</summary>
    Expired = 4,

    /// <summary>Toplam kullanım hakkı doldu.</summary>
    UsageLimitReached = 5,

    /// <summary>Bu müşteri kuponu zaten kullandı.</summary>
    AlreadyUsedByCustomer = 6,

    /// <summary>Sepet tutarı asgari tutarın altında.</summary>
    BelowMinimum = 7,

    /// <summary>Kupon başka bir mağazaya ait.</summary>
    WrongStore = 8,
}

/// <summary>
/// İndirim kuponu.
///
/// <para><b>Neden ayrı bir varlık:</b> <c>Cart.DiscountCode</c> alanı vardı ama karşılığında
/// hiçbir kural yoktu — girilen her kod kabul ediliyor, hiçbir indirim uygulanmıyordu.
/// Kupon geçerlilik penceresi, kullanım hakkı ve asgari sepet tutarı olmadan kampanya
/// yönetilemez.</para>
/// </summary>
public sealed class Discount : BaseAuditableSoftDeleteEntity, ICompanyScoped, IAuditTrial
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Müşterinin gireceği kod — karşılaştırma büyük harfe göre yapılır.</summary>
    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }

    public DiscountType Type { get; private set; }

    /// <summary>Yüzde indirimde oran (0–100), tutar indiriminde kuruş.</summary>
    public long Value { get; private set; }

    /// <summary>
    /// Yüzde indirimde üst sınır (kuruş). "%20 indirim, en çok 100 TL" kampanyasının
    /// ikinci yarısı budur; olmadan büyük sepetlerde indirim kontrolden çıkar.
    /// </summary>
    public long? MaxDiscountAmount { get; private set; }

    /// <summary>Kuponun geçerli olması için gereken asgari sepet tutarı (kuruş).</summary>
    public long MinimumSubtotal { get; private set; }

    public DateTime? StartsAt { get; private set; }
    public DateTime? EndsAt { get; private set; }

    /// <summary>Toplam kullanım hakkı; null ise sınırsız.</summary>
    public int? UsageLimit { get; private set; }

    /// <summary>Müşteri başına kullanım hakkı; null ise sınırsız.</summary>
    public int? PerCustomerLimit { get; private set; }

    public int UsedCount { get; private set; }

    /// <summary>Yalnızca bu mağazada geçerli; null ise tüm mağazalarda.</summary>
    public Guid? StoreId { get; private set; }

    public bool IsActive { get; private set; } = true;

    private Discount() { }

    public static Discount Create(
        string code, string name, DiscountType type, long value,
        long minimumSubtotal = 0, long? maxDiscountAmount = null,
        DateTime? startsAt = null, DateTime? endsAt = null,
        int? usageLimit = null, int? perCustomerLimit = null,
        Guid? storeId = null, string? description = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfNegative(minimumSubtotal);

        if (type == DiscountType.Percent && value > 100)
            throw new ArgumentException("Yüzde indirim 100'ü aşamaz.", nameof(value));

        if (type != DiscountType.FreeDelivery && value == 0)
            throw new ArgumentException("İndirim değeri sıfır olamaz.", nameof(value));

        if (startsAt is { } start && endsAt is { } end && end < start)
            throw new ArgumentException("Bitiş tarihi başlangıçtan önce olamaz.", nameof(endsAt));

        return new Discount
        {
            PublicId = PublicIdGenerator.New("disc"),
            Code = NormalizeCode(code),
            Name = name.Trim(),
            Description = description?.Trim(),
            Type = type,
            Value = value,
            MaxDiscountAmount = maxDiscountAmount,
            MinimumSubtotal = minimumSubtotal,
            StartsAt = startsAt,
            EndsAt = endsAt,
            UsageLimit = usageLimit,
            PerCustomerLimit = perCustomerLimit,
            StoreId = storeId,
        };
    }

    public void Update(
        string name, string? description, long value, long minimumSubtotal,
        long? maxDiscountAmount, DateTime? startsAt, DateTime? endsAt,
        int? usageLimit, int? perCustomerLimit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfNegative(minimumSubtotal);

        if (Type == DiscountType.Percent && value > 100)
            throw new ArgumentException("Yüzde indirim 100'ü aşamaz.", nameof(value));

        if (startsAt is { } start && endsAt is { } end && end < start)
            throw new ArgumentException("Bitiş tarihi başlangıçtan önce olamaz.", nameof(endsAt));

        Name = name.Trim();
        Description = description?.Trim();
        Value = value;
        MinimumSubtotal = minimumSubtotal;
        MaxDiscountAmount = maxDiscountAmount;
        StartsAt = startsAt;
        EndsAt = endsAt;
        UsageLimit = usageLimit;
        PerCustomerLimit = perCustomerLimit;
    }

    public void SetActive(bool active) => IsActive = active;

    /// <summary>Sipariş kesinleştiğinde sayaç artar — sepete eklemek kullanım sayılmaz.</summary>
    public void RecordUse() => UsedCount++;

    /// <summary>Sipariş iptal edilirse hak iade edilir.</summary>
    public void ReleaseUse() => UsedCount = Math.Max(0, UsedCount - 1);

    /// <summary>
    /// Kuponun bu sepette kullanılabilirliğini denetler.
    /// </summary>
    /// <param name="customerUseCount">Bu müşterinin kuponu daha önce kaç kez kullandığı.</param>
    public DiscountRejection Validate(
        long subtotal, DateTime now, Guid? storeId = null, int customerUseCount = 0)
    {
        if (!IsActive) return DiscountRejection.Inactive;
        if (StartsAt is { } start && now < start) return DiscountRejection.NotStarted;
        if (EndsAt is { } end && now > end) return DiscountRejection.Expired;

        if (UsageLimit is { } limit && UsedCount >= limit)
            return DiscountRejection.UsageLimitReached;

        if (PerCustomerLimit is { } perCustomer && customerUseCount >= perCustomer)
            return DiscountRejection.AlreadyUsedByCustomer;

        // Mağazaya bağlı kupon başka mağazanın sepetinde geçmemeli.
        if (StoreId is { } scoped && storeId is { } cartStore && scoped != cartStore)
            return DiscountRejection.WrongStore;

        if (subtotal < MinimumSubtotal) return DiscountRejection.BelowMinimum;

        return DiscountRejection.None;
    }

    /// <summary>
    /// İndirim tutarını hesaplar (kuruş). Teslimat bedava kuponu ürün tutarına dokunmaz;
    /// indirimi teslimat ücreti üzerinden uygulanır.
    /// </summary>
    public long ComputeDiscount(long subtotal, long deliveryFee = 0)
    {
        if (subtotal < 0) return 0;

        var amount = Type switch
        {
            DiscountType.Percent => (long)Math.Round((decimal)subtotal * Value / 100m, MidpointRounding.AwayFromZero),
            DiscountType.Amount => Value,
            DiscountType.FreeDelivery => Math.Max(0, deliveryFee),
            _ => 0,
        };

        if (Type == DiscountType.Percent && MaxDiscountAmount is { } cap)
            amount = Math.Min(amount, cap);

        // İndirim uygulanan tutarı aşamaz: müşteriye para ödemeyiz.
        var ceiling = Type == DiscountType.FreeDelivery ? deliveryFee : subtotal;
        return Math.Clamp(amount, 0, Math.Max(0, ceiling));
    }

    /// <summary>Kod karşılaştırması büyük harf ve boşluksuz yapılır; müşteri küçük yazar.</summary>
    public static string NormalizeCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return string.Empty;

        return new string(code.Trim().ToUpperInvariant()
            .Where(char.IsLetterOrDigit)
            .ToArray());
    }

    public static string Label(DiscountRejection rejection) => rejection switch
    {
        DiscountRejection.None => "Geçerli",
        DiscountRejection.NotFound => "Böyle bir kupon yok.",
        DiscountRejection.Inactive => "Kupon kapatılmış.",
        DiscountRejection.NotStarted => "Kupon henüz başlamadı.",
        DiscountRejection.Expired => "Kuponun süresi doldu.",
        DiscountRejection.UsageLimitReached => "Kuponun kullanım hakkı doldu.",
        DiscountRejection.AlreadyUsedByCustomer => "Bu kuponu daha önce kullandınız.",
        DiscountRejection.BelowMinimum => "Sepet tutarı kupon için yeterli değil.",
        DiscountRejection.WrongStore => "Kupon bu mağazada geçerli değil.",
        _ => "Kupon kullanılamıyor.",
    };
}

/// <summary>
/// Kuponun kullanıldığı an. Müşteri başına limitin dayanağı ve "bu kampanya ne kadar
/// ciro getirdi" sorusunun cevabı bu kayıttır.
/// </summary>
public sealed class DiscountRedemption : BaseAuditableEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }

    public Guid DiscountId { get; private set; }
    public Guid? CustomerId { get; private set; }
    public Guid? OrderId { get; private set; }
    public Guid? CartId { get; private set; }

    /// <summary>Uygulanan indirim (kuruş).</summary>
    public long DiscountAmount { get; private set; }

    /// <summary>İndirim öncesi sepet tutarı — kampanya etkisini ölçmek için.</summary>
    public long Subtotal { get; private set; }

    public DateTime RedeemedAt { get; private set; }

    private DiscountRedemption() { }

    public static DiscountRedemption Create(
        Guid discountId, long discountAmount, long subtotal, DateTime redeemedAt,
        Guid? customerId = null, Guid? orderId = null, Guid? cartId = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(discountAmount);

        return new DiscountRedemption
        {
            DiscountId = discountId,
            CustomerId = customerId,
            OrderId = orderId,
            CartId = cartId,
            DiscountAmount = discountAmount,
            Subtotal = subtotal,
            RedeemedAt = redeemedAt,
        };
    }
}
