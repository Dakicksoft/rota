using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Persistence;
using CleanArchitecture.Blazor.Infrastructure.Extensions;
using Rota.Infrastructure.Services;

namespace Rota.Api.Authentication;

public static class PortalAuthDefaults
{
    public const string Scheme = "PortalKey";

    /// <summary>Portalın kiracıyı seçtiği anahtar; <c>Authorization: Bearer portal_...</c>.</summary>
    public const string KeyPrefix = "portal_";

    /// <summary>Giriş yapmış müşteriyi (Fleet-Ops <c>Contact</c>) taşıyan claim.</summary>
    public const string CustomerIdClaim = "portal_customer_id";

    /// <summary>Müşterinin giriş hesabı (<c>CustomerAccount</c>) kimliği.</summary>
    public const string CustomerAccountIdClaim = "portal_customer_account_id";

    /// <summary>Müşterinin adı — portalın "Merhaba X" için tekrar sorgu atmasına gerek kalmasın.</summary>
    public const string CustomerNameClaim = "portal_customer_name";

    /// <summary>E-postası doğrulanmış müşteriler için "true".</summary>
    public const string CustomerEmailVerifiedClaim = "portal_customer_email_verified";

    /// <summary>Müşteri oturum başlığı — portal anahtarına ek olarak gönderilir.</summary>
    public const string CustomerTokenHeader = "Customer-Token";
}

/// <summary>
/// Kurumsal müşteri portalının kimlik şeması.
///
/// <para>İki aşamalı, vitrindekiyle aynı desen: önce <c>Authorization: Bearer portal_...</c>
/// anahtarı kiracıyı seçer, sonra varsa <c>Customer-Token</c> başlığı müşteriyi tanır.
/// Anahtar tek başına kimlik vermez — yalnızca "hangi şirketin portalı" sorusunu
/// yanıtlar. Giriş ekranının çalışabilmesi için bu ayrım şart: kullanıcı henüz
/// kimliğini belirtmeden hangi kiracıda arama yapılacağı bilinmeli.</para>
///
/// <para><b>Vitrinden ayrı olmasının sebebi:</b> portal bir mağazaya değil şirkete bağlı
/// ve bir şirketin hiç mağazası olmayabilir. Ayrıca jetonlar da ayrık tutuluyor: vitrinde
/// alınmış bir oturumla sevkiyat ve fatura verisine ulaşılmamalı.</para>
/// </summary>
public sealed class PortalKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IServiceScopeFactory scopeFactory)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out var header))
            return AuthenticateResult.NoResult();

        var raw = header.ToString();
        if (!raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var portalKey = raw["Bearer ".Length..].Trim();

        // Başka şemaların anahtarlarına (api_..., store_...) burada karışılmıyor:
        // önek tutmuyorsa bu şema sessizce çekiliyor ve sıradaki şema deneniyor.
        if (!portalKey.StartsWith(PortalAuthDefaults.KeyPrefix, StringComparison.Ordinal))
            return AuthenticateResult.NoResult();

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // İstek henüz kiracıyı bilmediğinden şirket global olarak (filtresiz) aranır;
        // bulunan şirketin kimliği bundan sonraki tüm sorguların kapsamını belirler.
        var company = await db.Companies
            .IgnoreQueryFilters()
            .Where(c => c.PortalKey == portalKey && c.Deleted == null)
            .Select(c => new { c.Id, c.Name })
            .FirstOrDefaultAsync();

        if (company is null)
            return AuthenticateResult.Fail("Geçersiz portal anahtarı.");

        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, company.Name),
            new(ApplicationClaimTypes.CompanyId, company.Id.ToString()),
        };

        // Müşteri oturumu isteğe bağlı: geçersiz jeton isteği reddetmiyor, yalnızca
        // "anonim" kabul ediliyor — giriş ve parola sıfırlama uçları öyle çalışmalı.
        if (Request.Headers.TryGetValue(PortalAuthDefaults.CustomerTokenHeader, out var token)
            && !string.IsNullOrWhiteSpace(token))
        {
            var auth = scope.ServiceProvider.GetRequiredService<ICustomerAuthService>();
            var session = await auth.ValidatePortalTokenAsync(token.ToString(), company.Id);

            if (session is not null)
            {
                claims.Add(new Claim(PortalAuthDefaults.CustomerIdClaim, session.ContactId.ToString()));
                claims.Add(new Claim(PortalAuthDefaults.CustomerAccountIdClaim, session.CustomerAccountId.ToString()));
                claims.Add(new Claim(PortalAuthDefaults.CustomerNameClaim, session.Name));
                claims.Add(new Claim(ClaimTypes.Email, session.Email));
                claims.Add(new Claim(PortalAuthDefaults.CustomerEmailVerifiedClaim,
                    session.EmailVerified ? "true" : "false"));
            }
        }

        var identity = new ClaimsIdentity(claims, PortalAuthDefaults.Scheme);
        var principal = new ClaimsPrincipal(identity);

        return AuthenticateResult.Success(
            new AuthenticationTicket(principal, PortalAuthDefaults.Scheme));
    }
}
