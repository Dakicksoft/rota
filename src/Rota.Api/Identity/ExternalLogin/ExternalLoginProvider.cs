using System.Security.Claims;

namespace Rota.Api.Identity.ExternalLogin;

/// <summary>Harici giriş sağlayıcısı: adresleri ve kimliği nasıl adlandırdığı.</summary>
/// <param name="Name"><c>user_logins</c> tablosundaki sağlayıcı adı ve yapılandırma bölümü.</param>
/// <param name="RouteSegment"><c>/account/{segment}/…</c> yolundaki parça.</param>
/// <param name="CallbackPath">Konsolun, sağlayıcıdan dönüşü karşılayan sayfası.</param>
/// <param name="IsPersistent">Oturum çerezi tarayıcı kapanınca da kalsın mı.</param>
internal sealed record ExternalLoginProvider(
    string Name, string RouteSegment, string CallbackPath, bool IsPersistent)
{
    public static readonly ExternalLoginProvider Google =
        new("Google", "google", "/external-login", IsPersistent: false);

    public static readonly ExternalLoginProvider Microsoft =
        new("Microsoft", "microsoft", "/authentication-callback", IsPersistent: true);

    public ExternalLoginSettings? ReadSettings(IConfiguration configuration)
    {
        var section = configuration.GetSection($"Authentication:{Name}");
        var clientId = section["ClientId"];
        var clientSecret = section["ClientSecret"];
        var clientBaseUrl = configuration["ClientBaseUrl"];

        // Dönüş adresi istekteki Host başlığından türetilmiyor: o değeri çağıran belirler.
        if (string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(clientSecret)
            || string.IsNullOrWhiteSpace(clientBaseUrl))
            return null;

        var redirectUri = clientBaseUrl.TrimEnd('/') + CallbackPath;

        if (this == Google)
            return new ExternalLoginSettings(clientId, clientSecret, redirectUri,
                "https://accounts.google.com/o/oauth2/v2/auth",
                "https://oauth2.googleapis.com/token",
                "https://accounts.google.com/.well-known/openid-configuration");

        // appsettings bu alanı boş dizgeyle taşıyor; "??" onu yakalamaz ve adres bozulurdu.
        var tenant = section["TenantId"] is { } value && !string.IsNullOrWhiteSpace(value)
            ? Uri.EscapeDataString(value.Trim())
            : "common";
        var authority = $"https://login.microsoftonline.com/{tenant}";

        return new ExternalLoginSettings(clientId, clientSecret, redirectUri,
            $"{authority}/oauth2/v2.0/authorize",
            $"{authority}/oauth2/v2.0/token",
            $"{authority}/v2.0/.well-known/openid-configuration");
    }

    /// <summary>
    /// Kimliğin değişmeyen anahtarı; eksik talep varsa null.
    ///
    /// <para>Microsoft'ta <c>oid</c> yalnızca kendi kiracısı içinde anlamlı, bu yüzden kiracıyla
    /// birlikte saklanıyor. Eski uç yalnızca <c>oid</c> yazıyordu; o kayıtlar doğrulanmamış
    /// bir token'dan geldiği için bilerek eşleşmiyor.</para>
    /// </summary>
    public string? ReadProviderKey(ClaimsIdentity identity)
    {
        if (this == Google)
            return identity.FindFirst("sub")?.Value is { Length: > 0 } subject ? subject : null;

        return Guid.TryParse(identity.FindFirst("tid")?.Value, out var tenantId)
               && Guid.TryParse(identity.FindFirst("oid")?.Value, out var objectId)
            ? $"{tenantId}:{objectId}"
            : null;
    }
}

internal sealed record ExternalLoginSettings(
    string ClientId,
    string ClientSecret,
    string RedirectUri,
    string AuthorizationEndpoint,
    string TokenEndpoint,
    string MetadataAddress);
