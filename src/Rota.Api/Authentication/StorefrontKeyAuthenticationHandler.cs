using System.Security.Claims;
using System.Text.Encodings.Web;
using CleanArchitecture.Blazor.Infrastructure.Extensions;
using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Rota.Api.Authentication;

/// <summary>Storefront şema sabitleri ve müşteriye özgü claim adları.</summary>
public static class StorefrontAuthDefaults
{
    public const string Scheme = "StorefrontKey";

    /// <summary>Mağazayı taşıyan claim — istekler bu mağazanın kapsamında değerlendirilir.</summary>
    public const string StoreIdClaim = "storefront_store_id";

    /// <summary>Giriş yapmış müşteriyi (Fleet-Ops <c>Contact</c>) taşıyan claim.</summary>
    public const string CustomerIdClaim = "storefront_customer_id";

    /// <summary>Müşterinin giriş hesabı (<c>CustomerAccount</c>) kimliği.</summary>
    public const string CustomerAccountIdClaim = "storefront_customer_account_id";

    /// <summary>Müşterinin adı — vitrinin "Merhaba X" için tekrar sorgu atmasına gerek kalmasın.</summary>
    public const string CustomerNameClaim = "storefront_customer_name";

    /// <summary>E-postası doğrulanmış müşteriler için "true".</summary>
    public const string CustomerEmailVerifiedClaim = "storefront_customer_email_verified";

    /// <summary>Müşteri oturum başlığı — mağaza anahtarına ek olarak gönderilir.</summary>
    public const string CustomerTokenHeader = "Customer-Token";
}

/// <summary>
/// Müşteriye dönük <c>/storefront/v1</c> API'sinin kimlik doğrulaması (Fleetbase
/// <c>SetStorefrontSession</c> karşılığı). Taşıyıcı jeton <b>mağazanın public anahtarıdır</b>
/// (<c>store_...</c>) — sır değildir, yalnızca hangi mağaza ve hangi şirket kapsamında
/// çalışıldığını belirler; bu yüzden yetki olarak sadece katalog/sepet uçlarına erişim verir.
///
/// <para>
/// İsteğe bağlı <c>Customer-Token</c> başlığı giriş yapmış müşteriyi taşır. Jeton
/// <see cref="ICustomerAuthService"/> tarafından üretilen <b>rastgele oturum jetonudur</b>;
/// veritabanında yalnızca SHA-256 özeti durur, süresi ve iptal durumu her istekte denetlenir ve
/// jeton <b>yalnızca açıldığı mağazada</b> geçerlidir. Tahmin edilebilir bir kimlik (ör. ham
/// <c>Contact</c> GUID'i) kabul edilmez.
/// </para>
/// </summary>
public sealed class StorefrontKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IServiceScopeFactory scopeFactory)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!TryExtractStoreKey(out var storeKey))
            return AuthenticateResult.NoResult();

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // İstek henüz kiracıyı bilmediğinden mağaza global olarak (filtresiz) aranır; bulunan
        // mağazanın CompanyId'si bundan sonraki tüm sorguların kapsamını belirler.
        var store = await db.Stores
            .IgnoreQueryFilters()
            .Where(s => s.Key == storeKey && s.Deleted == null)
            .Select(s => new { s.Id, s.CompanyId, s.Name, s.Online })
            .FirstOrDefaultAsync();

        if (store is null)
            return AuthenticateResult.Fail("Geçersiz mağaza anahtarı.");

        if (!store.Online)
            return AuthenticateResult.Fail("Mağaza şu anda kapalı.");

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, store.Id.ToString()),
            new(ClaimTypes.Name, store.Name),
            new(ApplicationClaimTypes.CompanyId, store.CompanyId.ToString()),
            new(StorefrontAuthDefaults.StoreIdClaim, store.Id.ToString()),
        };

        // Müşteri oturumu: jeton bu mağazaya ait, süresi geçmemiş ve iptal edilmemiş olmalı.
        // Geçersiz jeton isteği reddetmez — müşteri yalnızca "anonim" kabul edilir, katalog
        // ve sepet uçları çalışmaya devam eder.
        if (Request.Headers.TryGetValue(StorefrontAuthDefaults.CustomerTokenHeader, out var customerToken)
            && !string.IsNullOrWhiteSpace(customerToken))
        {
            var auth = scope.ServiceProvider.GetRequiredService<ICustomerAuthService>();
            var session = await auth.ValidateTokenAsync(customerToken.ToString(), store.Id);

            if (session is not null && session.CompanyId == store.CompanyId)
            {
                claims.Add(new Claim(StorefrontAuthDefaults.CustomerIdClaim, session.ContactId.ToString()));
                claims.Add(new Claim(StorefrontAuthDefaults.CustomerAccountIdClaim, session.CustomerAccountId.ToString()));
                claims.Add(new Claim(StorefrontAuthDefaults.CustomerNameClaim, session.Name));
                claims.Add(new Claim(ClaimTypes.Email, session.Email));
                claims.Add(new Claim(StorefrontAuthDefaults.CustomerEmailVerifiedClaim,
                    session.EmailVerified ? "true" : "false"));
            }
        }

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        return AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    private bool TryExtractStoreKey(out string key)
    {
        key = string.Empty;
        string? header = Request.Headers.Authorization;
        if (string.IsNullOrWhiteSpace(header)) return false;

        const string bearer = "Bearer ";
        if (!header.StartsWith(bearer, StringComparison.OrdinalIgnoreCase)) return false;

        key = header[bearer.Length..].Trim();

        // Yalnızca mağaza anahtarları bu şemaya aittir; API anahtarları (rota_live_/rota_test_)
        // kendi şemasında değerlendirilir.
        return key.StartsWith("store_", StringComparison.Ordinal);
    }
}
