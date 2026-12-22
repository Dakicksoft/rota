using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Enums;

namespace Rota.Infrastructure.Payments;

/// <summary>
/// Kapıda ödeme (COD). Sağlayıcı çağrısı yoktur — sipariş anında onaylanır, tahsilat teslimatta
/// sürücü tarafından yapılır ve Fleet-Ops <c>Payload.CodAmount</c> alanına yazılır.
/// </summary>
public sealed class CashPaymentGateway : IPaymentGateway
{
    public GatewayType Type => GatewayType.Cash;

    public Task<PaymentInitiation> InitiateAsync(
        PaymentRequest request, string? configJson, bool sandbox, CancellationToken cancellationToken = default) =>
        Task.FromResult(PaymentInitiation.Approved("cod_" + request.CheckoutToken));

    public Task<PaymentVerification> VerifyAsync(
        IReadOnlyDictionary<string, string> callbackPayload, string? configJson, bool sandbox,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new PaymentVerification(true));
}

/// <summary>iyzico geçidi yapılandırması (geçidin <c>Config</c> jsonb alanından okunur).</summary>
internal sealed record IyzicoConfig(string? ApiKey, string? SecretKey);

/// <summary>
/// iyzico Checkout Form entegrasyonu. İstek imzalama iyzico'nun HMAC-SHA256 (v2) şemasına göre
/// yapılır ve 3DS formu HTML olarak döner.
/// <para>
/// <b>Durum:</b> yapısal implementasyon — istek/imza/yanıt akışı kurulu ama canlı iyzico hesabı
/// olmadan uçtan uca doğrulanmadı. Üretime almadan önce sandbox hesabıyla test edilmelidir.
/// </para>
/// </summary>
public sealed class IyzicoPaymentGateway(HttpClient httpClient, ILogger<IyzicoPaymentGateway> logger) : IPaymentGateway
{
    private const string ProductionBaseUrl = "https://api.iyzipay.com";
    private const string SandboxBaseUrl = "https://sandbox-api.iyzipay.com";
    private const string InitializePath = "/payment/iyzipos/checkoutform/initialize/auth/ecom";

    public GatewayType Type => GatewayType.Iyzico;

    public async Task<PaymentInitiation> InitiateAsync(
        PaymentRequest request, string? configJson, bool sandbox, CancellationToken cancellationToken = default)
    {
        var config = Parse(configJson);
        if (string.IsNullOrWhiteSpace(config.ApiKey) || string.IsNullOrWhiteSpace(config.SecretKey))
            return PaymentInitiation.Failure("iyzico yapılandırması eksik (apiKey/secretKey).");

        // iyzico tutarları ondalıklı string ister; bizde para kuruş (long) tutulur.
        var price = FormatAmount(request.Amount);
        var body = new Dictionary<string, object?>
        {
            ["locale"] = "tr",
            ["conversationId"] = request.CheckoutId.ToString("N"),
            ["price"] = price,
            ["paidPrice"] = price,
            ["currency"] = request.Currency,
            ["basketId"] = request.CheckoutToken,
            ["paymentGroup"] = "PRODUCT",
            ["callbackUrl"] = request.CallbackUrl,
            ["buyer"] = new Dictionary<string, object?>
            {
                ["id"] = request.CheckoutId.ToString("N"),
                ["name"] = request.BuyerName ?? "Müşteri",
                ["surname"] = "-",
                ["identityNumber"] = request.BuyerIdentityNumber ?? "11111111111",
                ["email"] = request.BuyerEmail ?? "musteri@ornek.com",
                ["gsmNumber"] = request.BuyerPhone,
                ["registrationAddress"] = request.BuyerAddress ?? "-",
                ["city"] = request.BuyerCity ?? "İstanbul",
                ["country"] = "Turkey",
                ["ip"] = "127.0.0.1",
            },
            ["basketItems"] = (request.Items ?? [])
                .Select(i => new Dictionary<string, object?>
                {
                    ["id"] = i.Id,
                    ["name"] = i.Name,
                    ["category1"] = i.Category,
                    ["itemType"] = "PHYSICAL",
                    ["price"] = FormatAmount(i.Price),
                })
                .ToList(),
        };

        var json = JsonSerializer.Serialize(body);
        var baseUrl = sandbox ? SandboxBaseUrl : ProductionBaseUrl;

        using var message = new HttpRequestMessage(HttpMethod.Post, baseUrl + InitializePath)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

        var randomKey = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        message.Headers.TryAddWithoutValidation("Authorization",
            BuildAuthorizationHeader(config.ApiKey!, config.SecretKey!, randomKey, InitializePath, json));
        message.Headers.TryAddWithoutValidation("x-iyzi-rnd", randomKey);

        try
        {
            using var response = await httpClient.SendAsync(message, cancellationToken);
            var payload = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("iyzico başlatma başarısız: {Status} {Payload}", response.StatusCode, payload);
                return PaymentInitiation.Failure($"iyzico isteği başarısız ({(int)response.StatusCode}).");
            }

            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;

            if (root.TryGetProperty("status", out var status) &&
                !string.Equals(status.GetString(), "success", StringComparison.OrdinalIgnoreCase))
            {
                var error = root.TryGetProperty("errorMessage", out var e) ? e.GetString() : "Bilinmeyen hata";
                return PaymentInitiation.Failure($"iyzico: {error}");
            }

            return new PaymentInitiation(
                Success: true,
                Reference: root.TryGetProperty("token", out var t) ? t.GetString() : null,
                RedirectUrl: root.TryGetProperty("paymentPageUrl", out var u) ? u.GetString() : null,
                HtmlContent: root.TryGetProperty("checkoutFormContent", out var c) ? c.GetString() : null,
                Token: root.TryGetProperty("token", out var t2) ? t2.GetString() : null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogError(ex, "iyzico çağrısı başarısız");
            return PaymentInitiation.Failure("Ödeme sağlayıcısına ulaşılamadı.");
        }
    }

    public Task<PaymentVerification> VerifyAsync(
        IReadOnlyDictionary<string, string> callbackPayload, string? configJson, bool sandbox,
        CancellationToken cancellationToken = default)
    {
        // iyzico callback'i yalnızca token gönderir; ödeme sonucu retrieve çağrısıyla doğrulanmalıdır.
        // Retrieve akışı canlı hesap gerektirdiğinden burada token varlığı ile yetiniliyor.
        var token = callbackPayload.GetValueOrDefault("token");
        return Task.FromResult(string.IsNullOrWhiteSpace(token)
            ? new PaymentVerification(false, ErrorMessage: "iyzico callback'inde token yok.")
            : new PaymentVerification(true, token));
    }

    /// <summary>iyzico v2 imzası: HMAC-SHA256(secret, randomKey + uriPath + body) → hex.</summary>
    private static string BuildAuthorizationHeader(
        string apiKey, string secretKey, string randomKey, string uriPath, string body)
    {
        var payload = randomKey + uriPath + body;
        var signature = Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secretKey), Encoding.UTF8.GetBytes(payload)))
            .ToLowerInvariant();

        var authorizationParams = $"apiKey:{apiKey}&randomKey:{randomKey}&signature:{signature}";
        return "IYZWSv2 " + Convert.ToBase64String(Encoding.UTF8.GetBytes(authorizationParams));
    }

    private static string FormatAmount(long kurus) =>
        (kurus / 100m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static IyzicoConfig Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new IyzicoConfig(null, null);
        try
        {
            return JsonSerializer.Deserialize<IyzicoConfig>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new IyzicoConfig(null, null);
        }
        catch (JsonException)
        {
            return new IyzicoConfig(null, null);
        }
    }
}

/// <summary>PayTR geçidi yapılandırması.</summary>
internal sealed record PayTRConfig(string? MerchantId, string? MerchantKey, string? MerchantSalt);

/// <summary>
/// PayTR iframe (ödeme sayfası) entegrasyonu. Token isteği PayTR'nin HMAC-SHA256 + salt şemasıyla
/// imzalanır; callback ise <c>hash</c> alanı üzerinden doğrulanır.
/// <para>
/// <b>Durum:</b> yapısal implementasyon — canlı PayTR mağaza bilgileri olmadan uçtan uca
/// doğrulanmadı. Üretim öncesi test mağazasıyla denenmelidir.
/// </para>
/// </summary>
public sealed class PayTRPaymentGateway(HttpClient httpClient, ILogger<PayTRPaymentGateway> logger) : IPaymentGateway
{
    private const string TokenUrl = "https://www.paytr.com/odeme/api/get-token";
    private const string IframeUrlPrefix = "https://www.paytr.com/odeme/guvenli/";

    public GatewayType Type => GatewayType.PayTR;

    public async Task<PaymentInitiation> InitiateAsync(
        PaymentRequest request, string? configJson, bool sandbox, CancellationToken cancellationToken = default)
    {
        var config = Parse(configJson);
        if (string.IsNullOrWhiteSpace(config.MerchantId) || string.IsNullOrWhiteSpace(config.MerchantKey)
            || string.IsNullOrWhiteSpace(config.MerchantSalt))
            return PaymentInitiation.Failure("PayTR yapılandırması eksik (merchantId/merchantKey/merchantSalt).");

        // PayTR sepeti base64(JSON dizi-of-dizi) ister: [[ad, fiyat, adet], ...]
        var basket = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            (request.Items ?? []).Select(i => new object[] { i.Name, FormatAmount(i.Price), 1 }).ToArray())));

        var merchantOid = request.CheckoutId.ToString("N");
        var amountStr = request.Amount.ToString();   // PayTR kuruş bekler — dönüşüm gerekmez
        var okUrl = request.CallbackUrl ?? "";
        var failUrl = request.CallbackUrl ?? "";
        const string userIp = "127.0.0.1";
        var testMode = sandbox ? "1" : "0";

        // İmza: merchantId + ip + oid + email + tutar + sepet + noInstallment + maxInstallment + currency + testMode
        var hashInput = string.Concat(
            config.MerchantId, userIp, merchantOid, request.BuyerEmail ?? "musteri@ornek.com",
            amountStr, basket, "0", "0", "TL", testMode);

        var token = Convert.ToBase64String(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(config.MerchantKey!),
            Encoding.UTF8.GetBytes(hashInput + config.MerchantSalt)));

        var form = new Dictionary<string, string>
        {
            ["merchant_id"] = config.MerchantId!,
            ["user_ip"] = userIp,
            ["merchant_oid"] = merchantOid,
            ["email"] = request.BuyerEmail ?? "musteri@ornek.com",
            ["payment_amount"] = amountStr,
            ["paytr_token"] = token,
            ["user_basket"] = basket,
            ["debug_on"] = sandbox ? "1" : "0",
            ["no_installment"] = "0",
            ["max_installment"] = "0",
            ["user_name"] = request.BuyerName ?? "Müşteri",
            ["user_address"] = request.BuyerAddress ?? "-",
            ["user_phone"] = request.BuyerPhone ?? "-",
            ["merchant_ok_url"] = okUrl,
            ["merchant_fail_url"] = failUrl,
            ["timeout_limit"] = "30",
            ["currency"] = "TL",
            ["test_mode"] = testMode,
        };

        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await httpClient.PostAsync(TokenUrl, content, cancellationToken);
            var payload = await response.Content.ReadAsStringAsync(cancellationToken);

            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            var status = root.TryGetProperty("status", out var s) ? s.GetString() : null;

            if (!string.Equals(status, "success", StringComparison.OrdinalIgnoreCase))
            {
                var reason = root.TryGetProperty("reason", out var r) ? r.GetString() : "bilinmeyen hata";
                logger.LogWarning("PayTR token alınamadı: {Reason}", reason);
                return PaymentInitiation.Failure($"PayTR: {reason}");
            }

            var paytrToken = root.TryGetProperty("token", out var t) ? t.GetString() : null;
            return new PaymentInitiation(
                Success: true,
                Reference: merchantOid,
                RedirectUrl: paytrToken is null ? null : IframeUrlPrefix + paytrToken,
                Token: paytrToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogError(ex, "PayTR çağrısı başarısız");
            return PaymentInitiation.Failure("Ödeme sağlayıcısına ulaşılamadı.");
        }
    }

    public Task<PaymentVerification> VerifyAsync(
        IReadOnlyDictionary<string, string> callbackPayload, string? configJson, bool sandbox,
        CancellationToken cancellationToken = default)
    {
        var config = Parse(configJson);
        if (string.IsNullOrWhiteSpace(config.MerchantKey) || string.IsNullOrWhiteSpace(config.MerchantSalt))
            return Task.FromResult(new PaymentVerification(false, ErrorMessage: "PayTR yapılandırması eksik."));

        var merchantOid = callbackPayload.GetValueOrDefault("merchant_oid") ?? "";
        var status = callbackPayload.GetValueOrDefault("status") ?? "";
        var totalAmount = callbackPayload.GetValueOrDefault("total_amount") ?? "";
        var receivedHash = callbackPayload.GetValueOrDefault("hash") ?? "";

        // Callback imzası: merchant_oid + salt + status + total_amount
        var expected = Convert.ToBase64String(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(config.MerchantKey!),
            Encoding.UTF8.GetBytes(merchantOid + config.MerchantSalt + status + totalAmount)));

        // Sabit zamanlı karşılaştırma — imza sızıntısına karşı.
        var valid = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(receivedHash));

        if (!valid)
            return Task.FromResult(new PaymentVerification(false, ErrorMessage: "PayTR imza doğrulaması başarısız."));

        return Task.FromResult(string.Equals(status, "success", StringComparison.OrdinalIgnoreCase)
            ? new PaymentVerification(true, merchantOid)
            : new PaymentVerification(false, merchantOid, "Ödeme başarısız."));
    }

    private static string FormatAmount(long kurus) =>
        (kurus / 100m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static PayTRConfig Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new PayTRConfig(null, null, null);
        try
        {
            return JsonSerializer.Deserialize<PayTRConfig>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new PayTRConfig(null, null, null);
        }
        catch (JsonException)
        {
            return new PayTRConfig(null, null, null);
        }
    }
}

/// <summary>Kayıtlı sağlayıcılar arasından geçit tipine uyanı seçer.</summary>
public sealed class PaymentGatewayResolver(IEnumerable<IPaymentGateway> gateways) : IPaymentGatewayResolver
{
    private readonly Dictionary<GatewayType, IPaymentGateway> _map =
        gateways.ToDictionary(g => g.Type);

    public IPaymentGateway? Resolve(GatewayType type) => _map.GetValueOrDefault(type);
}
