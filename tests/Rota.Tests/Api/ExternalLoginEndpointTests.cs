using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;
using Rota.Domain.Identities;

namespace Rota.Tests.Api;

/// <summary>
/// Google ve Microsoft ile girişin saldırı senaryoları.
///
/// <para>Kural: harici kimlik bir hesaba yalnızca o hesapta oturum açıkken bağlanır ve
/// giriş yalnızca bağlı kimlikle yapılır. Sağlayıcının söylediği e-posta hiçbir yerde
/// hesap seçmek için kullanılmaz.</para>
/// </summary>
[TestFixture]
public sealed class ExternalLoginEndpointTests : ApiTestBase
{
    private const string SessionCookie = ".AspNetCore.Identity.Application";

    private static StubIdentityProvider Provider => ApiFixture.Factory.IdentityProvider;

    // ── Saldırılar ───────────────────────────────────────────────────────────

    [Test]
    public async Task Foreign_tenant_with_victims_email_cannot_enter_existing_account()
    {
        var victim = await SeedUserAsync();
        using var attacker = AnonymousClient();

        var response = await SignInAsync(attacker, "microsoft",
            StubToken.Microsoft(Guid.NewGuid(), Guid.NewGuid(), victim.Email!));

        await AssertRejectedAsync(response);
        Assert.That(await LoginCountAsync(victim.Id), Is.Zero, "saldırganın kimliği hesaba bağlandı");
    }

    [Test]
    public async Task Google_identity_with_victims_email_cannot_enter_existing_account()
    {
        var victim = await SeedUserAsync();
        using var attacker = AnonymousClient();

        var response = await SignInAsync(attacker, "google",
            StubToken.Google(Guid.NewGuid().ToString("N"), victim.Email!));

        await AssertRejectedAsync(response);
        Assert.That(await LoginCountAsync(victim.Id), Is.Zero);
    }

    [Test]
    public async Task Same_object_id_in_another_tenant_is_a_different_identity()
    {
        var user = await SeedUserAsync();
        var objectId = Guid.NewGuid();
        await SeedLoginAsync(user.Id, "Microsoft", $"{Guid.NewGuid()}:{objectId}");
        using var attacker = AnonymousClient();

        var response = await SignInAsync(attacker, "microsoft",
            StubToken.Microsoft(Guid.NewGuid(), objectId, user.Email!));

        await AssertRejectedAsync(response);
    }

    [Test]
    public async Task Legacy_login_without_tenant_no_longer_grants_access()
    {
        // Eski uç yalnızca oid yazıyordu ve kaydı kimin açtığı bilinemez; saldırgan da olabilir.
        var user = await SeedUserAsync();
        var objectId = Guid.NewGuid();
        await SeedLoginAsync(user.Id, "Microsoft", objectId.ToString());
        using var client = AnonymousClient();

        var response = await SignInAsync(client, "microsoft",
            StubToken.Microsoft(Guid.NewGuid(), objectId, user.Email!));

        await AssertRejectedAsync(response);
    }

    [TestCase("microsoft")]
    [TestCase("google")]
    public async Task Callback_prepared_in_another_browser_is_rejected(string provider)
    {
        // Giriş CSRF'i: saldırgan kendi kodunu ve state'ini kurbanın tarayıcısına taşıyor.
        var (token, _) = await SeedLinkedIdentityAsync(provider);
        using var attacker = AnonymousClient();
        using var victimBrowser = AnonymousClient();

        var authorizationUrl = await BeginAsync(attacker, provider);
        var code = Provider.Authorize(authorizationUrl, token);

        await AssertRejectedAsync(await CompleteAsync(victimBrowser, provider, StateOf(authorizationUrl), code));
    }

    [TestCase("microsoft")]
    [TestCase("google")]
    public async Task State_can_be_used_only_once(string provider)
    {
        var (token, _) = await SeedLinkedIdentityAsync(provider);

        // Çerez elle taşınıyor: tarayıcının çerezi silmesi değil, sunucunun reddi sınanıyor.
        using var client = ApiFixture.Factory.CreateClient(new() { HandleCookies = false });

        var begin = await client.GetAsync(BeginPath(provider));
        var authorizationUrl = (await begin.Content.ReadFromJsonAsync<string>())!;

        if (begin.Headers.TryGetValues("Set-Cookie", out var cookies))
            client.DefaultRequestHeaders.Add("Cookie", string.Join("; ", cookies.Select(c => c.Split(';')[0])));

        var state = StateOf(authorizationUrl);
        var first = await CompleteAsync(client, provider, state, Provider.Authorize(authorizationUrl, token));
        var second = await CompleteAsync(client, provider, state, Provider.Authorize(authorizationUrl, token));

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK), await first.Content.ReadAsStringAsync());
        await AssertRejectedAsync(second);
    }

    [Test]
    public async Task State_of_one_provider_is_not_accepted_by_the_other()
    {
        var (token, _) = await SeedLinkedIdentityAsync("google");
        using var client = AnonymousClient();

        var authorizationUrl = await BeginAsync(client, "microsoft");
        var code = Provider.Authorize(authorizationUrl, token);

        await AssertRejectedAsync(await CompleteAsync(client, "google", StateOf(authorizationUrl), code));
    }

    [Test]
    public async Task Invalid_id_token_is_rejected(
        [Values("microsoft", "google")] string provider,
        [Values("signature", "audience", "issuer", "expired", "nonce")] string defect)
    {
        var (token, _) = await SeedLinkedIdentityAsync(provider);
        using var client = AnonymousClient();

        var broken = defect switch
        {
            "signature" => token with { ForgedSignature = true },
            "audience" => token with { Audience = "another-application" },
            // Var olan bir kiracının issuer'ı, ama tid talebiyle uyuşmuyor.
            "issuer" => token with { Issuer = $"https://login.microsoftonline.com/{Guid.NewGuid()}/v2.0" },
            "expired" => token with { Expires = DateTime.UtcNow.AddHours(-1) },
            _ => token with { Nonce = "replayed-from-another-login" },
        };

        await AssertRejectedAsync(await SignInAsync(client, provider, broken));
    }

    [Test]
    public async Task Unknown_identity_does_not_create_an_account()
    {
        var email = $"{Guid.NewGuid():N}@ornek.test";
        using var client = AnonymousClient();

        await AssertRejectedAsync(await SignInAsync(client, "microsoft",
            StubToken.Microsoft(Guid.NewGuid(), Guid.NewGuid(), email)));

        await WithDbAsync(async db =>
            Assert.That(await db.Users.AnyAsync(u => u.Email == email), Is.False));
    }

    // ── Bağlama ──────────────────────────────────────────────────────────────

    [TestCase("microsoft")]
    [TestCase("google")]
    public async Task Signed_in_user_links_identity_and_then_signs_in_with_it(string provider)
    {
        var user = await SeedUserAsync();
        // Sağlayıcıdaki e-posta hesabınkinden farklı: eşleşme aranmadığının kanıtı.
        var token = NewToken(provider, "baska@ornek.test");
        using var signedIn = SignedInClient(user.Id);
        using var anonymous = AnonymousClient();

        var linked = await SignInAsync(signedIn, provider, token, link: true);
        Assert.That(linked.StatusCode, Is.EqualTo(HttpStatusCode.OK), await linked.Content.ReadAsStringAsync());
        Assert.That(await LoginCountAsync(user.Id), Is.EqualTo(1));

        var response = await SignInAsync(anonymous, provider, token);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That(IssuesSession(response), Is.True, "oturum çerezi verilmedi");
    }

    [Test]
    public async Task Linking_requires_a_session()
    {
        using var client = AnonymousClient();

        var response = await client.GetAsync(BeginPath("microsoft", link: true));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Link_started_by_one_user_cannot_be_completed_by_another()
    {
        var starter = await SeedUserAsync();
        var other = await SeedUserAsync();
        using var client = SignedInClient(starter.Id);

        var authorizationUrl = await BeginAsync(client, "microsoft", link: true);
        var code = Provider.Authorize(authorizationUrl, NewToken("microsoft", starter.Email!));

        // Aynı tarayıcıda oturum değişti.
        client.DefaultRequestHeaders.Remove(RotaApiFactory.UserHeader);
        client.DefaultRequestHeaders.Add(RotaApiFactory.UserHeader, other.Id.ToString());

        await AssertRejectedAsync(await CompleteAsync(client, "microsoft", StateOf(authorizationUrl), code));
        Assert.That(await LoginCountAsync(starter.Id) + await LoginCountAsync(other.Id), Is.Zero);
    }

    [Test]
    public async Task Identity_linked_to_another_account_cannot_be_taken_over()
    {
        var (token, owner) = await SeedLinkedIdentityAsync("microsoft");
        var other = await SeedUserAsync();
        using var client = SignedInClient(other.Id);

        await AssertRejectedAsync(await SignInAsync(client, "microsoft", token, link: true));

        Assert.That(await LoginCountAsync(owner.Id), Is.EqualTo(1));
        Assert.That(await LoginCountAsync(other.Id), Is.Zero);
    }

    // ── Yardımcılar ──────────────────────────────────────────────────────────

    /// <summary>
    /// <c>state</c> bilerek gönderiliyor: önbellekten çalışan eski istemci sürümleri hâlâ
    /// yolluyor ve sunucu bunu yok sayıp kendi değerini üretmeli.
    /// </summary>
    private static string BeginPath(string provider, bool link = false) =>
        link
            ? $"/account/{provider}/linkUrl"
            : $"/account/{provider}/loginUrl?state={Uri.EscapeDataString(StubIdentityProvider.ClientBaseUrl)}";

    private static async Task<string> BeginAsync(HttpClient client, string provider, bool link = false)
    {
        var response = await client.GetAsync(BeginPath(provider, link));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());

        return (await response.Content.ReadFromJsonAsync<string>())!;
    }

    private static string StateOf(string authorizationUrl) =>
        QueryHelpers.ParseQuery(new Uri(authorizationUrl).Query)["state"].ToString();

    private static Task<HttpResponseMessage> CompleteAsync(
        HttpClient client, string provider, string state, string code) =>
        client.PostAsync(
            $"/account/{provider}/signIn?state={Uri.EscapeDataString(state)}&code={Uri.EscapeDataString(code)}", null);

    private static async Task<HttpResponseMessage> SignInAsync(
        HttpClient client, string provider, StubToken token, bool link = false)
    {
        var authorizationUrl = await BeginAsync(client, provider, link);

        return await CompleteAsync(
            client, provider, StateOf(authorizationUrl), Provider.Authorize(authorizationUrl, token));
    }

    private static bool IssuesSession(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
        && cookies.Any(c => c.StartsWith(SessionCookie + "=", StringComparison.Ordinal)
                            && !c.StartsWith(SessionCookie + "=;", StringComparison.Ordinal));

    private static async Task AssertRejectedAsync(HttpResponseMessage response)
    {
        Assert.That(IssuesSession(response), Is.False, "reddedilmesi gereken girişe oturum verildi");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest),
            await response.Content.ReadAsStringAsync());
    }

    private static HttpClient SignedInClient(Guid userId)
    {
        var client = ClientWith();
        client.DefaultRequestHeaders.Add(RotaApiFactory.UserHeader, userId.ToString());

        return client;
    }

    private static StubToken NewToken(string provider, string email) =>
        provider == "microsoft"
            ? StubToken.Microsoft(Guid.NewGuid(), Guid.NewGuid(), email)
            : StubToken.Google(Guid.NewGuid().ToString("N"), email);

    private static async Task<(StubToken Token, ApplicationUser User)> SeedLinkedIdentityAsync(string provider)
    {
        var user = await SeedUserAsync();
        var token = NewToken(provider, user.Email!);

        if (provider == "microsoft")
            await SeedLoginAsync(user.Id, "Microsoft", $"{token.Claims["tid"]}:{token.Claims["oid"]}");
        else
            await SeedLoginAsync(user.Id, "Google", (string)token.Claims["sub"]);

        return (token, user);
    }

    private static async Task<ApplicationUser> SeedUserAsync()
    {
        var email = $"{Guid.NewGuid():N}@ornek.test";
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FirstName = "Harici",
            LastName = "Giriş",
        };

        using var scope = ApiFixture.Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var result = await userManager.CreateAsync(user);
        Assert.That(result.Succeeded, Is.True, result.ToString());

        // Şirketsiz hesap zaten giremiyor; reddin gerekçesi o olmasın.
        await WithDbAsync(async db =>
        {
            db.CompanyUsers.Add(CompanyUser.Create(
                user.Id, ApiFixture.CompanyId, SystemRoles.Member, isDefault: true));
            await db.SaveChangesAsync();
        });

        return user;
    }

    private static async Task SeedLoginAsync(Guid userId, string provider, string key)
    {
        using var scope = ApiFixture.Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await userManager.FindByIdAsync(userId.ToString()))!;
        var result = await userManager.AddLoginAsync(user, new UserLoginInfo(provider, key, provider));

        Assert.That(result.Succeeded, Is.True, result.ToString());
    }

    private static async Task<int> LoginCountAsync(Guid userId)
    {
        var count = 0;
        await WithDbAsync(async db => count = await db.UserLogins.CountAsync(l => l.UserId == userId));

        return count;
    }
}
