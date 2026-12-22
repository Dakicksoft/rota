using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Rota.Api.Identity.ExternalLogin;

/// <summary>
/// Yetkilendirme kodunu <c>id_token</c>'a çevirir ve token'ı doğrular: imza, issuer,
/// audience, süre ve nonce. Kimlik yalnızca <c>id_token</c>'dan okunur; <c>access_token</c>
/// bizim için değil, sağlayıcının API'si için üretilir ve kimlik kanıtı sayılmaz.
/// </summary>
internal sealed class ExternalLoginTokenClient(
    IHttpClientFactory httpClientFactory, ILogger<ExternalLoginTokenClient> logger)
{
    private const string TenantPlaceholder = "{tenantid}";

    // Yönetici imza anahtarlarını önbellekte tutup dönüşümlerinde kendisi yeniliyor.
    private readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> _metadata = new();

    /// <summary>Doğrulanmış kimlik; değişim ya da doğrulama başarısızsa null.</summary>
    public async Task<ClaimsIdentity?> RedeemAsync(
        ExternalLoginSettings settings, ExternalLoginState login, string code, CancellationToken cancellationToken)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = settings.ClientId,
            ["client_secret"] = settings.ClientSecret,
            ["redirect_uri"] = settings.RedirectUri,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = login.CodeVerifier,
        });
        using var client = httpClientFactory.CreateClient();
        using var response = await client.PostAsync(settings.TokenEndpoint, content, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            // Ayrıntı istemciye değil günlüğe: gövde uygulama kaydımızın bilgilerini taşıyor.
            logger.LogWarning("Harici giriş kodu değiştirilemedi: {StatusCode} {Body}",
                (int)response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
            return null;
        }

        var tokens = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken);

        return string.IsNullOrEmpty(tokens?.IdToken)
            ? null
            : await ValidateAsync(settings, tokens.IdToken, login.Nonce);
    }

    private async Task<ClaimsIdentity?> ValidateAsync(
        ExternalLoginSettings settings, string idToken, string expectedNonce)
    {
        var result = await new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(
            idToken, new TokenValidationParameters
            {
                ConfigurationManager = _metadata.GetOrAdd(settings.MetadataAddress, CreateMetadataManager),
                ValidAudience = settings.ClientId,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                IssuerValidatorUsingConfiguration = ValidateIssuer,
                ValidateIssuerSigningKey = true,
                IssuerSigningKeyValidatorUsingConfiguration = ValidateSigningKeyIssuer,
                ClockSkew = TimeSpan.FromMinutes(2),
            });

        if (!result.IsValid)
        {
            logger.LogWarning(result.Exception, "Harici giriş token'ı doğrulanamadı");
            return null;
        }

        if (!string.Equals(result.ClaimsIdentity.FindFirst("nonce")?.Value, expectedNonce, StringComparison.Ordinal))
        {
            logger.LogWarning("Harici giriş token'ının nonce değeri başlatılan girişe ait değil");
            return null;
        }

        return result.ClaimsIdentity;
    }

    /// <summary>
    /// Issuer, sağlayıcının yayımladığı değer olmalı. Microsoft'un çok kiracılı belgesinde bu
    /// bir şablondur; yer tutucu token'ın kendi <c>tid</c> talebiyle doldurulur. Böylece
    /// anahtara giren kiracı ile token'ı üreten kiracının aynı olduğu kesinleşir.
    /// </summary>
    private static string ValidateIssuer(
        string issuer, SecurityToken token, TokenValidationParameters parameters, BaseConfiguration? configuration)
    {
        if (configuration?.Issuer is { Length: > 0 } published
            && (issuer == ResolveTenant(published, token)
                // Google'ın belgelediği ikinci yazım.
                || (published == "https://accounts.google.com" && issuer == "accounts.google.com")))
            return issuer;

        throw new SecurityTokenInvalidIssuerException("Issuer sağlayıcının yayımladığı değerle eşleşmiyor.")
        {
            InvalidIssuer = issuer,
        };
    }

    /// <summary>
    /// Microsoft'un ortak anahtar listesinde her anahtar hangi kiracılar için geçerli olduğunu
    /// söyler; tek kiracıya ait bir anahtar başka kiracı adına token imzalayamamalı.
    /// </summary>
    private static bool ValidateSigningKeyIssuer(
        SecurityKey key, SecurityToken token, TokenValidationParameters parameters, BaseConfiguration? configuration)
    {
        var published = (configuration as OpenIdConnectConfiguration)?.JsonWebKeySet?.Keys
            .FirstOrDefault(k => k.Kid == key.KeyId);

        return published is null
               || !published.AdditionalData.TryGetValue("issuer", out var keyIssuer)
               || keyIssuer?.ToString() is not { Length: > 0 } value
               || ResolveTenant(value, token) == token.Issuer;
    }

    private static string? ResolveTenant(string issuer, SecurityToken token)
    {
        if (!issuer.Contains(TenantPlaceholder, StringComparison.Ordinal)) return issuer;

        return token is JsonWebToken jwt
               && jwt.TryGetPayloadValue<string>("tid", out var tenant)
               && Guid.TryParse(tenant, out _)
            ? issuer.Replace(TenantPlaceholder, tenant, StringComparison.Ordinal)
            : null;
    }

    private ConfigurationManager<OpenIdConnectConfiguration> CreateMetadataManager(string metadataAddress) =>
        new(metadataAddress, new OpenIdConnectConfigurationRetriever(), new FactoryDocumentRetriever(httpClientFactory));

    /// <summary>Belgeleri <see cref="IHttpClientFactory"/> üzerinden okur; uzun ömürlü istemci tutmaz.</summary>
    private sealed class FactoryDocumentRetriever(IHttpClientFactory httpClientFactory) : IDocumentRetriever
    {
        public async Task<string> GetDocumentAsync(string address, CancellationToken cancel)
        {
            using var client = httpClientFactory.CreateClient();

            return await new HttpDocumentRetriever(client).GetDocumentAsync(address, cancel);
        }
    }

    private sealed record TokenResponse([property: JsonPropertyName("id_token")] string? IdToken);
}
