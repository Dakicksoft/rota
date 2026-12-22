using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Security;

namespace Rota.Tests.Api;

/// <summary>
/// API'yi gerçek boru hattıyla ayağa kaldıran test fabrikası.
///
/// <para><b>Neden gerekli:</b> 80 uç kayıtçısının hiçbiri HTTP üzerinden sınanmamıştı.
/// Yönlendirme, model bağlama, yetki politikası, durum kodu ve JSON sözleşmesi yalnızca
/// elle tarayıcıda denendiğinde görülüyordu. Bu oturumda bulunan hataların bir kısmı tam
/// olarak bu katmandaydı.</para>
///
/// <para><b>Kimlik doğrulama:</b> testler çerezle giriş yapmak yerine <c>Test</c> şemasıyla
/// principal kuruyor. Amaç yetkinin <b>doğru uca bağlanıp bağlanmadığını</b> sınamak;
/// çerez/oturum akışını taklit etmek değil. Şema yalnızca test derlemesinde kayıtlı,
/// üretim boru hattına hiçbir şey eklemiyor.</para>
/// </summary>
public sealed class RotaApiFactory(string connectionString)
    : WebApplicationFactory<Rota.Api.ApiEntryPoint>
{
    /// <summary>İzinleri taşıyan başlık; virgülle ayrılmış izin kodları.</summary>
    public const string PermissionsHeader = "X-Test-Permissions";

    /// <summary>Kiracı kimliğini taşıyan başlık.</summary>
    public const string CompanyHeader = "X-Test-Company";

    /// <summary>Oturum sahibinin kimliği; verilmezse her istekte rastgele üretilir.</summary>
    public const string UserHeader = "X-Test-User";

    public const string TestScheme = "Test";

    /// <summary>Google ve Microsoft'un yerine geçen sahte kimlik sağlayıcı.</summary>
    internal StubIdentityProvider IdentityProvider { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Uygulama açılışta göç ve seed çalıştırıyor; kendi kapsayıcımıza bağlanıyoruz ki
        // veritabanı entegrasyon testlerinin kapsayıcısı kirlenmesin.
        builder.UseSetting("DatabaseSettings:DBProvider", "postgresql");
        builder.UseSetting("DatabaseSettings:ConnectionString", connectionString);

        // Seed yalnızca bu ortamda çalışıyor ve testlere gerçek bir kiracı veriyor.
        builder.UseEnvironment("Development");

        builder.UseSetting("ClientBaseUrl", StubIdentityProvider.ClientBaseUrl);
        builder.UseSetting("Authentication:Google:ClientId", StubIdentityProvider.ClientId);
        builder.UseSetting("Authentication:Google:ClientSecret", "test-secret");
        builder.UseSetting("Authentication:Microsoft:ClientId", StubIdentityProvider.ClientId);
        builder.UseSetting("Authentication:Microsoft:ClientSecret", "test-secret");
        builder.UseSetting("Authentication:Microsoft:TenantId", "common");

        builder.ConfigureTestServices(services =>
        {
            // Yalnızca sağlayıcı adreslerini yakalar; diğer dış istekler olduğu gibi geçer.
            services.ConfigureHttpClientDefaults(http =>
                http.AddHttpMessageHandler(() => new StubIdentityProviderHandler(IdentityProvider)));

            services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestScheme;
                    options.DefaultChallengeScheme = TestScheme;
                })
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestScheme, _ => { });
        });
    }

    /// <summary>
    /// Verilen izinlerle istemci üretir. İzin verilmezse kimlik doğrulanmamış istemci
    /// döner — 401 beklentisi bu şekilde sınanıyor.
    /// </summary>
    public HttpClient CreateClientWith(Guid companyId, params string[] permissions)
    {
        var client = CreateClient();

        client.DefaultRequestHeaders.Add(CompanyHeader, companyId.ToString());
        client.DefaultRequestHeaders.Add(PermissionsHeader, string.Join(',', permissions));

        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) IdentityProvider.Dispose();
    }

    /// <summary>Kimliği doğrulanmamış istemci.</summary>
    public HttpClient CreateAnonymousClient() => CreateClient();
}

/// <summary>
/// Başlıktan principal kuran test şeması.
///
/// <para>İzinler <see cref="Permissions.ClaimType"/> claim'i olarak basılıyor; gerçek
/// <c>PermissionAuthorizationHandler</c> ve joker eşleştirici bu claim'lere bakıyor.
/// Yani yetki yolu taklit edilmiyor, yalnızca girişi besleniyor.</para>
/// </summary>
internal sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(RotaApiFactory.CompanyHeader, out var company))
            return Task.FromResult(AuthenticateResult.NoResult());

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier,
                Request.Headers.TryGetValue(RotaApiFactory.UserHeader, out var userId)
                    ? userId.ToString()
                    : Guid.CreateVersion7().ToString()),
            new(ClaimTypes.Name, "test@rota.test"),
            new("CompanyId", company.ToString()),
        };

        if (Request.Headers.TryGetValue(RotaApiFactory.PermissionsHeader, out var permissions))
            claims.AddRange(permissions.ToString()
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => new Claim(Permissions.ClaimType, p)));

        var identity = new ClaimsIdentity(claims, RotaApiFactory.TestScheme);
        var ticket = new AuthenticationTicket(
            new ClaimsPrincipal(identity), RotaApiFactory.TestScheme);

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
