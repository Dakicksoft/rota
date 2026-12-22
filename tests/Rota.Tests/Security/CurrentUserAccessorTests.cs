using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Rota.Domain.Identities;
using Rota.Infrastructure.Services;

namespace Rota.Tests.Security;

/// <summary>
/// Oturum sahibinin <b>uygulama kullanıcısı</b> olup olmadığının ayrımı.
///
/// <para>Mağaza anahtarı, API anahtarı ve portal anahtarı şemaları <c>NameIdentifier</c>
/// talebine kendi kimliklerini yazıyor. Bunları kullanıcı saymak yalnızca kavramsal bir
/// hata değildi: <c>audit_trails.user_id</c> sütunu <c>identity.users</c> tablosuna bağlı
/// olduğu için vitrinden verilen her sipariş "23503 foreign key violation" ile düşüyordu.</para>
///
/// <para>Testin iki yönü de tutması gerekiyor. Yalnızca "makine şeması null döner"i sınamak
/// yeterli olmazdı: her zaman null dönen bir uygulama da o testi geçer ve konsolun denetim
/// kayıtları sessizce kullanıcısız kalırdı.</para>
/// </summary>
[TestFixture]
public sealed class CurrentUserAccessorTests
{
    private static readonly Guid UserId = Guid.CreateVersion7();

    /// <summary>ASP.NET Identity'nin principal'ı hangi şemayla damgaladığını çerçevenin kendisine sordurur.</summary>
    private static async Task<ClaimsPrincipal> BuildIdentityPrincipalAsync()
    {
        var user = new ApplicationUser { Id = UserId, UserName = "konsol", Email = "konsol@example.test" };
        var store = new SingleUserStore(user);

        var userManager = new UserManager<ApplicationUser>(
            store, Options.Create(new IdentityOptions()), new PasswordHasher<ApplicationUser>(),
            [], [], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(), null!,
            new Microsoft.Extensions.Logging.Abstractions.NullLogger<UserManager<ApplicationUser>>());

        var factory = new UserClaimsPrincipalFactory<ApplicationUser>(
            userManager, Options.Create(new IdentityOptions()));

        return await factory.CreateAsync(user);
    }

    [Test]
    public async Task Konsol_kullanicisinin_kimligi_denetim_kaydina_yaziliyor()
    {
        var principal = await BuildIdentityPrincipalAsync();
        var accessor = new CurrentUserAccessor(new FixedContext(principal));

        Assert.Multiple(() =>
        {
            // Şemayı ezberden varsaymıyoruz: çerçevenin gerçekten ne damgaladığı burada görünüyor.
            Assert.That(principal.Identity!.AuthenticationType, Is.EqualTo(IdentityConstants.ApplicationScheme),
                "Identity principal'ı beklenen şemayla damgalanmıyor — izin listesi güncellenmeli");

            Assert.That(accessor.UserId, Is.EqualTo(UserId),
                "konsol kullanıcısının kimliği kayboldu — denetim kayıtları kullanıcısız kalır");
        });
    }

    [TestCase("StorefrontKey", TestName = "Vitrin anahtari kullanici sayilmiyor")]
    [TestCase("ApiKey", TestName = "API anahtari kullanici sayilmiyor")]
    [TestCase("PortalKey", TestName = "Portal anahtari kullanici sayilmiyor")]
    public void Makine_semalari_kullanici_sayilmiyor(string scheme)
    {
        // Bu şemalar NameIdentifier'a mağaza/anahtar/müşteri kimliği yazıyor. Geçerli bir
        // GUID olması onu kullanıcı yapmıyor — users tablosunda karşılığı yok.
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Guid.CreateVersion7().ToString())], scheme));

        var accessor = new CurrentUserAccessor(new FixedContext(principal));

        Assert.That(accessor.UserId, Is.Null,
            $"{scheme} şeması kullanıcı sayıldı — audit_trails.user_id yabancı anahtarı ihlal edilir");
    }

    [Test]
    public void Kimliksiz_istek_kullanici_dondurmuyor()
    {
        // Arka plan işlerinde ve zamanlanmış görevlerde oturum yok.
        Assert.That(new CurrentUserAccessor(new FixedContext(null)).UserId, Is.Null);
    }

    private sealed class FixedContext(ClaimsPrincipal? user) : Rota.Application.Common.Services.ICurrentUserContext
    {
        public ClaimsPrincipal? GetCurrentUser() => user;
        public void Set(ClaimsPrincipal? _) { }
        public void Clear() { }
    }

    /// <summary>Yalnızca tek kullanıcı tanıyan asgari depo — testin ihtiyacı bu kadar.</summary>
    private sealed class SingleUserStore(ApplicationUser user) : IUserStore<ApplicationUser>
    {
        public Task<string> GetUserIdAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.Id.ToString());
        public Task<string?> GetUserNameAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.UserName);
        public Task<ApplicationUser?> FindByIdAsync(string id, CancellationToken ct) => Task.FromResult<ApplicationUser?>(user);
        public Task<ApplicationUser?> FindByNameAsync(string name, CancellationToken ct) => Task.FromResult<ApplicationUser?>(user);
        public Task<string?> GetNormalizedUserNameAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(u.UserName?.ToUpperInvariant());

        public Task SetUserNameAsync(ApplicationUser u, string? name, CancellationToken ct) => Task.CompletedTask;
        public Task SetNormalizedUserNameAsync(ApplicationUser u, string? name, CancellationToken ct) => Task.CompletedTask;
        public Task<IdentityResult> CreateAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> UpdateAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> DeleteAsync(ApplicationUser u, CancellationToken ct) => Task.FromResult(IdentityResult.Success);
        public void Dispose() { }
    }
}
