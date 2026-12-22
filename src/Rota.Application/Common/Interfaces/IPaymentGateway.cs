using Rota.Domain.Enums;

namespace Rota.Application.Common.Interfaces;

/// <summary>Ödeme başlatma isteği — tutar <b>kuruş</b>tur.</summary>
public sealed record PaymentRequest(
    Guid CheckoutId,
    string CheckoutToken,
    long Amount,
    string Currency,
    string? BuyerName = null,
    string? BuyerEmail = null,
    string? BuyerPhone = null,
    string? BuyerIdentityNumber = null,
    string? BuyerAddress = null,
    string? BuyerCity = null,
    string? CallbackUrl = null,
    IReadOnlyList<PaymentBasketItem>? Items = null);

/// <summary>Sağlayıcıya bildirilen sepet kalemi (iyzico/PayTR kalem dökümü ister).</summary>
public sealed record PaymentBasketItem(string Id, string Name, long Price, string Category = "Ürün");

/// <summary>
/// Ödeme başlatma sonucu. Sağlayıcıya göre farklı alan dolar: iyzico 3DS formu (<see cref="HtmlContent"/>),
/// PayTR iframe jetonu (<see cref="Token"/>), kapıda ödeme ise doğrudan onaylanmış sayılır
/// (<see cref="IsImmediatelyApproved"/>).
/// </summary>
public sealed record PaymentInitiation(
    bool Success,
    string? Reference = null,
    string? RedirectUrl = null,
    string? HtmlContent = null,
    string? Token = null,
    bool IsImmediatelyApproved = false,
    string? ErrorMessage = null)
{
    public static PaymentInitiation Approved(string? reference = null) =>
        new(true, reference, IsImmediatelyApproved: true);

    public static PaymentInitiation Failure(string message) => new(false, ErrorMessage: message);
}

/// <summary>Sağlayıcı callback'inin doğrulama sonucu.</summary>
public sealed record PaymentVerification(bool Success, string? Reference = null, string? ErrorMessage = null);

/// <summary>
/// Ödeme sağlayıcısı sözleşmesi. Her sağlayıcı bir <see cref="GatewayType"/>'a karşılık gelir;
/// <see cref="IPaymentGatewayResolver"/> geçit kaydına bakarak doğru uyarlamayı seçer.
/// </summary>
public interface IPaymentGateway
{
    GatewayType Type { get; }

    /// <summary>
    /// Ödemeyi başlatır. <paramref name="configJson"/> geçidin sır içeren yapılandırmasıdır
    /// (API anahtarı/secret); sağlayıcıya özgü şemada okunur.
    /// </summary>
    Task<PaymentInitiation> InitiateAsync(
        PaymentRequest request, string? configJson, bool sandbox, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sağlayıcı callback'ini doğrular (imza/hash kontrolü dâhil). <paramref name="callbackPayload"/>
    /// sağlayıcının POST ettiği alanların ham hâlidir.
    /// </summary>
    Task<PaymentVerification> VerifyAsync(
        IReadOnlyDictionary<string, string> callbackPayload, string? configJson, bool sandbox,
        CancellationToken cancellationToken = default);
}

/// <summary>Geçit tipine göre uygun <see cref="IPaymentGateway"/> uyarlamasını verir.</summary>
public interface IPaymentGatewayResolver
{
    IPaymentGateway? Resolve(GatewayType type);
}
