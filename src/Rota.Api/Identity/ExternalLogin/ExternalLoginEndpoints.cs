using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rota.Domain.Identities;

namespace Rota.Api.Identity.ExternalLogin;

/// <summary>
/// Google ve Microsoft ile giriş uçları.
///
/// <para><b>Hesap nasıl seçiliyor:</b> yalnızca <c>user_logins</c> kaydından. Sağlayıcının
/// söylediği e-posta hesap seçmek için kullanılmaz: Microsoft'ta her kiracının yöneticisi
/// kendi kullanıcısına istediği e-postayı yazabilir, yani o talep sahiplik kanıtı değildir.</para>
///
/// <para><b>Kimlik nasıl bağlanıyor:</b> kullanıcı hesabında oturum açmışken
/// <c>linkUrl</c> ile başlatır; dönüşte oturum hâlâ aynı kullanıcıya ait olmalıdır.</para>
///
/// <para><b>Hesap açılmıyor:</b> kayıt tek kapıdan, <c>/account/signup</c>'tan geçiyor. Buradan
/// açılan bir hesabın şirketi olmazdı ve zaten giriş yapamazdı.</para>
/// </summary>
internal static class ExternalLoginEndpoints
{
    public static IServiceCollection AddExternalLogin(this IServiceCollection services)
    {
        services.AddDataProtection();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ExternalLoginStateStore>();
        services.AddSingleton<ExternalLoginTokenClient>();

        return services;
    }

    public static void MapExternalLoginEndpoints(this IEndpointRouteBuilder routes)
    {
        MapProvider(routes, ExternalLoginProvider.Google);
        MapProvider(routes, ExternalLoginProvider.Microsoft);
    }

    private static void MapProvider(IEndpointRouteBuilder routes, ExternalLoginProvider provider)
    {
        routes.MapGet($"/{provider.RouteSegment}/loginUrl", (
                HttpContext context,
                [FromServices] IConfiguration configuration,
                [FromServices] ExternalLoginStateStore states) =>
                Begin(context, provider, configuration, states, linkUserId: null))
            .Produces<string>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithSummary($"{provider.Name} giriş URL'si oluştur")
            .WithDescription("Sağlayıcının yetkilendirme adresini üretir ve girişi bu tarayıcıya bağlayan çerezi verir.");

        // Girişten ayrı bir uç: hangi akışın başladığına istemcinin gönderdiği bir değer değil,
        // yetkilendirme karar veriyor.
        routes.MapGet($"/{provider.RouteSegment}/linkUrl", (
                HttpContext context,
                [FromServices] IConfiguration configuration,
                [FromServices] ExternalLoginStateStore states,
                [FromServices] UserManager<ApplicationUser> userManager) =>
                userManager.GetUserId(context.User) is { } userId
                    ? Begin(context, provider, configuration, states, userId)
                    : Results.Unauthorized())
            .RequireAuthorization()
            .Produces<string>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .WithSummary($"{provider.Name} hesabı bağlama URL'si oluştur")
            .WithDescription("Oturum açmış kullanıcının hesabına harici kimlik bağlama akışını başlatır.");

        routes.MapPost($"/{provider.RouteSegment}/signIn", async (
                HttpContext context,
                [FromServices] IConfiguration configuration,
                [FromServices] ExternalLoginStateStore states,
                [FromServices] ExternalLoginTokenClient tokens,
                [FromServices] UserManager<ApplicationUser> userManager,
                [FromServices] SignInManager<ApplicationUser> signInManager,
                [FromQuery] string state,
                [FromQuery] string code) =>
            {
                if (provider.ReadSettings(configuration) is not { } settings)
                    return NotConfigured(provider);

                if (string.IsNullOrEmpty(code) || states.Consume(context, provider, state) is not { } login)
                    return Rejected("Giriş isteği geçersiz ya da süresi dolmuş. Lütfen yeniden deneyin.");

                var identity = await tokens.RedeemAsync(settings, login, code, context.RequestAborted);

                if (identity is null || provider.ReadProviderKey(identity) is not { } providerKey)
                    return Rejected($"{provider.Name} kimliğiniz doğrulanamadı. Lütfen yeniden deneyin.");

                return login.LinkUserId is { } linkUserId
                    ? await LinkAsync(context, provider, providerKey, linkUserId, userManager)
                    : await SignInAsync(provider, providerKey, signInManager);
            })
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithSummary($"{provider.Name} ile harici girişi tamamla")
            .WithDescription("Yetkilendirme kodunu değiştirir, id_token'ı doğrular ve bağlı hesapla giriş yapar; akış bağlama olarak başlatıldıysa kimliği oturum açmış kullanıcının hesabına bağlar.");
    }

    private static IResult Begin(
        HttpContext context, ExternalLoginProvider provider, IConfiguration configuration,
        ExternalLoginStateStore states, string? linkUserId)
    {
        if (provider.ReadSettings(configuration) is not { } settings)
            return NotConfigured(provider);

        var login = states.Begin(context, provider, linkUserId);

        return Results.Ok(QueryHelpers.AddQueryString(settings.AuthorizationEndpoint,
            new Dictionary<string, string?>
            {
                ["response_type"] = "code",
                ["response_mode"] = "query",
                ["client_id"] = settings.ClientId,
                ["redirect_uri"] = settings.RedirectUri,
                ["scope"] = "openid profile",
                ["state"] = login.State,
                ["nonce"] = login.Nonce,
                ["code_challenge"] = WebEncoders.Base64UrlEncode(
                    SHA256.HashData(Encoding.ASCII.GetBytes(login.CodeVerifier))),
                ["code_challenge_method"] = "S256",
            }));
    }

    private static async Task<IResult> SignInAsync(
        ExternalLoginProvider provider, string providerKey, SignInManager<ApplicationUser> signInManager)
    {
        signInManager.AuthenticationScheme = IdentityConstants.ApplicationScheme;
        var result = await signInManager.ExternalLoginSignInAsync(
            provider.Name, providerKey, provider.IsPersistent);

        if (result.Succeeded) return Results.Ok();

        return Rejected(result.RequiresTwoFactor
            ? "Hesabınızda iki adımlı doğrulama açık. E-posta ve şifrenizle giriş yapın."
            : $"Bu {provider.Name} hesabıyla giriş yapılamıyor. E-posta ve şifrenizle giriş yapın.");
    }

    private static async Task<IResult> LinkAsync(
        HttpContext context, ExternalLoginProvider provider, string providerKey, string linkUserId,
        UserManager<ApplicationUser> userManager)
    {
        // Akış sürerken oturum değişmiş olabilir; kimlik yalnızca başlatan hesaba bağlanır.
        if (await userManager.GetUserAsync(context.User) is not { } user
            || !string.Equals(await userManager.GetUserIdAsync(user), linkUserId, StringComparison.OrdinalIgnoreCase))
            return Rejected("Hesap bağlama, başlatan oturumla tamamlanmalı. Lütfen yeniden deneyin.");

        var owner = await userManager.FindByLoginAsync(provider.Name, providerKey);
        if (owner is not null)
            return owner.Id == user.Id
                ? Results.Ok()
                : Rejected($"Bu {provider.Name} hesabı bağlanamıyor.");

        var result = await userManager.AddLoginAsync(
            user, new UserLoginInfo(provider.Name, providerKey, provider.Name));

        return result.Succeeded ? Results.Ok() : Rejected($"Bu {provider.Name} hesabı bağlanamıyor.");
    }

    private static IResult NotConfigured(ExternalLoginProvider provider) =>
        Rejected($"{provider.Name} ile giriş yapılandırılmamış.");

    private static IResult Rejected(string detail) =>
        Results.Problem(detail, statusCode: StatusCodes.Status400BadRequest);
}
