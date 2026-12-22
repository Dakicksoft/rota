// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Rota.Application.Common.Contracts;
using System.Diagnostics;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Rota.Domain.Identities;
using Rota.Infrastructure.Persistence;
using Google.Apis.Auth;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
namespace Rota.Api;

public static class IdentityApiAdditionalEndpointsExtensions
{
    // Validate the email address using DataAnnotations like the UserValidator does when RequireUniqueEmail = true.
    private static readonly EmailAddressAttribute _emailAddressAttribute = new();

    public static IEndpointRouteBuilder MapIdentityApiAdditionalEndpoints<TUser>(this IEndpointRouteBuilder endpoints)
            where TUser : class, new()
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var emailSender = endpoints.ServiceProvider.GetRequiredService<IEmailSender<TUser>>();
        var linkGenerator = endpoints.ServiceProvider.GetRequiredService<LinkGenerator>();
        var logger = endpoints.ServiceProvider.GetRequiredService<ILogger<IEndpointRouteBuilder>>();
        string? confirmEmailEndpointName = null;
        var routeGroup = endpoints.MapGroup("/account").WithTags("Authentication", "Account Management");
        routeGroup.MapPost("/logout", async (SignInManager<TUser> signInManager) =>
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
            logger.LogInformation("User has been logged out successfully.");
            return Results.Ok();
        })
        .RequireAuthorization()
        .WithSummary("Kullanıcı çıkışı yap")
        .WithDescription("Giriş yapmış kullanıcının oturumunu kapatır. Bu endpoint çağrılmadan önce kullanıcının yetkilendirilmiş olması gerekir; başarılı çıkışta HTTP 200 OK döner.");

        routeGroup.MapGet("/profile", async Task<Results<Ok<ProfileResponse>, ValidationProblem, NotFound>>
            (ClaimsPrincipal claimsPrincipal, HttpContext context) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            if (await userManager.GetUserAsync(claimsPrincipal) is not { } user)
            {
                return TypedResults.NotFound();
            }
            logger.LogInformation("User profile retrieved successfully.");
            return TypedResults.Ok(await CreateInfoResponseAsync(user, userManager));
        })
        .RequireAuthorization()
        .WithSummary("Kullanıcı profilini getir")
        .WithDescription("Giriş yapmış kullanıcının profil bilgilerini döner. " +
         "Kullanıcı bulunamazsa 404 döner. Yetkilendirme gerektirir.");


        routeGroup.MapPost("/profile", async Task<Results<Ok<ProfileResponse>, ValidationProblem, NotFound>>
            (ClaimsPrincipal claimsPrincipal, [FromBody] ProfileRequest request, HttpContext context) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            if (await userManager.GetUserAsync(claimsPrincipal) is not { } user)
            {
                return TypedResults.NotFound();
            }

            if (!string.IsNullOrEmpty(request.Email) && !_emailAddressAttribute.IsValid(request.Email))
            {
                return CreateValidationProblem(IdentityResult.Failed(userManager.ErrorDescriber.InvalidEmail(request.Email)));
            }
            if (user is not ApplicationUser appUser)
                throw new InvalidCastException($"The provided user must be of type {nameof(ApplicationUser)}.");

            appUser.UserName = request.Username;
            appUser.FirstName = request.FirstName;
            appUser.LastName = request.LastName;
            appUser.TimeZoneId = request.TimeZoneId;
            appUser.AvatarUrl = request.AvatarUrl;

           
            var updateResult = await userManager.UpdateAsync(user).ConfigureAwait(false);
            if (!updateResult.Succeeded)
            {
                return CreateValidationProblem(updateResult);
            }
            if (!string.IsNullOrEmpty(request.Email))
            {
                var email = await userManager.GetEmailAsync(user);

                if (email != request.Email)
                {
                    await SendConfirmationEmailAsync(user, userManager, context, request.Email, isChange: true);
                }
            }

            return TypedResults.Ok(await CreateInfoResponseAsync(user, userManager));
        })
        .RequireAuthorization()
        .Produces<ProfileResponse>(StatusCodes.Status200OK)
        .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Kullanıcı profilini güncelle")
        .WithDescription("Kullanıcının kullanıcı adı, e-posta, takma ad, avatar, saat dilimi ve dil kodu dahil profil bilgilerini günceller. E-posta değişirse yeni adrese onay e-postası gönderilir.");

        // ── Bülten aboneliği ─────────────────────────────────────────────────
        // Abonelik durumu tek doğruluk kaynağı olarak kullanıcı tablosundaki NewsletterConsentAt'tir;
        // Listmonk listesi buna göre senkron tutulur (abone olunca eklenir, çıkınca çıkarılır).

        routeGroup.MapGet("/newsletter", async Task<IResult> (ClaimsPrincipal claimsPrincipal, HttpContext context) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            if (await userManager.GetUserAsync(claimsPrincipal) is not { } user || user is not ApplicationUser appUser)
                return Results.NotFound();
            return Results.Ok(new { subscribed = appUser.NewsletterConsentAt is not null });
        })
        .RequireAuthorization()
        .WithSummary("Bülten abonelik durumunu getir")
        .WithDescription("Giriş yapan kullanıcının bültene abone olup olmadığını döner.");

        routeGroup.MapPost("/newsletter/subscribe", async Task<IResult> (ClaimsPrincipal claimsPrincipal, HttpContext context) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            if (await userManager.GetUserAsync(claimsPrincipal) is not { } user || user is not ApplicationUser appUser)
                return Results.NotFound();

            if (appUser.NewsletterConsentAt is null)
            {
                appUser.NewsletterConsentAt = DateTime.UtcNow;
                appUser.NewsletterConsentIp = context.Connection.RemoteIpAddress?.ToString();
                await userManager.UpdateAsync(user);
            }

            return Results.Ok(new { subscribed = true });
        })
        .RequireAuthorization()
        .WithSummary("Bültene abone ol")
        .WithDescription("Kullanıcıyı bültene abone eder: onay tarihini kaydeder ve Listmonk listesine ekler.");

        routeGroup.MapPost("/newsletter/unsubscribe", async Task<IResult> (ClaimsPrincipal claimsPrincipal, HttpContext context) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            if (await userManager.GetUserAsync(claimsPrincipal) is not { } user || user is not ApplicationUser appUser)
                return Results.NotFound();

            if (appUser.NewsletterConsentAt is not null)
            {
                appUser.NewsletterConsentAt = null;
                await userManager.UpdateAsync(user);
            }

            return Results.Ok(new { subscribed = false });
        })
        .RequireAuthorization()
        .WithSummary("Bülten aboneliğinden çık")
        .WithDescription("Kullanıcının bülten onayını kaldırır ve Listmonk listesinden çıkarır.");

        routeGroup.MapPost("/updateEmail", async Task<Results<Ok, ValidationProblem, NotFound>>
            (ClaimsPrincipal claimsPrincipal, [FromBody] UpdateEmailRequest request, HttpContext context) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            if (await userManager.GetUserAsync(claimsPrincipal) is not { } user)
            {
                return TypedResults.NotFound();
            }

            if (!string.IsNullOrEmpty(request.NewEmail) && !_emailAddressAttribute.IsValid(request.NewEmail))
            {
                return CreateValidationProblem(IdentityResult.Failed(userManager.ErrorDescriber.InvalidEmail(request.NewEmail)));
            }
            var email = await userManager.GetEmailAsync(user);
            if (email != request.NewEmail)
            {
                await SendConfirmationEmailAsync(user, userManager, context, request.NewEmail, isChange: true);
            }

            return TypedResults.Ok();
        })
        .RequireAuthorization()
        .Produces(StatusCodes.Status204NoContent)
        .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Kullanıcı e-posta adresini güncelle")
        .WithDescription("Kullanıcının e-posta adresini günceller; adres değişiyorsa yeni adrese bir onay e-postası gönderir.");


        routeGroup.MapPost("/signup", async Task<Results<Created, ValidationProblem>>
                ([FromBody] SignupRequest request, HttpContext context) =>
            {
                var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
                var db = context.RequestServices.GetRequiredService<IApplicationDbContext>();

                var user = new TUser();
                if (!userManager.SupportsUserEmail)
                {
                    throw new NotSupportedException($"{nameof(MapIdentityApiAdditionalEndpoints)} requires a user store with email support.");
                }
                if (user is not ApplicationUser appUser)
                    throw new InvalidCastException($"The provided user must be of type {nameof(ApplicationUser)}.");

                // ── Kiracı doğrulaması, kullanıcı yaratılmadan önce ──────────────────
                // Sıra önemli: önce kullanıcıyı yaratıp sonra şirkette takılırsak ortada
                // hiçbir şirkete bağlı olmayan, giriş yapınca boş ekran gören bir hesap
                // kalır. Kullanıcı ancak kiracı açılabileceği kesinleştikten sonra yaratılıyor.

                var taxNumber = request.TaxNumber.Trim();

                if (!TurkishIdentifiers.IsValidVkn(taxNumber))
                {
                    return CreateValidationProblem("InvalidTaxNumber",
                        "Girdiğiniz vergi kimlik numarası geçerli değil. 10 haneli VKN'nizi kontrol edin.");
                }

                // Bu sorgu yarışı çözmez (iki eşzamanlı kayıt ikisi de boş görebilir);
                // asıl koruma tax_number üzerindeki kısmi tekil indekste. Buradaki amaç
                // kullanıcıya veritabanı hatası yerine anlamlı bir mesaj verebilmek.
                var alreadyRegistered = await db.Companies
                    .AsNoTracking()
                    .AnyAsync(c => c.TaxNumber == taxNumber);

                if (alreadyRegistered)
                {
                    return CreateValidationProblem("DuplicateTaxNumber",
                        "Bu vergi kimlik numarasıyla kayıtlı bir şirket zaten var. " +
                        "Ekibe katılmak için şirketinizdeki yöneticiden davet isteyin.");
                }

                appUser.Email = request.Email;
                appUser.UserName = request.Email;
                appUser.FirstName =  request.FirstName;
                appUser.LastName = request.LastName;
                appUser.Provider = request.Provider;
                appUser.TimeZoneId = request.TimeZoneId;

                // Ticari ileti rızası burada, kullanıcı kutuyu işaretlediği anda kaydedilir.
                // Gönderim ise e-posta onaylandıktan sonra yapılır; rızanın o ana kadar
                // saklanması gerektiği için bu alan zorunludur.
                if (request.SubscribeNewsletter)
                {
                    appUser.NewsletterConsentAt = DateTime.UtcNow;
                    appUser.NewsletterConsentIp = context.Connection.RemoteIpAddress?.ToString();
                }

                var result = await userManager.CreateAsync(user, request.Password);
                if (!result.Succeeded)
                {
                    return CreateValidationProblem(result);
                }

                // ── Kiracıyı aç ve kaydolanı sahip yap ───────────────────────────────
                // Hesap açmak bir kiracı açmak demek. Kaydolan kişi şirketin ilk ve o an
                // tek kullanıcısı; sahip (owner) o olmazsa kimse ekip davet edemez,
                // faturalandırmaya dokunamaz ve şirket yönetilemez hâlde kalır.
                try
                {
                    var company = Company.Register(request.CompanyLegalName, taxNumber);
                    db.Companies.Add(company);
                    await db.SaveChangesAsync(default);

                    db.CompanyUsers.Add(
                        CompanyUser.Create(appUser.Id, company.Id, SystemRoles.Owner, isDefault: true));
                    await db.SaveChangesAsync(default);
                }
                catch (Exception ex)
                {
                    // Kiracı açılamadıysa kullanıcı da kalmamalı: şirketsiz bir hesap giriş
                    // yapabilir ama hiçbir veri göremez ve aynı e-postayla yeniden
                    // kaydolamaz — kullanıcı kendini kilitlenmiş bulur.
                    logger.LogError(ex, "Kiracı açılamadı, kullanıcı geri alınıyor. E-posta: {Email}", request.Email);
                    await userManager.DeleteAsync(user);

                    // Kısmi tekil indeks yarışı buraya düşer: iki kayıt aynı anda geldiyse
                    // ikincisi burada takılır ve kullanıcı aynı mesajı görür.
                    return CreateValidationProblem("DuplicateTaxNumber",
                        "Bu vergi kimlik numarasıyla kayıtlı bir şirket zaten var. " +
                        "Ekibe katılmak için şirketinizdeki yöneticiden davet isteyin.");
                }

                logger.LogInformation("User signup successful.");

                // Doğrulama e-postası gönderilemezse kayıt yine de başarılı sayılıyor.
                // Bu adım korumasızken sağlayıcı bir 403 döndüğü anda istisna dışarı
                // kaçıyor ve istemci 400 alıyordu — oysa kullanıcı, şirket ve üyelik
                // çoktan kaydedilmişti. Kullanıcı "kaydolamadım" deyip tekrar deniyor,
                // bu kez VKN dolu olduğu için reddediliyor ve var olan kendi hesabından
                // kilitleniyordu. E-posta sonradan /account/resendConfirmationEmail ile
                // istenebiliyor; hesabın kaybı ise geri alınamaz.
                try
                {
                    await SendConfirmationEmailAsync(user, userManager, context, request.Email);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Kendi kategorisiyle: bu uçtaki paylaşılan logger Serilog'un
                    // "Microsoft" filtresine giriyor ve satır günlüğe hiç düşmüyordu.
                    // Yutulan ama görünmeyen bir hata, sağlayıcının bozuk olduğunu
                    // kimsenin öğrenememesi demek — kullanıcılar doğrulama e-postası
                    // beklerken sistem sessizce sağlıklı görünürdü.
                    context.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger("Rota.Signup")
                        .LogError(ex, "Doğrulama e-postası gönderilemedi, kayıt tamamlandı. E-posta: {Email}",
                            request.Email);
                }

                return TypedResults.Created();
            })
            .AllowAnonymous()
            .WithSummary("Kullanıcı kaydı oluştur")
            .WithDescription("E-posta, şifre ve kiracıya (tenant) özel bilgiler gibi gerekli verilerle yeni bir kullanıcının kaydolmasını sağlar. Bu endpoint yeni bir kullanıcı hesabı oluşturur ve doğrulama için bir onay e-postası gönderir.");

        // ── VKN'den unvan çözümü ─────────────────────────────────────────────
        // Kayıt formundaki kolaylık: kullanıcı VKN'yi girince unvanı doldurmayı dener.
        // Anonim, çünkü kayıt olmadan önce çağrılıyor; bu yüzden hız sınırlı — aksi
        // hâlde uç, VKN taramak için bedava bir aracıya dönüşürdü.
        //
        // Yanıt her zaman 200: "çözülemedi" bir hata değil, beklenen sonuçlardan biri.
        // İstemcinin hata yolu yazmasına gerek kalmıyor, kullanıcı unvanı elle yazıyor.
        routeGroup.MapGet("/vkn-lookup", async Task<IResult>
                (string vkn, IVknLookup lookup, CancellationToken ct) =>
            {
                if (!TurkishIdentifiers.IsValidVkn(vkn?.Trim()))
                    return Results.Ok(new VknLookupResponse(false, null));

                var result = await lookup.LookupAsync(vkn!.Trim(), ct);

                // Neden çözülemediği dışarı verilmiyor: "bulunamadı" ile "servis kapalı"
                // arasındaki fark kullanıcının işine yaramıyor, ama bir tarayıcıya
                // hangi VKN'lerin kayıtlı olduğunu söylerdi.
                return Results.Ok(new VknLookupResponse(result.Resolved, result.Title));
            })
            .AllowAnonymous()
            .RequireRateLimiting("auth")
            .Produces<VknLookupResponse>()
            .WithSummary("VKN'den mükellef unvanı çöz")
            .WithDescription("Kayıt formu için kolaylık. Sağlayıcı bağlı değilse ya da çözülemezse resolved=false döner; unvan elle girilir.");

        routeGroup.MapDelete("/deleteOwnerAccount", async Task<Results<Ok, ValidationProblem, NotFound>>
            (ClaimsPrincipal claimsPrincipal, SignInManager<TUser> signInManager, HttpContext context, [FromBody] DeleteUserRequest request) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            if (await userManager.GetUserAsync(claimsPrincipal) is not { } user)
            {
                return TypedResults.NotFound();
            }
            var userName = await userManager.GetUserNameAsync(user);
            if (string.IsNullOrEmpty(request.Username) || userName != request.Username)
            {
                return CreateValidationProblem(IdentityResult.Failed(userManager.ErrorDescriber.InvalidUserName(request.Username)));
            }
            var result = await userManager.DeleteAsync(user);
            if (!result.Succeeded)
            {
                return TypedResults.NotFound();
            }
            await signInManager.SignOutAsync();
            logger.LogInformation("User account deleted successfully.");
            return TypedResults.Ok();
        })
        .RequireAuthorization()
        .Produces(StatusCodes.Status204NoContent)
        .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Kendi hesabını sil")
        .WithDescription("Giriş yapmış kullanıcının kendi hesabını kalıcı olarak silmesini sağlar.");

        routeGroup.MapGet("/confirmEmail", async Task<Results<ContentHttpResult, UnauthorizedHttpResult>>
            ([FromQuery] string userId, [FromQuery] string code, [FromQuery] string? changedEmail, HttpContext context) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            if (await userManager.FindByIdAsync(userId) is not { } user)
            {
                return TypedResults.Unauthorized();
            }
            try
            {
                code = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
            }
            catch (FormatException)
            {
                return TypedResults.Unauthorized();
            }
            IdentityResult result;
         
            
            var wasAlreadyConfirmed = await userManager.IsEmailConfirmedAsync(user);
            if (string.IsNullOrEmpty(changedEmail))
            {
                result = await userManager.ConfirmEmailAsync(user, code);
            }
            else
            {
                result = await userManager.ChangeEmailAsync(user, changedEmail, code);
                if (result.Succeeded)
                {
                    result = await userManager.SetUserNameAsync(user, changedEmail);
                }
            }
            if (!result.Succeeded)
            {
                return TypedResults.Unauthorized();
            }

            return TypedResults.Text("Thank you for confirming your email.");
        }).AllowAnonymous()
          .RequireRateLimiting("auth")
          .WithSummary("E-postayı onayla veya e-posta adresini güncelle")
          .WithDescription("Kullanıcının e-posta onayı veya e-posta değişikliği isteğini işler. Onay kodunu doğrular, kullanıcı ID'sini kontrol eder ve yeni bir e-posta belirtilmişse günceller. Başarılı onay/güncellemede bir başarı mesajı döner.")
          .Add(endpointBuilder =>
          {
              var finalPattern = ((RouteEndpointBuilder)endpointBuilder).RoutePattern.RawText;
              confirmEmailEndpointName = $"{nameof(MapIdentityApiAdditionalEndpoints)}-{finalPattern}";
              endpointBuilder.Metadata.Add(new EndpointNameMetadata(confirmEmailEndpointName));
          });



        routeGroup.MapGet("/google/loginUrl", ([FromQuery] string state, HttpContext context) =>
        {
            if (string.IsNullOrEmpty(state))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    { "state", new[] { "The state parameter is required." } }
                });
            }

            var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
            var clientId = configuration["Authentication:Google:ClientId"];
            if (string.IsNullOrEmpty(clientId))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    { "clientId", new[] { "Google Client ID is not configured." } }
                });
            }

            var baseRedirectUri = configuration["ClientBaseUrl"];
            var redirectUri = string.IsNullOrEmpty(baseRedirectUri)
                ? $"{context.Request.Scheme}://{context.Request.Host}/external-login"
                : $"{baseRedirectUri}/external-login";

            if (!redirectUri.StartsWith(state))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    { "state", new[] { "The state parameter does not match the redirect URI." } }
                });
            }

            var googleAuthUrl =
                $"https://accounts.google.com/o/oauth2/v2/auth?" +
                $"response_type=code&" +
                $"client_id={Uri.EscapeDataString(clientId)}&" +
                $"redirect_uri={Uri.EscapeDataString(redirectUri)}&" +
                $"scope=openid%20profile%20email&" +
                $"state={Uri.EscapeDataString(state)}&" +
                $"nonce={Guid.NewGuid()}";

            return Results.Ok(googleAuthUrl);
        })
        .Produces<string>(StatusCodes.Status200OK)
        .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
        .WithSummary("Google OAuth 2.0 giriş URL'si oluştur")
        .WithDescription("Harici giriş için, yönlendirme adresini dinamik olarak belirleyip verilen state parametresini içeren bir Google OAuth 2.0 yetkilendirme URL'si oluşturur.");

        routeGroup.MapPost("/google/signIn", async (HttpContext context,
                [FromServices] IHttpClientFactory httpClientFactory,
                [FromQuery] string state,
                [FromQuery] string code) =>
        {
            if (string.IsNullOrEmpty(code))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    { "state", new[] { "The state parameter is required." } }
                });
            }
            var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
            var clientId = configuration["Authentication:Google:ClientId"];
            var clientSecret = configuration["Authentication:Google:ClientSecret"];
            if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(clientSecret))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    { "clientId", new[] { "Google Client ID is not configured." } }
                });
            }
            var baseRedirectUri = configuration["ClientBaseUrl"];
            if (string.IsNullOrEmpty(baseRedirectUri))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    { "baseRedirectUri", new[] { "Client base URL is not configured." } }
                });
            }
            var redirectUri = $"{baseRedirectUri}/external-login";

            if (!redirectUri.StartsWith(state))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    { "state", new[] { "The state parameter does not match the redirect URI." } }
                });
            }

            var idTokenRequestContent = new FormUrlEncodedContent
            ([
                new KeyValuePair<string, string>("code", code),
                new KeyValuePair<string, string>("client_id", clientId),
                new KeyValuePair<string, string>("client_secret", clientSecret),
                new KeyValuePair<string, string>("redirect_uri", redirectUri),
                new KeyValuePair<string, string>("grant_type", "authorization_code")
            ]);
            // Exchange the Google authorization code for access token
            var authorizationCodeExchangeRequest = await httpClientFactory.CreateClient().PostAsync(
                "https://oauth2.googleapis.com/token", idTokenRequestContent);

            if (!authorizationCodeExchangeRequest.IsSuccessStatusCode)
            {
                var responseMessage = await authorizationCodeExchangeRequest.Content.ReadAsStringAsync();
                return Results.BadRequest($"Authorization code exchange failed. {responseMessage}");
            }

            var idTokenContent = await authorizationCodeExchangeRequest.Content.ReadFromJsonAsync<GoogleTokenResponse>();
            if (idTokenContent?.id_token is null)
            {
                return Results.BadRequest("id_token not found in the response from the identity provider");
            }
            try
            {
                var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
                var dbcontext = context.RequestServices.GetRequiredService<ApplicationDbContext>();
                var signInManager = context.RequestServices.GetRequiredService<SignInManager<TUser>>();
                var validatedUser = await GoogleJsonWebSignature.ValidateAsync
                (
                    validationSettings: new() { Audience = [clientId] },
                    jwt: idTokenContent?.id_token
                );
                var email = validatedUser.Email;
                var user = await userManager.FindByEmailAsync(email);
                if (user is null)
                {
                    user = new TUser();
                    if (!userManager.SupportsUserEmail)
                    {
                        throw new NotSupportedException($"{nameof(MapIdentityApiAdditionalEndpoints)} requires a user store with email support.");
                    }
                    if (user is not ApplicationUser appUser)
                    {
                        throw new InvalidCastException($"The provided user must be of type {nameof(ApplicationUser)}.");
                    }

                    appUser.Email = email;
                    appUser.UserName = email;
                    appUser.Provider = "Google";
                    appUser.AvatarUrl = validatedUser.Picture;
                    appUser.TimeZoneId = TimeZoneInfo.Local.Id;
                    appUser.EmailConfirmed = true;
                    appUser.RefreshToken = idTokenContent!.refresh_token;
                    appUser.RefreshTokenExpiryTime = DateTime.UtcNow.AddSeconds(idTokenContent.expires_in);

                    var createResult = await userManager.CreateAsync(user);
                    if (!createResult.Succeeded)
                    {
                        return Results.BadRequest("Failed to create a new user.");
                    }

                    // Associate external login with the new user
                    await userManager.AddLoginAsync(user, new UserLoginInfo("Google", validatedUser.Subject, "Google"));
                }

                signInManager.AuthenticationScheme = IdentityConstants.ApplicationScheme;
                var loginResult = await signInManager.ExternalLoginSignInAsync("Google", validatedUser.Subject, isPersistent: false);
                if (!loginResult.Succeeded)
                {
                    return Results.BadRequest("External login failed.");
                }

                return TypedResults.Ok();
            }
            catch (InvalidJwtException e)
            {
                return Results.BadRequest($"The id_token did not pass validation. {e.Message}");
            }
            catch (Exception e)
            {
                return Results.BadRequest($"The id_token did not pass validation. {e.Message}");
            }

        }).Produces(StatusCodes.Status200OK)
            .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status400BadRequest)
           .WithSummary("Google OAuth ile harici giriş yap")
            .WithDescription("Google OAuth 2.0 ile harici girişi işler. Yetkilendirme kodunu token'larla değiştirir, kullanıcının kimliğini doğrular ve kullanıcı girişini gerçekleştirir.");

        routeGroup.MapGet("/microsoft/loginUrl", ([FromQuery] string state, HttpContext context) =>
        {
            if (string.IsNullOrEmpty(state))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            { "state", new[] { "The state parameter is required." } }
        });
            }
            var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
            var clientId = configuration["Authentication:Microsoft:ClientId"];
            if (string.IsNullOrEmpty(clientId))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            { "clientId", new[] { "Microsoft Client ID is not configured." } }
        });
            }
            var tenantId = configuration["Authentication:Microsoft:TenantId"] ?? "common";
            var baseRedirectUri = configuration["ClientBaseUrl"];
            var redirectUri = string.IsNullOrEmpty(baseRedirectUri)
                ? $"{context.Request.Scheme}://{context.Request.Host}/authentication-callback"
                : $"{baseRedirectUri}/authentication-callback";

            //    if (!redirectUri.StartsWith(state))
            //    {
            //        return Results.ValidationProblem(new Dictionary<string, string[]>
            //{
            //    { "state", new[] { "The state parameter does not match the redirect URI." } }
            //});
            //    }
            var scopes = "openid profile email User.Read offline_access";
            var microsoftAuthUrl =
                $"https://login.microsoftonline.com/{tenantId}/oauth2/v2.0/authorize?" +
                $"response_type=code&" +
                $"client_id={Uri.EscapeDataString(clientId)}&" +
                $"redirect_uri={Uri.EscapeDataString(redirectUri)}&" +
                $"scope={Uri.EscapeDataString(scopes)}&" +
                $"state={Uri.EscapeDataString(state)}&" +
                $"response_mode=query";
            return Results.Ok(microsoftAuthUrl);
        })
      .Produces<string>(StatusCodes.Status200OK)
      .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
      .WithSummary("Microsoft Azure OAuth 2.0 giriş URL'si oluştur")
      .WithDescription("Harici giriş için, yönlendirme adresini dinamik olarak belirleyip verilen state parametresini içeren bir Microsoft Azure OAuth 2.0 yetkilendirme URL'si oluşturur.");


        routeGroup.MapPost("/microsoft/signIn", async (HttpContext context,
        [FromServices] IHttpClientFactory httpClientFactory,
        [FromQuery] string state,
        [FromQuery] string code) =>
        {
            if (string.IsNullOrEmpty(code))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    { "code", new[] { "The authorization code parameter is required." } }
                });
            }
            var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
            var clientId = configuration["Authentication:Microsoft:ClientId"];
            var clientSecret = configuration["Authentication:Microsoft:ClientSecret"];
            var tenantId = configuration["Authentication:Microsoft:TenantId"] ?? "common";

            if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(clientSecret))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    { "clientId", new[] { "Microsoft Client ID or Client Secret is not configured." } }
                });
            }
            var baseRedirectUri = configuration["ClientBaseUrl"];
            if (string.IsNullOrEmpty(baseRedirectUri))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                { "baseRedirectUri", new[] { "Client base URL is not configured." } }
            });
            }
            var redirectUri = $"{baseRedirectUri}/authentication-callback";

            if (!redirectUri.StartsWith(state))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                { "state", new[] { "The state parameter does not match the redirect URI." } }
            });
            }

            // Exchange the authorization code for tokens
            var tokenRequestContent = new FormUrlEncodedContent
            ([
                new KeyValuePair<string, string>("code", code),
                new KeyValuePair<string, string>("client_id", clientId),
                new KeyValuePair<string, string>("client_secret", clientSecret),
                new KeyValuePair<string, string>("redirect_uri", redirectUri),
                new KeyValuePair<string, string>("grant_type", "authorization_code")
            ]);

            var tokenResponse = await httpClientFactory.CreateClient().PostAsync(
                $"https://login.microsoftonline.com/{tenantId}/oauth2/v2.0/token", tokenRequestContent);

            if (!tokenResponse.IsSuccessStatusCode)
            {
                var responseMessage = await tokenResponse.Content.ReadAsStringAsync();
                return Results.BadRequest($"Authorization code exchange failed. {responseMessage}");
            }

            var tokenContent = await tokenResponse.Content.ReadFromJsonAsync<MicrosoftTokenResponse>();
            if (tokenContent?.access_token is null)
            {
                return Results.BadRequest("access_token not found in the response from the identity provider");
            }

            try
            {
                var handler = new JwtSecurityTokenHandler();
                var principal = handler.ReadJwtToken(tokenContent.access_token);
                var email = principal.Claims.FirstOrDefault(c => c.Type == "email")?.Value;
                if (string.IsNullOrEmpty(email))
                {
                    return Results.BadRequest("Email not found in the token claims.");
                }
                var oid = principal.Claims.FirstOrDefault(c => c.Type == "oid")?.Value ?? tokenContent.id_token;
                var given_name = principal.Claims.FirstOrDefault(c => c.Type == "given_name")?.Value;
                var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
                var dbcontext = context.RequestServices.GetRequiredService<ApplicationDbContext>();
                var signInManager = context.RequestServices.GetRequiredService<SignInManager<TUser>>();

                var user = await userManager.FindByEmailAsync(email);
                
                // If user is still null, create using UserManager
                if (user == null)
                {
                    user = new TUser();
                    if (!userManager.SupportsUserEmail)
                    {
                        throw new NotSupportedException("Email support required.");
                    }

                    if (user is not ApplicationUser appUser)
                    {
                        throw new InvalidCastException("Expected user to be ApplicationUser.");
                    }
                    
                    appUser.Email = email;
                    appUser.UserName = email;
                    appUser.Provider = "Microsoft";
                    appUser.AvatarUrl = "";
                    appUser.TimeZoneId = TimeZoneInfo.Local.Id;
                    appUser.EmailConfirmed = true;
                    appUser.RefreshToken = tokenContent.refresh_token;
                    appUser.RefreshTokenExpiryTime = DateTime.UtcNow.AddSeconds(tokenContent.expires_in);

                    var createResult = await userManager.CreateAsync(user);
                    if (!createResult.Succeeded)
                    {
                        return Results.BadRequest("Failed to create a new user.");
                    }
                    await userManager.AddLoginAsync(user, new UserLoginInfo("Microsoft", oid, "Microsoft"));
                }
                else
                {
                    var userId= await userManager.GetUserIdAsync(user);
                    await userManager.AddLoginAsync(user, new UserLoginInfo("Microsoft", oid, "Microsoft"));
                }

                signInManager.AuthenticationScheme = IdentityConstants.ApplicationScheme;
                var loginResult = await signInManager.ExternalLoginSignInAsync("Microsoft", oid, isPersistent: true);
                if (!loginResult.Succeeded)
                {
                    return Results.BadRequest("External login failed.");
                }

                return TypedResults.Ok();
            }
            catch (Exception e)
            {
                return Results.BadRequest($"Authentication failed. {e.Message}");
            }

        }).Produces(StatusCodes.Status200OK)
    .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
    .ProducesProblem(StatusCodes.Status400BadRequest)
    .WithSummary("Microsoft Azure OAuth ile harici giriş yap")
    .WithDescription("Microsoft Azure OAuth 2.0 ile harici girişi işler. Yetkilendirme kodunu token'larla değiştirir, kullanıcının kimliğini doğrular ve kullanıcı girişini gerçekleştirir.");

        routeGroup.MapGet("/generateAuthenticator", async Task<Results<Ok<AuthenticatorResponse>, ValidationProblem, NotFound>>
            (ClaimsPrincipal claimsPrincipal, HttpContext context, [FromQuery] string appName) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            var urlEncoder = context.RequestServices.GetRequiredService<UrlEncoder>();
            if (await userManager.GetUserAsync(claimsPrincipal) is not { } user)
            {
                return TypedResults.NotFound();
            }
            if (string.IsNullOrEmpty(appName)) appName = "Blazor Aspire";
            var unformattedKey = await userManager.GetAuthenticatorKeyAsync(user);
            if (string.IsNullOrEmpty(unformattedKey))
            {
                await userManager.ResetAuthenticatorKeyAsync(user);
                unformattedKey = await userManager.GetAuthenticatorKeyAsync(user);
            }
            var sharedKey = FormatKey(unformattedKey!);

            var email = await userManager.GetEmailAsync(user);
            var authenticatorUri = string.Format(
                    CultureInfo.InvariantCulture,
                    AuthenticatorUriFormat,
                    urlEncoder.Encode(appName),
                    urlEncoder.Encode(email!),
                    unformattedKey);
            return TypedResults.Ok(new AuthenticatorResponse(sharedKey, authenticatorUri));
        }).RequireAuthorization()
        .Produces<AuthenticatorResponse>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status500InternalServerError)
        .WithSummary("Authenticator URI ve paylaşılan anahtar oluştur")
        .WithDescription("Giriş yapmış kullanıcı için bir paylaşılan anahtar ve Authenticator URI'si üretir. Genellikle Microsoft Authenticator veya Google Authenticator gibi bir TOTP uygulamasını yapılandırmak için kullanılır.");


        routeGroup.MapPost("/enable2fa", async Task<Results<Ok, ValidationProblem, NotFound, BadRequest>>
         (ClaimsPrincipal claimsPrincipal, HttpContext context, [FromBody] Enable2faRequest request) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            var urlEncoder = context.RequestServices.GetRequiredService<UrlEncoder>();
            var user = await userManager.GetUserAsync(claimsPrincipal);
            if (user is null)
            {
                return TypedResults.NotFound();
            }
            var unformattedKey = await userManager.GetAuthenticatorKeyAsync(user);
            if (string.IsNullOrEmpty(unformattedKey))
            {
                await userManager.ResetAuthenticatorKeyAsync(user);
                unformattedKey = await userManager.GetAuthenticatorKeyAsync(user);
            }
            var sharedKey = FormatKey(unformattedKey!);
            var email = await userManager.GetEmailAsync(user);
            var authenticatorUri = string.Format(
                CultureInfo.InvariantCulture,
                AuthenticatorUriFormat,
                urlEncoder.Encode(request.AppName ?? "Blazor Aspire"),  // 使用用户提供的 appName 或默认值
                urlEncoder.Encode(email!),
                unformattedKey);

            var isValid = await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, request.VerificationCode);
            if (isValid)
            {
                await userManager.SetTwoFactorEnabledAsync(user, true);
                logger.LogInformation("User has enabled 2fa.");
                return TypedResults.Ok();
            }
            else
            {
                return TypedResults.BadRequest();
            }
        }).RequireAuthorization()
          .Produces(StatusCodes.Status200OK)
          .ProducesProblem(StatusCodes.Status404NotFound)
          .ProducesProblem(StatusCodes.Status400BadRequest)
          .WithSummary("Kullanıcı için iki adımlı doğrulamayı etkinleştir")
          .WithDescription("Giriş yapmış kullanıcı için iki adımlı doğrulamayı (TOTP) etkinleştirir. Kullanıcının önce bir authenticator uygulamasıyla verilen QR kodu okutması, ardından üretilen kodu doğrulayarak işlemi tamamlaması gerekir.");

        routeGroup.MapGet("/disable2fa", async Task<Results<Ok, NotFound, BadRequest>>
        (ClaimsPrincipal claimsPrincipal, HttpContext context) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Disable2FA");
            var user = await userManager.GetUserAsync(claimsPrincipal);
            if (user is null)
            {
                return TypedResults.NotFound();
            }
            var isTwoFactorEnabled = await userManager.GetTwoFactorEnabledAsync(user);
            if (!isTwoFactorEnabled)
            {
                return TypedResults.BadRequest();
            }
            var result = await userManager.SetTwoFactorEnabledAsync(user, false);
            if (!result.Succeeded)
            {
                logger.LogError("Failed to disable 2FA");
                return TypedResults.BadRequest();
            }

            logger.LogInformation("User has disabled 2FA.");
            return TypedResults.Ok();
        })
        .RequireAuthorization()
        .Produces(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("Kullanıcı için iki adımlı doğrulamayı devre dışı bırak")
        .WithDescription("Giriş yapmış kullanıcı için iki adımlı doğrulamayı (TOTP) devre dışı bırakır. Bu işlemin geçerli olması için kullanıcının 2FA'sının önceden etkin olması gerekir.");

        routeGroup.MapPost("/login2fa", async Task<Results<Ok, ProblemHttpResult, NotFound>>
            ([FromBody] LoginRequest login, [FromQuery] bool? useCookies, [FromQuery] bool? useSessionCookies, HttpContext context) =>
        {
            var signInManager = context.RequestServices.GetRequiredService<SignInManager<TUser>>();
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            var useCookieScheme = (useCookies == true) || (useSessionCookies == true);
            var isPersistent = (useCookies == true) && (useSessionCookies != true);
            signInManager.AuthenticationScheme = useCookieScheme ? IdentityConstants.ApplicationScheme : IdentityConstants.BearerScheme;

           
            var user = await userManager.FindByEmailAsync(login.Email)
                       ?? await userManager.FindByNameAsync(login.Email);
            if (user == null)
            {
                return TypedResults.NotFound();
            }

           
            var result = await signInManager.PasswordSignInAsync(user, login.Password, isPersistent, lockoutOnFailure: true);

            if (result.RequiresTwoFactor)
            {
                if (!string.IsNullOrEmpty(login.TwoFactorCode))
                {
                    result = await signInManager.TwoFactorAuthenticatorSignInAsync(login.TwoFactorCode, isPersistent, rememberClient: isPersistent);
                }
                else if (!string.IsNullOrEmpty(login.TwoFactorRecoveryCode))
                {
                    result = await signInManager.TwoFactorRecoveryCodeSignInAsync(login.TwoFactorRecoveryCode);
                }
            }

            if (!result.Succeeded)
            {
                return TypedResults.Problem(result.ToString(), statusCode: StatusCodes.Status401Unauthorized);
            }

            // The signInManager already produced the needed response in the form of a cookie or bearer token.
            return TypedResults.Ok();
        }).AllowAnonymous()
        .Produces(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status401Unauthorized)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("İki adımlı doğrulama ile giriş yap")
        .WithDescription("Kullanıcının e-posta ve şifresiyle giriş yapmasını sağlar. İki adımlı doğrulama etkinse kullanıcının geçerli bir 2FA kodu veya kurtarma kodu sağlaması gerekir. Kalıcı çerez veya bearer token ile giriş desteklenir.");


        routeGroup.MapGet("generateRecoveryCodes", async Task<Results<Ok<RecoveryCodesResponse>, NotFound, BadRequest>>
        (ClaimsPrincipal claimsPrincipal, HttpContext context) =>
        {
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Disable2FA");
            var user = await userManager.GetUserAsync(claimsPrincipal);
            if (user is null)
            {
                return TypedResults.NotFound();
            }
            var isTwoFactorEnabled = await userManager.GetTwoFactorEnabledAsync(user);
            if (!isTwoFactorEnabled)
            {
                return TypedResults.BadRequest();
            }
            int codeCount = 8;
            var recoveryCodes = await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, codeCount);
            return TypedResults.Ok(new RecoveryCodesResponse(recoveryCodes));
        }).RequireAuthorization()
          .Produces<RecoveryCodesResponse>(StatusCodes.Status201Created)
        .ProducesProblem(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithSummary("İki adımlı doğrulama için kurtarma kodları oluştur")
        .WithDescription("İki adımlı doğrulama etkinse yeni kurtarma kodları üretir. "
                + "Kullanıcı bulunamazsa 404, 2FA etkin değilse 400 döner.");

        async Task SendConfirmationEmailAsync(TUser user, UserManager<TUser> userManager, HttpContext context, string email, bool isChange = false)
        {
            var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
            var clientBaseUrl = configuration["ClientBaseUrl"];
            if (string.IsNullOrEmpty(clientBaseUrl))
            {
                throw new InvalidOperationException("Client base URL is not configured.");
            }
            var code = isChange
                ? await userManager.GenerateChangeEmailTokenAsync(user, email)
                : await userManager.GenerateEmailConfirmationTokenAsync(user);
            code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));

            var userId = await userManager.GetUserIdAsync(user);

            // Construct the client-side URL
            var confirmEmailUrl = isChange
                ? $"{clientBaseUrl}/account/profile?userId={userId}&code={code}&changedEmail={email}"
                : $"{clientBaseUrl}/account/confirm-email?userId={userId}&code={code}";
            //var emailContent = isChange ? GenerateChangeEmailContent(confirmEmailUrl)
            //                            : GenerateSignupEmailContent(confirmEmailUrl);
            await emailSender.SendConfirmationLinkAsync(user, email, HtmlEncoder.Default.Encode(confirmEmailUrl));
        }
        routeGroup.MapPost("/forgotPassword", async Task<Results<Ok, ValidationProblem>>
            (HttpContext context, [FromBody] ForgotPasswordRequest resetRequest) =>
        {
            var configuration = context.RequestServices.GetRequiredService<IConfiguration>();
            var clientBaseUrl = configuration["ClientBaseUrl"];
            if (string.IsNullOrEmpty(clientBaseUrl))
            {
                throw new InvalidOperationException("Client base URL is not configured.");
            }
            var userManager = context.RequestServices.GetRequiredService<UserManager<TUser>>();
            var user = await userManager.FindByEmailAsync(resetRequest.Email);

            if (user is not null && await userManager.IsEmailConfirmedAsync(user))
            {
                var email = await userManager.GetEmailAsync(user);
                var code = await userManager.GeneratePasswordResetTokenAsync(user);
                code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(code));
                var resetLink = $"{clientBaseUrl}/account/confirm-password-reset?email={email}&code={code}";
                await emailSender.SendPasswordResetLinkAsync(user, resetRequest.Email, HtmlEncoder.Default.Encode(resetLink));
            }

            // Don't reveal that the user does not exist or is not confirmed, so don't return a 200 if we would have
            // returned a 400 for an invalid code given a valid user email.
            return TypedResults.Ok();
        }).AllowAnonymous()
          .WithSummary("Şifre sıfırlama bağlantısı iste")
          .WithDescription("E-posta adresi kayıtlı ve onaylanmışsa, kullanıcının e-postasına bir şifre sıfırlama bağlantısı üretip gönderir.");
        return endpoints;

       

    }
    private static async Task<ProfileResponse> CreateInfoResponseAsync<TUser>(TUser user, UserManager<TUser> userManager)
        where TUser : class
    {
        if (user is not ApplicationUser appUser)
            throw new InvalidCastException($"The provided user must be of type {nameof(ApplicationUser)}.");
        var isTwoFactorEnabled = await userManager.GetTwoFactorEnabledAsync(user);
        return new()
        {
            UserId = await userManager.GetUserIdAsync(user) ?? throw new NotSupportedException("Users must have an ID."),
            Username = await userManager.GetUserNameAsync(user) ?? throw new NotSupportedException("Users must have a username."),
            Email = await userManager.GetEmailAsync(user) ?? throw new NotSupportedException("Users must have an email."),
            IsEmailConfirmed = await userManager.IsEmailConfirmedAsync(user),
            Provider = appUser.Provider,
            FirstName = appUser.FirstName,
            LastName = appUser.LastName,
            TimeZoneId = appUser.TimeZoneId,
            AvatarUrl = appUser.AvatarUrl,
            IsTwoFactorEnabled = isTwoFactorEnabled
        };
    }


    /// <summary>
    /// Tek hatalı bir doğrulama yanıtı. Identity dışı kurallar (VKN geçerliliği, kiracı
    /// tekilliği) için: istemci hata kodunu okuyup alanı işaretleyebilsin diye kod ve
    /// mesaj ayrı taşınıyor.
    /// </summary>
    private static ValidationProblem CreateValidationProblem(string errorCode, string errorDescription) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]>
        {
            [errorCode] = [errorDescription],
        });

    private static ValidationProblem CreateValidationProblem(IdentityResult result)
    {
        // We expect a single error code and description in the normal case.
        // This could be golfed with GroupBy and ToDictionary, but perf! :P
        Debug.Assert(!result.Succeeded);
        var errorDictionary = new Dictionary<string, string[]>(1);

        foreach (var error in result.Errors)
        {
            string[] newDescriptions;

            if (errorDictionary.TryGetValue(error.Code, out var descriptions))
            {
                newDescriptions = new string[descriptions.Length + 1];
                Array.Copy(descriptions, newDescriptions, descriptions.Length);
                newDescriptions[descriptions.Length] = error.Description;
            }
            else
            {
                newDescriptions = [error.Description];
            }

            errorDictionary[error.Code] = newDescriptions;
        }

        return TypedResults.ValidationProblem(errorDictionary);
    }

   
    private static string FormatKey(string unformattedKey)
    {
        var result = new StringBuilder();
        int currentPosition = 0;
        while (currentPosition + 4 < unformattedKey.Length)
        {
            result.Append(unformattedKey.AsSpan(currentPosition, 4)).Append(' ');
            currentPosition += 4;
        }
        if (currentPosition < unformattedKey.Length)
        {
            result.Append(unformattedKey.AsSpan(currentPosition));
        }

        return result.ToString().ToLowerInvariant();
    }
    private const string AuthenticatorUriFormat = "otpauth://totp/{0}:{1}?secret={2}&issuer={0}&digits=6";

}

public class UpdateEmailRequest
{
    [Required]
    [Description("The new email address. Must be in a valid email format.")]
    [MaxLength(80, ErrorMessage = "Email cannot exceed 80 characters.")]
    [RegularExpression("^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\\.[a-zA-Z]{2,}$", ErrorMessage = "Invalid email format.")]
    public string NewEmail { get; set; } = string.Empty;
}

public class DeleteUserRequest
{
    [Description("Unique username for the user.")]
    [MaxLength(50, ErrorMessage = "Username cannot exceed 50 characters.")]
    [RegularExpression("^[a-zA-Z0-9_]*$", ErrorMessage = "Username can only contain letters, numbers, and underscores.")]
    public required string Username { get; init; }
}

public sealed class ProfileRequest
{

    [Description("Unique username for the user.")]
    [MaxLength(50, ErrorMessage = "Username cannot exceed 50 characters.")]
    [RegularExpression("^[a-zA-Z0-9_]*$", ErrorMessage = "Username can only contain letters, numbers, and underscores.")]
    public required string Username { get; init; }
    
    [Required]
    [Description("User's first name")]
    [MaxLength(255, ErrorMessage = "FirstName cannot exceed 255 characters.")]
    public required string FirstName { get; init; }
    
    [Required]
    [Description("User's last last name")]
    [MaxLength(255, ErrorMessage = "LastName cannot exceed 255 characters.")]
    public required string LastName { get; init; }
    
    [Required]
    [Description("User's email address. Must be in a valid email format.")]
    [MaxLength(80, ErrorMessage = "Email cannot exceed 80 characters.")]
    [RegularExpression("^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\\.[a-zA-Z]{2,}$", ErrorMessage = "Invalid email format.")]
    public required string Email { get; init; }
    [Description("User uploads an avatar image.")]
    public string? AvatarUrl { get; init; }
    [Description("User's time zone identifier, e.g., 'UTC', 'America/New_York'.")]
    [MaxLength(50, ErrorMessage = "TimeZoneId cannot exceed 50 characters.")]
    public string? TimeZoneId { get; set; }

 
  
}
public sealed class ProfileResponse
{
    public string? Provider { get; init; }
    public string? AvatarUrl { get; set; }
    public required string UserId { get; init; }
    public required string Username { get; init; }
    
    public required string FirstName { get; init; }
    
    public required string LastName { get; init; }
    public required string Email { get; init; }
    public required bool IsEmailConfirmed { get; init; }
    public string? TimeZoneId { get; init; }
    public bool IsTwoFactorEnabled { get; init; }
}
/// <summary>VKN sorgusu yanıtı. Çözülemediğinde <c>Resolved=false</c>, unvan null.</summary>
public sealed record VknLookupResponse(bool Resolved, string? Title);

public sealed class SignupRequest
{
    [Required]
    [Description("User's email address. Must be in a valid email format.")]
    [MaxLength(80, ErrorMessage = "Email cannot exceed 80 characters.")]
    [RegularExpression("^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\\.[a-zA-Z]{2,}$", ErrorMessage = "Invalid email format.")]
    public required string Email { get; init; }
    
    [Required]
    [Description("User's first name")]
    [MaxLength(255, ErrorMessage = "FirstName cannot exceed 255 characters.")]
    public required string FirstName { get; init; }
    
    [Required]
    [Description("User's last last name")]
    [MaxLength(255, ErrorMessage = "LastName cannot exceed 255 characters.")]
    public required string LastName { get; init; }

    [Required]
    [Description("User's password. Must meet the security criteria.")]
    [MinLength(8, ErrorMessage = "Password must be at least 8 characters long.")]
    [MaxLength(20, ErrorMessage = "Password cannot exceed 20 characters.")]
    [RegularExpression("^(?=.*[a-z])(?=.*[A-Z])(?=.*\\d)(?=.*[@$!%*?&])[A-Za-z\\d@$!%*?&]{8,50}$", ErrorMessage = "Password must be at least 8 characters long and include at least one uppercase letter, one lowercase letter, one number, and one special character.")]
    public required string Password { get; init; }

    /// <summary>
    /// Şirketin yasal unvanı. Her kayıt aynı zamanda yeni bir kiracı açtığı için zorunlu;
    /// fatura, e-İrsaliye ve U-ETDS bildirimlerinde geçen ad budur.
    /// </summary>
    [Required(ErrorMessage = "Şirketinizin yasal unvanını girin.")]
    [Description("Legal (registered) name of the company. Every signup creates a new tenant.")]
    [MaxLength(256, ErrorMessage = "Yasal unvan 256 karakterden uzun olamaz.")]
    public required string CompanyLegalName { get; init; }

    /// <summary>
    /// Vergi Kimlik Numarası (10 hane). Kiracıyı tanımlayan asıl anahtar: aynı VKN ile
    /// ikinci bir hesap açılamaz.
    /// </summary>
    [Required(ErrorMessage = "Vergi kimlik numaranızı girin.")]
    [Description("Turkish tax number (VKN, 10 digits). Unique per tenant.")]
    [RegularExpression(@"^\d{10}$", ErrorMessage = "Vergi kimlik numarası 10 haneli olmalı.")]
    public required string TaxNumber { get; init; }

    [Description("Authentication provider, e.g., Local or Google.")]
    [MaxLength(20, ErrorMessage = "Provider cannot exceed 20 characters.")]
    public string? Provider { get; set; } = "Local";

    [Description("User's time zone identifier, e.g., 'UTC', 'America/New_York'.")]
    [MaxLength(50, ErrorMessage = "TimeZoneId cannot exceed 50 characters.")]
    public string? TimeZoneId { get; set; }

    [Description("Whether the user explicitly opted in to the marketing newsletter on the signup form.")]
    public bool SubscribeNewsletter { get; set; }
}


internal sealed record GoogleTokenResponse
{
    public string? access_token { get; set; }
    public int expires_in { get; set; }
    public string? id_token { get; set; }
    public string? scope { get; set; }
    public string? token_type { get; set; }
    public string? refresh_token { get; set; }
}
internal sealed record GoogleAuthResponse(
    string ExternalId,
    string Username,
    string Email,
    string? ProfilePicture
);



internal sealed record MicrosoftTokenResponse
{
    public string? access_token { get; set; }
    public string? token_type { get; set; }
    public string? refresh_token { get; set; }
    public int expires_in { get; set; }
    public string? id_token { get; set; }
    public string? scope { get; set; }
}


internal sealed record MicrosoftUserInfo
{
    public string? id { get; set; }
    public string? displayName { get; set; }
    public string? givenName { get; set; }
    public string? surname { get; set; }
    public string? mail { get; set; }
    public string? userPrincipalName { get; set; }
    public string? jobTitle { get; set; }
    public string? officeLocation { get; set; }
}

internal sealed record AuthenticatorResponse(
    string SharedKey,
    string AuthenticatorUri
);
internal sealed record Enable2faRequest(
    string? AppName,
    string VerificationCode
    );
internal sealed record RecoveryCodesResponse(
    IEnumerable<string> Codes
    );
