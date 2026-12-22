using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Rota.Api;
using Rota.Api.Authentication;
using Rota.Api.Authorization;
using Rota.Api.Cors;
using Rota.Application.Common.Interfaces;
using Rota.Api.Endpoints;
using Rota.Api.Hubs;
using Rota.Api.ExceptionHandlers;
using Rota.Api.Identity;
using Rota.Api.Identity.ExternalLogin;
using Rota.Application.Common.Options;
using Rota.Application;
using Rota.Application.Common.Services;
using Rota.Domain.Identities;
using Rota.Infrastructure;
using Rota.Infrastructure.Configurations;
using Rota.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);


builder.RegisterSerilog();

builder.Services.Configure<AdminOptions>(builder.Configuration.GetSection(AdminOptions.Key));


builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddSignalR();

// Gerçek-zamanlı bildirim (SignalR) — handler'lar IRealtimeNotifier üzerinden yayınlar.
builder.Services.AddScoped<Rota.Application.Common.Interfaces.IRealtimeNotifier, Rota.Api.Realtime.SignalRRealtimeNotifier>();

var authentication = builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    });

// Google şeması boş anahtarla kaydedilirse seçenek doğrulaması her istekte patlar;
// bu yüzden yalnızca yapılandırıldığında eklenir.
var googleClientId = builder.Configuration["Authentication:Google:ClientId"];
var googleClientSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrWhiteSpace(googleClientId) && !string.IsNullOrWhiteSpace(googleClientSecret))
{
    authentication.AddGoogle(googleOptions =>
    {
        googleOptions.ClientId = googleClientId;
        googleOptions.ClientSecret = googleClientSecret;
    });
}

authentication
    // Public /v1 uçları için makine-istemci şeması (rota_live_/rota_test_ anahtarları).
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyDefaults.Scheme, null)
    // Müşteriye dönük /storefront/v1 uçları için mağaza anahtarı şeması (store_ anahtarları).
    .AddScheme<AuthenticationSchemeOptions, StorefrontKeyAuthenticationHandler>(StorefrontAuthDefaults.Scheme, null)
    // Kurumsal müşteri portalı: anahtar kiracıyı seçer, Customer-Token müşteriyi tanır.
    .AddScheme<AuthenticationSchemeOptions, PortalKeyAuthenticationHandler>(PortalAuthDefaults.Scheme, null)
    // Mobil sürücü uygulaması için taşıyıcı jeton. Yerel uygulama çerez taşıyamıyor;
    // konsol ise çerezle devam ediyor (istemci useCookies/useSessionCookies'ten birini
    // her zaman true gönderiyor), yani bu ekleme konsolun davranışını değiştirmiyor.
    .AddBearerToken(IdentityConstants.BearerScheme)
    .AddIdentityCookies();


builder.Services.AddAuthorizationBuilder();

// IAM (RBAC): izin adı taşıyan policy'leri dinamik çöz + principal'daki Permission claim'lerini sına.
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddHttpClient<EmailSender>();
builder.Services.AddTransient<Microsoft.AspNetCore.Identity.UI.Services.IEmailSender>(sp => sp.GetRequiredService<EmailSender>());
builder.Services.AddTransient<IEmailSender<ApplicationUser>, IdentityEmailSender>();

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        context.ProblemDetails.Instance = $"{context.HttpContext.Request.Method} {context.HttpContext.Request.Path}";
        context.ProblemDetails.Extensions.TryAdd("requestId", context.HttpContext.TraceIdentifier);
        var activity = context.HttpContext.Features.Get<IHttpActivityFeature>()?.Activity;
        if (activity != null)
        {
            context.ProblemDetails.Extensions.TryAdd("traceId", activity.Id);
        }
    };
});
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedEmail = true;
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequiredLength = 8;

        // Brute-force koruması: varsayılanlara güvenmek yerine açıkça yapılandırılır.
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        // options.Passkeys.Enabled = true;
    })
    .AddRoles<ApplicationRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddClaimsPrincipalFactory<ApplicationUserClaimsPrincipalFactory>()
    .AddApiEndpoints()
    // AddApiEndpoints kendi SignInManager'ını kaydediyor; bu satır ondan sonra gelmeli,
    // yoksa askıya alınmış hesap kontrolü kayıtta ezilir.
    .AddSignInManager<ApplicationSignInManager>();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.ExpireTimeSpan = TimeSpan.FromDays(3);
    o.SlidingExpiration = true;

    // SameSite=Lax yeterlidir: ClientApp ve API aynı kayıtlı alan
    // adının (rota.solutions) alt alan adları olduğu için istekler "same-site" sayılır.
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    // Yerel geliştirmede http://localhost ile çalışılabildiği için Always yalnızca prod'da zorunlu.
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

builder.Services.AddExternalLogin();

builder.Services.AddAntiforgery();

// ── Rate limiting ───────────────────────────────────────────────────────────
// İki ayrı risk: (1) kimlik doğrulama uçlarına brute-force, (2) LLM çağıran uçların
// maliyet suistimali. Kimlik ölçümü IP bazlı (henüz oturum yok), AI ölçümü kullanıcı bazlı.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1)
        }));

    options.AddPolicy("ai", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(5)
        }));

    // Genel koruma: tek bir istemcinin API'yi doldurmasını engeller.
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 300,
                Window = TimeSpan.FromMinutes(1)
            }));
});

// add a CORS policy for the client
var allowedCorsOrigins = builder.Configuration.GetValue<string>("AllowedCorsOrigins")?
                             .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                         ??
                         [
                             "https://localhost:7341", "https://localhost:7123", "https://app.rota.solutions"
                         ];
// İzin verilen kaynaklar iki yerden geliyor: yapılandırmadaki sabit liste (bizim
// uygulamalarımız) ve veritabanındaki müşteri alan adları (Store.Host, Company.PortalHost).
// Yalnızca yapılandırmadan gelseydi, kendi alan adıyla gelen her yeni müşteri için API'yi
// yeniden dağıtmak gerekirdi.
var originProvider = new TenantOriginProvider(allowedCorsOrigins);
builder.Services.AddSingleton(originProvider);
builder.Services.AddSingleton<IPlatformHosts>(new PlatformHosts(allowedCorsOrigins));
builder.Services.AddHostedService<TenantOriginRefresher>();

builder.Services.AddCors(options => options.AddPolicy(
    "wasm",
    // SetIsOriginAllowed her istekte senkron çalışıyor; provider yalnızca bellekteki
    // kümeye bakıyor, veritabanına gitmiyor.
    policy => policy.SetIsOriginAllowed(originProvider.IsAllowed)
        .AllowAnyMethod()
        .AllowAnyHeader()
        .AllowCredentials()));


builder.Services.Scan(scan => scan
    .FromAssemblyOf<Program>()
    .AddClasses(classes => classes.AssignableTo<IEndpointRegistrar>())
    .As<IEndpointRegistrar>()
    .WithScopedLifetime());


builder.Services.AddOpenApi(options =>
{
    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
    options.UseCookieAuthentication();

    // Add dedicated schema transformers
    options.AddSchemaTransformer<NumberSchemaTransformer>();

    // Add document transformer for enum deduplication
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
    // Don't serialize null values
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    // Pretty print JSON
    options.SerializerOptions.WriteIndented = true;
});


builder.Services.AddServiceDiscovery();

// Add service defaults & Aspire client integrations.
builder.AddServiceDefaults();
// Add services to the container.
builder.Services.AddProblemDetails();

var app = builder.Build();
await app.InitializeDatabaseAsync();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    // Tarayıcıya bu alan adına yalnızca HTTPS ile bağlanmasını söyler.
    app.UseHsts();
}

app.UseExceptionHandler();

// Güvenlik başlıkları. Bu servis bir API'dir (ve /files altında kullanıcı görselleri sunar):
// içerik türü tahminini kapatmak ve çerçevelenmeyi engellemek, saklanmış XSS denemelerinin
// tarayıcıda çalıştırılmasını zorlaştırır.
var isDevelopment = app.Environment.IsDevelopment();
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";

    // Katı CSP yalnızca prod'da: geliştirmedeki Scalar arayüzü script/stil yüklemek zorunda.
    if (!isDevelopment)
        headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";

    await next();
});
app.MapEndpointDefinitions();
app.MapHub<OperationsHub>("/hubs/operations");
app.UseCors("wasm");
app.UseAuthentication();
app.UseAuthorization();
// Şirketi belirsiz bir oturum konsol API'sine hiç girmemeli: kiracı süzgeci o durumda
// kapanıyor ve izin istemeyen uçlar tüm kiracıların verisine açılıyor.
app.UseConsoleTenantGuard();
// Kullanıcı kimliği çözüldükten sonra devreye girer (AI politikası kullanıcı bazlı bölümler).
app.UseRateLimiter();
app.UseAntiforgery();
app.Use(async (context, next) =>
{
    var currentUserContextSetter = context.RequestServices.GetRequiredService<ICurrentUserContextSetter>();
    try
    {
        currentUserContextSetter.SetCurrentUser(context.User);
        await next.Invoke();
    }
    finally
    {
        currentUserContextSetter.Clear();
    }
});

app.MapDefaultEndpoints();
// Kimlik uçları (login, şifre sıfırlama, 2FA) brute-force hedefidir → IP bazlı limit.
app.MapIdentityApi<ApplicationUser>()
    .RequireRateLimiting("auth")
    // MapIdentityApi'nin hazır /register ucu kapatılıyor. Yalnızca e-posta ve parola
    // alıyor, yani hiçbir şirkete bağlı olmayan bir kullanıcı yaratırdı — kayıt akışının
    // kiracı kurma, VKN doğrulama ve ilk kullanıcıyı sahip yapma adımlarını atlayarak.
    // Kayıt tek kapıdan geçiyor: /account/signup.
    //
    // Bugün bu uç zaten 500 alıyordu (first_name NOT NULL), ama bu tesadüfi bir engel:
    // sütuna varsayılan verildiği gün sessizce sahipsiz hesaplar açılmaya başlardı.
    .Add(builder =>
    {
        if (builder is not RouteEndpointBuilder { RoutePattern.RawText: "/register" }) return;

        builder.RequestDelegate = static context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        };
    });
app.MapIdentityApiAdditionalEndpoints<ApplicationUser>();
// API şeması ve Scalar arayüzü yalnızca geliştirmede açılır; prod'da saldırı yüzeyini
// gereksiz genişletmemek için kapalıdır.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

await app.RunAsync();
