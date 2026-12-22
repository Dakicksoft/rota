using System.Security.Claims;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Rota.Api.Authentication;
using Rota.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Models;
using Rota.Application.Features.Orders;
using Rota.Application.Features.Orders.GetOrders;
using CleanArchitecture.Blazor.Infrastructure.Extensions;

namespace Rota.Api.Endpoints;

// ── İstek gövdeleri ─────────────────────────────────────────────────────────────
public sealed record CustomerRegisterRequest(string Name, string Email, string Password, string? Phone);
public sealed record CustomerLoginRequest(string Email, string Password);
public sealed record CustomerChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record CustomerForgotPasswordRequest(string Email);
public sealed record CustomerResetPasswordRequest(string Email, string Token, string NewPassword);
public sealed record CustomerVerifyEmailRequest(string Email, string Token);
public sealed record CustomerResendVerificationRequest(string Email);

/// <summary>Vitrine dönen oturum bilgisi. Parola özeti ya da jeton özeti asla yer almaz.</summary>
public sealed record CustomerSessionResponse(
    string Token, DateTime ExpiresAt, Guid CustomerId, string Name, string Email, bool EmailVerified);

/// <summary>Giriş yapmış müşterinin profili.</summary>
public sealed record CustomerProfileResponse(
    Guid CustomerId, string Name, string Email, bool EmailVerified);

/// <summary>
/// Storefront müşteri kimlik doğrulaması (<c>/storefront/v1/auth/*</c>).
///
/// <para>Tüm uçlar mağaza anahtarı ister (<c>Authorization: Bearer store_...</c>) — hangi
/// mağaza/kiracı kapsamında çalışıldığı oradan gelir. Giriş sonrası dönen jeton sonraki
/// isteklerde <c>Customer-Token</c> başlığıyla gönderilir.</para>
///
/// <para><b>Kötüye kullanım koruması:</b> uçlar IP başına dakikada 10 istekle sınırlı
/// (<c>auth</c> politikası) ve hesap düzeyinde 5 hatalı denemeden sonra 15 dakika kilitlenir.
/// Kayıt/sıfırlama yanıtları hesabın var olup olmadığını sızdırmaz.</para>
/// </summary>
public sealed class StorefrontAuthEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/storefront/v1/auth")
            .WithTags("storefront-auth")
            .RequireRateLimiting("auth")
            .RequireAuthorization(policy => policy
                .AddAuthenticationSchemes(StorefrontAuthDefaults.Scheme)
                .RequireAuthenticatedUser());

        // ── Kayıt ───────────────────────────────────────────────────────────────
        group.MapPost("/register", async (
                CustomerRegisterRequest request, ClaimsPrincipal user, HttpContext http,
                ICustomerAuthService auth, IEmailService email, IApplicationDbContext db,
                CancellationToken ct) =>
            {
                var (companyId, storeId) = Scope(user);
                var result = await auth.RegisterAsync(
                    companyId, storeId, request.Email, request.Password, request.Name,
                    request.Phone, UserAgent(http), ClientIp(http), ct);

                if (!result.Succeeded) return Results.UnprocessableEntity(new { error = result.Error });

                await TrySendVerificationAsync(result, storeId, http, email, db, ct);

                return Results.Ok(new CustomerSessionResponse(
                    result.Token!, result.ExpiresAt!.Value, result.ContactId!.Value,
                    result.Name ?? request.Name, result.Email!, result.EmailVerified));
            })
            .Produces<CustomerSessionResponse>()
            .WithSummary("Müşteri kaydı (self-servis)");

        // ── Giriş / çıkış ───────────────────────────────────────────────────────
        group.MapPost("/login", async (
                CustomerLoginRequest request, ClaimsPrincipal user, HttpContext http,
                ICustomerAuthService auth, CancellationToken ct) =>
            {
                var (companyId, storeId) = Scope(user);
                var result = await auth.LoginAsync(
                    companyId, storeId, request.Email, request.Password,
                    UserAgent(http), ClientIp(http), ct);

                return result.Succeeded
                    ? Results.Ok(new CustomerSessionResponse(
                        result.Token!, result.ExpiresAt!.Value, result.ContactId!.Value,
                        result.Name ?? "", result.Email!, result.EmailVerified))
                    : Results.Json(new { error = result.Error }, statusCode: StatusCodes.Status401Unauthorized);
            })
            .Produces<CustomerSessionResponse>()
            .WithSummary("Müşteri girişi");

        group.MapPost("/logout", async (HttpContext http, ICustomerAuthService auth, CancellationToken ct) =>
            {
                var token = http.Request.Headers[StorefrontAuthDefaults.CustomerTokenHeader].ToString();
                await auth.LogoutAsync(token, ct);
                return Results.NoContent();
            })
            .WithSummary("Çıkış — oturum jetonunu iptal eder");

        // ── Profil ──────────────────────────────────────────────────────────────
        group.MapGet("/me", (ClaimsPrincipal user) =>
                CustomerId(user) is { } contactId
                    ? Results.Ok(new CustomerProfileResponse(
                        contactId,
                        user.FindFirstValue(StorefrontAuthDefaults.CustomerNameClaim) ?? "",
                        user.FindFirstValue(ClaimTypes.Email) ?? "",
                        user.FindFirstValue(StorefrontAuthDefaults.CustomerEmailVerifiedClaim) == "true"))
                    : Results.Unauthorized())
            .Produces<CustomerProfileResponse>()
            .WithSummary("Giriş yapmış müşterinin profili");

        // Müşterinin kendi sipariş geçmişi — yalnızca kendi kayıtları döner.
        group.MapGet("/orders", async (ClaimsPrincipal user, ISender sender,
                int page = 1, int pageSize = 20) =>
            {
                if (CustomerId(user) is not { } contactId) return Results.Unauthorized();

                return Results.Ok(await sender.Send(new GetOrdersQuery(
                    page, Math.Clamp(pageSize, 1, 100), CustomerId: contactId)));
            })
            .Produces<PaginatedResult<OrderDto>>()
            .WithSummary("Müşterinin kendi siparişleri");

        group.MapPost("/change-password", async (
                CustomerChangePasswordRequest request, ClaimsPrincipal user,
                ICustomerAuthService auth, CancellationToken ct) =>
            {
                if (AccountId(user) is not { } accountId) return Results.Unauthorized();

                var result = await auth.ChangePasswordAsync(
                    accountId, request.CurrentPassword, request.NewPassword, ct);

                // Parola değişince tüm oturumlar düşer; istemci yeniden giriş yapmalı.
                return result.Succeeded
                    ? Results.Ok(new { message = "Parolanız değiştirildi. Lütfen tekrar giriş yapın." })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .WithSummary("Parola değiştir");

        // ── Parola sıfırlama ────────────────────────────────────────────────────
        group.MapPost("/forgot-password", async (
                CustomerForgotPasswordRequest request, ClaimsPrincipal user, HttpContext http,
                ICustomerAuthService auth, IEmailService email, IApplicationDbContext db,
                CancellationToken ct) =>
            {
                var (companyId, storeId) = Scope(user);
                var token = await auth.RequestPasswordResetAsync(companyId, request.Email, ct);

                if (token is not null)
                {
                    var link = BuildLink(http, await StoreSlugAsync(db, storeId, ct),
                        "reset-password", request.Email, token);
                    await email.SendPasswordResetEmailAsync(request.Email, link, ct);
                }

                // Hesap bulunamasa da aynı yanıt — adresin kayıtlı olup olmadığı sızdırılmaz.
                return Results.Ok(new { message = "Adres kayıtlıysa sıfırlama bağlantısı gönderildi." });
            })
            .WithSummary("Parola sıfırlama bağlantısı iste");

        group.MapPost("/reset-password", async (
                CustomerResetPasswordRequest request, ClaimsPrincipal user,
                ICustomerAuthService auth, CancellationToken ct) =>
            {
                var (companyId, _) = Scope(user);
                var result = await auth.ResetPasswordAsync(
                    companyId, request.Email, request.Token, request.NewPassword, ct);

                return result.Succeeded
                    ? Results.Ok(new { message = "Parolanız güncellendi." })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .WithSummary("Parolayı sıfırla");

        // ── E-posta doğrulama ───────────────────────────────────────────────────
        group.MapPost("/verify-email", async (
                CustomerVerifyEmailRequest request, ClaimsPrincipal user,
                ICustomerAuthService auth, CancellationToken ct) =>
            {
                var (companyId, _) = Scope(user);
                var result = await auth.ConfirmEmailAsync(companyId, request.Email, request.Token, ct);

                return result.Succeeded
                    ? Results.Ok(new { message = "E-posta adresiniz doğrulandı." })
                    : Results.UnprocessableEntity(new { error = result.Error });
            })
            .WithSummary("E-posta adresini doğrula");

        group.MapPost("/resend-verification", async (
                CustomerResendVerificationRequest request, ClaimsPrincipal user, HttpContext http,
                ICustomerAuthService auth, IEmailService email, IApplicationDbContext db,
                CancellationToken ct) =>
            {
                var (companyId, storeId) = Scope(user);
                var token = await auth.ResendEmailVerificationAsync(companyId, request.Email, ct);

                if (token is not null)
                {
                    var store = await StoreSlugAsync(db, storeId, ct);
                    await email.SendCustomerEmailVerificationAsync(
                        request.Email, store.Name,
                        BuildLink(http, store, "verify-email", request.Email, token), ct);
                }

                return Results.Ok(new { message = "Doğrulama bağlantısı gönderildi." });
            })
            .WithSummary("Doğrulama e-postasını yeniden gönder");
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    private static (Guid CompanyId, Guid StoreId) Scope(ClaimsPrincipal user) =>
        (Guid.TryParse(user.FindFirstValue(ApplicationClaimTypes.CompanyId), out var c) ? c : Guid.Empty,
         Guid.TryParse(user.FindFirstValue(StorefrontAuthDefaults.StoreIdClaim), out var s) ? s : Guid.Empty);

    private static Guid? CustomerId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(StorefrontAuthDefaults.CustomerIdClaim), out var id) ? id : null;

    private static Guid? AccountId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(StorefrontAuthDefaults.CustomerAccountIdClaim), out var id) ? id : null;

    private static string? UserAgent(HttpContext http) =>
        http.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;

    private static string? ClientIp(HttpContext http) =>
        http.Connection.RemoteIpAddress?.ToString();

    private sealed record StoreRef(string Name, string Slug);

    private static async Task<StoreRef> StoreSlugAsync(
        IApplicationDbContext db, Guid storeId, CancellationToken ct)
    {
        // Kiracı süzgeci burada devrede değil (müşteri panel kullanıcısı değil) — mağaza
        // kimliği zaten doğrulanmış anahtardan geliyor.
        var store = await db.Stores.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Id == storeId, ct);

        return new StoreRef(store?.Name ?? "Mağaza", store?.Slug ?? "");
    }

    /// <summary>
    /// Doğrulama/sıfırlama bağlantısı. Vitrin ayrı bir uygulama olduğu için adres
    /// <c>Storefront:PublicBaseUrl</c> ile yapılandırılır; yoksa API kökü kullanılır
    /// (geliştirmede bağlantı yine tıklanabilir olsun diye).
    /// </summary>
    private static string BuildLink(
        HttpContext http, StoreRef store, string path, string email, string token)
    {
        var configured = http.RequestServices
            .GetService<Microsoft.Extensions.Configuration.IConfiguration>()?["Storefront:PublicBaseUrl"];

        var baseUrl = string.IsNullOrWhiteSpace(configured)
            ? $"{http.Request.Scheme}://{http.Request.Host}"
            : configured.TrimEnd('/');

        var query = $"?store={Uri.EscapeDataString(store.Slug)}"
                    + $"&email={Uri.EscapeDataString(email)}"
                    + $"&token={Uri.EscapeDataString(token)}";

        return $"{baseUrl}/{path}{query}";
    }

    /// <summary>
    /// Kayıt sonrası doğrulama e-postası. Gönderim başarısız olsa bile kayıt geçerli kalır —
    /// müşteri "yeniden gönder" ile tekrar isteyebilir.
    /// </summary>
    private static async Task TrySendVerificationAsync(
        CustomerAuthResult result, Guid storeId, HttpContext http,
        IEmailService email, IApplicationDbContext db, CancellationToken ct)
    {
        if (result.VerificationToken is null || result.Email is null) return;

        try
        {
            var store = await StoreSlugAsync(db, storeId, ct);
            await email.SendCustomerEmailVerificationAsync(
                result.Email, store.Name,
                BuildLink(http, store, "verify-email", result.Email, result.VerificationToken), ct);
        }
        catch (Exception ex)
        {
            http.RequestServices.GetService<ILoggerFactory>()
                ?.CreateLogger<StorefrontAuthEndpointRegistrar>()
                .LogWarning(ex, "Müşteri doğrulama e-postası gönderilemedi (mağaza {StoreId})", storeId);
        }
    }
}
