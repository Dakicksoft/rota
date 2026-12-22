using System.Security.Cryptography;
using Rota.Domain.Common;
using Rota.Domain.Enums;

namespace Rota.Domain.Entities;

/// <summary>
/// Ödeme geçidi tanımı (Fleetbase Storefront <c>Gateway</c>). Sağlayıcı kimlik bilgileri
/// <see cref="Config"/> JSON'unda tutulur — bu alan <b>sır içerir</b> ve müşteriye dönük
/// API yanıtlarına asla konulmaz.
/// </summary>
public sealed class Gateway : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>Geçidin bağlı olduğu mağaza (ileride pazaryeri/network de olabilir).</summary>
    public Guid StoreId { get; private set; }

    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }

    /// <summary>Kısa kod (ör. <c>iyzico-tr</c>) — istemcinin geçidi seçmesi için.</summary>
    public string Code { get; private set; } = null!;

    public GatewayType Type { get; private set; }
    public bool Sandbox { get; private set; }
    public bool IsActive { get; private set; } = true;

    /// <summary>Sağlayıcı kimlik bilgileri (API anahtarı/secret) — jsonb, dışa açılmaz.</summary>
    public string? Config { get; private set; }

    public string? ReturnUrl { get; private set; }
    public string? CallbackUrl { get; private set; }

    private Gateway() { }

    public static Gateway Create(
        Guid storeId, string name, string code, GatewayType type, bool sandbox = true,
        string? description = null, string? configJson = null,
        string? returnUrl = null, string? callbackUrl = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        return new Gateway
        {
            PublicId = PublicIdGenerator.New("gateway"),
            StoreId = storeId,
            Name = name.Trim(),
            Code = code.Trim().ToLowerInvariant(),
            Type = type,
            Sandbox = sandbox,
            Description = description?.Trim(),
            Config = configJson,
            ReturnUrl = returnUrl?.Trim(),
            CallbackUrl = callbackUrl?.Trim(),
        };
    }

    public void Update(string name, string? description, bool sandbox, bool isActive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Description = description?.Trim();
        Sandbox = sandbox;
        IsActive = isActive;
    }

    public void SetConfig(string? configJson) => Config = configJson;
    public void SetUrls(string? returnUrl, string? callbackUrl)
    {
        ReturnUrl = returnUrl?.Trim();
        CallbackUrl = callbackUrl?.Trim();
    }
}

/// <summary>
/// Ödeme oturumu (Fleetbase Storefront <c>Checkout</c>). Sepetten siparişe geçişin köprüsüdür:
/// tutar burada dondurulur, ödeme burada doğrulanır ve <see cref="OrderId"/> ile üretilen Fleet-Ops
/// siparişine bağlanır. <see cref="CartState"/> sepetin o andaki anlık görüntüsüdür — sepet sonradan
/// değişse bile sipariş neyin satıldığını bilir.
/// </summary>
public sealed class Checkout : BaseAuditableSoftDeleteEntity, ICompanyScoped
{
    public Guid CompanyId { get; set; }
    public string PublicId { get; private set; } = null!;

    /// <summary>İstemcinin ödeme durumunu sorgulamak için kullandığı tek seferlik jeton.</summary>
    public string Token { get; private set; } = null!;

    public Guid CartId { get; private set; }
    public Guid StoreId { get; private set; }
    public Guid? GatewayId { get; private set; }
    public Guid? ServiceQuoteId { get; private set; }

    /// <summary>Üretilen Fleet-Ops siparişi — yakalama (capture) sonrası dolar.</summary>
    public Guid? OrderId { get; private set; }

    /// <summary>Müşteri (Fleet-Ops <see cref="Contact"/>).</summary>
    public Guid? CustomerId { get; private set; }

    /// <summary>Teslimat adresi (Fleet-Ops <see cref="Place"/>) — teslim al seçildiyse null olabilir.</summary>
    public Guid? DropoffPlaceId { get; private set; }

    public long Subtotal { get; private set; }
    public long DeliveryFee { get; private set; }
    public long Tip { get; private set; }

    /// <summary>Tahsil edilecek toplam (kuruş) = ara toplam + teslimat + bahşiş.</summary>
    public long Amount { get; private set; }

    public string Currency { get; private set; } = "TRY";

    /// <summary>Kapıda ödeme — tutar teslimatta tahsil edilir, sipariş COD olarak işaretlenir.</summary>
    public bool IsCod { get; private set; }

    /// <summary>Müşteri şubeden teslim alacak — teslimat ücreti yoktur.</summary>
    public bool IsPickup { get; private set; }

    public CheckoutStatus Status { get; private set; } = CheckoutStatus.Pending;
    public bool Captured { get; private set; }
    public DateTime? CapturedAt { get; private set; }

    /// <summary>Sağlayıcının işlem kimliği (iyzico paymentId / PayTR merchant_oid).</summary>
    public string? PaymentReference { get; private set; }

    public string? FailureReason { get; private set; }

    /// <summary>Sepetin ödeme anındaki anlık görüntüsü (jsonb).</summary>
    public string? CartState { get; private set; }

    /// <summary>Ek seçenekler (jsonb): notlar, planlanan teslimat zamanı, bahşiş tipi vb.</summary>
    public string? Options { get; private set; }

    private Checkout() { }

    public static Checkout Create(
        Guid cartId, Guid storeId, long subtotal, long deliveryFee, long tip, string currency,
        Guid? gatewayId = null, Guid? serviceQuoteId = null, Guid? customerId = null,
        Guid? dropoffPlaceId = null, bool isCod = false, bool isPickup = false,
        string? cartStateJson = null, string? optionsJson = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(subtotal);
        ArgumentOutOfRangeException.ThrowIfNegative(deliveryFee);
        ArgumentOutOfRangeException.ThrowIfNegative(tip);

        return new Checkout
        {
            PublicId = PublicIdGenerator.New("chkt"),
            Token = "checkout_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant(),
            CartId = cartId,
            StoreId = storeId,
            GatewayId = gatewayId,
            ServiceQuoteId = serviceQuoteId,
            CustomerId = customerId,
            DropoffPlaceId = dropoffPlaceId,
            Subtotal = subtotal,
            DeliveryFee = isPickup ? 0 : deliveryFee,
            Tip = tip,
            Amount = subtotal + (isPickup ? 0 : deliveryFee) + tip,
            Currency = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant(),
            IsCod = isCod,
            IsPickup = isPickup,
            CartState = cartStateJson,
            Options = optionsJson,
        };
    }

    /// <summary>Ödeme sağlayıcıya yönlendirildi; sonuç bekleniyor.</summary>
    public void MarkAwaitingPayment(string? paymentReference)
    {
        Status = CheckoutStatus.AwaitingPayment;
        PaymentReference = paymentReference;
    }

    /// <summary>
    /// Ödemeyi onaylar ve üretilen siparişe bağlar. Idempotenttir — aynı checkout ikinci kez
    /// yakalanamaz (çift sipariş üretimini engeller).
    /// </summary>
    public bool Capture(Guid orderId, DateTime at, string? paymentReference = null)
    {
        if (Captured) return false;

        Captured = true;
        CapturedAt = at;
        OrderId = orderId;
        Status = CheckoutStatus.Captured;
        if (paymentReference is not null) PaymentReference = paymentReference;
        return true;
    }

    public void Fail(string? reason)
    {
        Status = CheckoutStatus.Failed;
        FailureReason = reason?.Trim();
    }

    public void Cancel() => Status = CheckoutStatus.Canceled;

    public void SetServiceQuote(Guid? serviceQuoteId) => ServiceQuoteId = serviceQuoteId;
}
