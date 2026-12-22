using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using CleanArchitecture.Blazor.Infrastructure.Extensions;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Identities;
using Rota.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Rota.Api.Authentication;

/// <summary>
/// API anahtarı kimlik-doğrulama şeması (Fleetbase <c>flb_live_</c>/<c>flb_test_</c> HTTP Basic
/// karşılığı). <c>Authorization: Bearer &lt;anahtar&gt;</c> ya da <c>Basic base64(anahtar:)</c>
/// başlığından anahtarı çıkarır, SHA-256 özetinden <see cref="ApiKey"/>'i bulur, kullanılabilirliği
/// doğrular ve principal'ı kurar: <b>CompanyId</b> (çok-kiracılık kapsamı) + anahtarın IAM rolünün
/// <b>Permission</b> claim'leri (kullanıcı girişiyle aynı yetki modeli).
///
/// Not: Sıcak yolda scope sızıntısını önlemek için DbContext'i <see cref="IServiceScopeFactory"/>
/// ile kendi scope'unda çözer. <c>LastUsedAt</c> güncellemesi bu artımda ertelendi (read-only).
/// </summary>
public sealed class ApiKeyAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly IApiKeyService _apiKeyService;
    private readonly IServiceScopeFactory _scopeFactory;

    public ApiKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IApiKeyService apiKeyService,
        IServiceScopeFactory scopeFactory)
        : base(options, logger, encoder)
    {
        _apiKeyService = apiKeyService;
        _scopeFactory = scopeFactory;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!TryExtractKey(out var presentedKey))
            return AuthenticateResult.NoResult();

        var hash = _apiKeyService.ComputeHash(presentedKey);

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        var apiKey = await db.ApiKeys
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(k => k.KeyHash == hash);

        if (apiKey is null || !apiKey.IsUsable(DateTime.UtcNow))
            return AuthenticateResult.Fail("Geçersiz veya süresi dolmuş API anahtarı.");

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, apiKey.Id.ToString()),
            new(ClaimTypes.Name, apiKey.Name),
            new(ApplicationClaimTypes.CompanyId, apiKey.CompanyId.ToString()),
            new("api_key_env", apiKey.Environment.ToString()),
        };

        // Anahtarın IAM rolünün izinlerini Permission claim'i olarak ekle.
        var role = await roleManager.FindByNameAsync(apiKey.Role);
        if (role is not null)
        {
            foreach (var claim in await roleManager.GetClaimsAsync(role))
                if (claim.Type == Permissions.ClaimType)
                    claims.Add(new Claim(Permissions.ClaimType, claim.Value));
        }

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return AuthenticateResult.Success(ticket);
    }

    private bool TryExtractKey(out string key)
    {
        key = string.Empty;
        string? header = Request.Headers.Authorization;
        if (string.IsNullOrWhiteSpace(header))
            return false;

        const string bearer = "Bearer ";
        if (header.StartsWith(bearer, StringComparison.OrdinalIgnoreCase))
        {
            key = header[bearer.Length..].Trim();
            return key.Length > 0;
        }

        // Basic base64(anahtar:) — Fleetbase paritesi (anahtar kullanıcı adı, parola boş).
        const string basic = "Basic ";
        if (header.StartsWith(basic, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header[basic.Length..].Trim()));
                key = decoded.Split(':', 2)[0].Trim();
                return key.Length > 0;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        return false;
    }
}
