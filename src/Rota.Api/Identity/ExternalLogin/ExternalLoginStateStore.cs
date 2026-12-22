using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace Rota.Api.Identity.ExternalLogin;

/// <summary>Başlatılmış bir harici girişin, dönüşte doğrulanacak sırları.</summary>
/// <param name="LinkUserId">Doluysa akış giriş değil, bu hesaba kimlik bağlama akışıdır.</param>
internal sealed record ExternalLoginState(
    string State, string Nonce, string CodeVerifier, string? LinkUserId);

/// <summary>
/// <c>state</c> değerini tek kullanımlık ve tarayıcıya bağlı kılar.
///
/// <para>Sırlar şifreli bir çerezde duruyor: dönüşü getiren tarayıcı, girişi başlatan
/// tarayıcı değilse çerez yoktur ve giriş reddedilir. Bu olmadan saldırgan kendi kodunu
/// kurbanın tarayıcısına taşıyıp onu kendi hesabına sokabilirdi.</para>
///
/// <para>Kullanılmış değerler bellekte tutuluyor. Süreç yeniden başlarsa liste boşalır; o
/// durumda da çerez süresi, sağlayıcının tek kullanımlık kodu ve PKCE korumaya devam eder.</para>
/// </summary>
internal sealed class ExternalLoginStateStore(
    IDataProtectionProvider dataProtection, IHostEnvironment environment, TimeProvider timeProvider)
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _consumed = new();

    public ExternalLoginState Begin(HttpContext context, ExternalLoginProvider provider, string? linkUserId)
    {
        var login = new ExternalLoginState(RandomValue(), RandomValue(), RandomValue(), linkUserId);

        context.Response.Cookies.Append(
            CookieName(provider),
            Protector(provider).Protect(JsonSerializer.Serialize(login), Lifetime),
            CookieOptions(Lifetime));

        return login;
    }

    /// <summary>Çerezdeki girişi doğrulayıp tüketir; eşleşmiyorsa ya da kullanılmışsa null.</summary>
    public ExternalLoginState? Consume(HttpContext context, ExternalLoginProvider provider, string? state)
    {
        if (string.IsNullOrEmpty(state)
            || !context.Request.Cookies.TryGetValue(CookieName(provider), out var cookie)
            || string.IsNullOrEmpty(cookie))
            return null;

        ExternalLoginState? login;
        try
        {
            login = JsonSerializer.Deserialize<ExternalLoginState>(Protector(provider).Unprotect(cookie));
        }
        catch (CryptographicException)
        {
            // Süresi geçmiş, kurcalanmış ya da başka sağlayıcı için üretilmiş çerez.
            return null;
        }

        if (login is null || !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(login.State), Encoding.UTF8.GetBytes(state)))
            return null;

        context.Response.Cookies.Delete(CookieName(provider), CookieOptions(maxAge: null));

        return TryMarkConsumed(login.State) ? login : null;
    }

    private bool TryMarkConsumed(string state)
    {
        var now = timeProvider.GetUtcNow();

        foreach (var (key, expiresAt) in _consumed)
            if (expiresAt < now)
                _consumed.TryRemove(key, out _);

        // Çerezin ömründen uzun tutuluyor ki kayıt silindiğinde çerez zaten geçersiz olsun.
        return _consumed.TryAdd(state, now + Lifetime + Lifetime);
    }

    private ITimeLimitedDataProtector Protector(ExternalLoginProvider provider) =>
        dataProtection.CreateProtector("Rota.ExternalLogin.State", provider.Name).ToTimeLimitedDataProtector();

    // "__Host-" öneki, başka bir alt alan adının bu çerezi ezmesini tarayıcıda engeller.
    // Secure zorunlu kıldığı için http ile çalışılabilen geliştirme ortamında kullanılamıyor.
    private string CookieName(ExternalLoginProvider provider) =>
        (environment.IsDevelopment() ? "" : "__Host-") + "Rota.ExternalLogin." + provider.Name;

    private CookieOptions CookieOptions(TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = !environment.IsDevelopment(),
        SameSite = SameSiteMode.Lax,
        Path = "/",
        MaxAge = maxAge,
        IsEssential = true,
    };

    private static string RandomValue() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
}
