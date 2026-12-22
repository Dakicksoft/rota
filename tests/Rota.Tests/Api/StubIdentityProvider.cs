using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Rota.Tests.Api;

/// <summary>
/// Google ve Microsoft'un yerine geçen sahte kimlik sağlayıcı: keşif belgesi, imza
/// anahtarları ve token ucu. Token'lar gerçekten imzalanıyor; böylece uygulamanın imza,
/// issuer, audience, süre ve nonce denetimi taklit edilmeden sınanabiliyor.
/// </summary>
internal sealed class StubIdentityProvider : IDisposable
{
    public const string ClientBaseUrl = "https://localhost:7823";
    public const string ClientId = "rota-test-client";

    private readonly ConcurrentDictionary<string, Grant> _grants = new();

    private const string KeyId = "stub-key";

    private readonly RSA _signingKey = RSA.Create(2048);

    /// <summary>Aynı kimliği taşıyan ama sağlayıcının yayımlamadığı anahtar.</summary>
    private readonly RSA _forgedKey = RSA.Create(2048);

    private sealed record Grant(string? CodeChallenge, string IdToken, string AccessToken);

    /// <summary>
    /// Kullanıcının sağlayıcıda girişi tamamlamasını temsil eder ve yetkilendirme kodunu
    /// döner. Nonce ile PKCE özeti, gerçek sağlayıcıdaki gibi yetkilendirme adresinden okunur.
    /// </summary>
    public string Authorize(string authorizationUrl, StubToken token)
    {
        var query = QueryHelpers.ParseQuery(new Uri(authorizationUrl).Query);

        query.TryGetValue("nonce", out var nonce);
        query.TryGetValue("code_challenge", out var codeChallenge);

        var claims = new Dictionary<string, object>(token.Claims);
        if ((token.Nonce ?? nonce.ToString()) is { Length: > 0 } nonceValue) claims["nonce"] = nonceValue;

        var jwt = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = token.Issuer,
                Audience = token.Audience,
                IssuedAt = token.Expires.AddHours(-1),
                NotBefore = token.Expires.AddHours(-1),
                Expires = token.Expires,
                Claims = claims,
                SigningCredentials = new SigningCredentials(
                    new RsaSecurityKey(token.ForgedSignature ? _forgedKey : _signingKey) { KeyId = KeyId },
                    SecurityAlgorithms.RsaSha256),
            });

        var code = Guid.NewGuid().ToString("N");
        _grants[code] = new Grant(codeChallenge, jwt, jwt);

        return code;
    }

    /// <summary>Sağlayıcıya giden isteği yanıtlar; başka bir adrese gidiyorsa null döner.</summary>
    public async Task<HttpResponseMessage?> RespondAsync(HttpRequestMessage request)
    {
        var uri = request.RequestUri!;

        if (uri.Host is not ("login.microsoftonline.com" or "accounts.google.com"
            or "oauth2.googleapis.com" or "www.googleapis.com"))
            return null;

        if (uri.AbsolutePath.EndsWith("/.well-known/openid-configuration", StringComparison.Ordinal))
            return Json(new Dictionary<string, object>
            {
                ["issuer"] = uri.Host == "accounts.google.com"
                    ? "https://accounts.google.com"
                    : "https://login.microsoftonline.com/{tenantid}/v2.0",
                ["jwks_uri"] = $"https://{uri.Host}/stub/keys",
            });

        if (uri.AbsolutePath == "/stub/keys")
        {
            var parameters = _signingKey.ExportParameters(false);
            return Json(new
            {
                keys = new[]
                {
                    new
                    {
                        kty = "RSA", use = "sig", kid = KeyId,
                        n = WebEncoders.Base64UrlEncode(parameters.Modulus!),
                        e = WebEncoders.Base64UrlEncode(parameters.Exponent!),
                    },
                },
            });
        }

        if (request.Method == HttpMethod.Post && uri.AbsolutePath.EndsWith("/token", StringComparison.Ordinal))
            return Redeem(QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync()));

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private HttpResponseMessage Redeem(Dictionary<string, Microsoft.Extensions.Primitives.StringValues> form)
    {
        // Yetkilendirme kodu gerçek sağlayıcıda da tek kullanımlıktır.
        if (!_grants.TryRemove(form["code"].ToString(), out var grant))
            return new HttpResponseMessage(HttpStatusCode.BadRequest);

        if (!string.IsNullOrEmpty(grant.CodeChallenge))
        {
            form.TryGetValue("code_verifier", out var verifier);
            var actual = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier.ToString())));

            if (actual != grant.CodeChallenge) return new HttpResponseMessage(HttpStatusCode.BadRequest);
        }

        return Json(new { access_token = grant.AccessToken, id_token = grant.IdToken, expires_in = 3600 });
    }

    public void Dispose()
    {
        _signingKey.Dispose();
        _forgedKey.Dispose();
    }

    private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
}

/// <summary>Sahte sağlayıcının üreteceği token.</summary>
internal sealed record StubToken(string Issuer, Dictionary<string, object> Claims)
{
    public string Audience { get; init; } = StubIdentityProvider.ClientId;
    public DateTime Expires { get; init; } = DateTime.UtcNow.AddHours(1);

    /// <summary>Boşsa yetkilendirme adresindeki nonce kullanılır.</summary>
    public string? Nonce { get; init; }

    public bool ForgedSignature { get; init; }

    public static StubToken Microsoft(Guid tenantId, Guid objectId, string email) =>
        new($"https://login.microsoftonline.com/{tenantId}/v2.0", new Dictionary<string, object>
        {
            ["tid"] = tenantId.ToString(),
            ["oid"] = objectId.ToString(),
            ["sub"] = $"pairwise-{objectId:N}",
            ["email"] = email,
        });

    public static StubToken Google(string subject, string email) =>
        new("https://accounts.google.com", new Dictionary<string, object>
        {
            ["sub"] = subject,
            ["email"] = email,
            ["email_verified"] = true,
        });
}

/// <summary>Sağlayıcı adreslerine giden istekleri sahte sağlayıcıya yönlendirir.</summary>
internal sealed class StubIdentityProviderHandler(StubIdentityProvider provider) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken) =>
        await provider.RespondAsync(request) ?? await base.SendAsync(request, cancellationToken);
}
