using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rota.Api.Identity;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;
using Rota.Domain.Identities;
using Rota.Infrastructure.Persistence;

namespace Rota.Tests.Database;

/// <summary>
/// Kimin konsola girebildiği.
///
/// <para>Kural <see cref="ApplicationSignInManager"/>'da tek noktada duruyor: parola girişi,
/// iki adımlı doğrulama ve harici (Google/Microsoft) girişlerin tamamı <c>PreSignInCheck</c>
/// üzerinden oraya uğruyor. Bu yüzden testler de gerçek <see cref="SignInManager{TUser}"/>
/// örneği üzerinden çalışıyor — kuralı kopyalayan bir yardımcıyı sınamak, asıl yolun
/// değişmesi hâlinde yeşil kalırdı.</para>
/// </summary>
[TestFixture]
public sealed class SignInEligibilityTests : DatabaseTestBase
{
    /// <summary>
    /// Uygulamanın kimlik kaydının testteki karşılığı. <c>AddSignInManager</c> sırası
    /// Program.cs'tekiyle aynı: <c>AddApiEndpoints</c>'ten sonra gelmezse kendi
    /// yöneticimiz eziliyor.
    /// </summary>
    private static ServiceProvider BuildIdentity(Guid companyId)
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddAuthentication();

        services.AddScoped(_ => PostgresFixture.CreateContext(companyId));
        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());

        services.AddIdentityCore<ApplicationUser>(options => options.SignIn.RequireConfirmedEmail = true)
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddApiEndpoints()
            .AddSignInManager<ApplicationSignInManager>();

        return services.BuildServiceProvider();
    }

    private static async Task<bool> CanSignInAsync(Guid companyId, Guid userId)
    {
        await using var provider = BuildIdentity(companyId);
        using var scope = provider.CreateScope();

        var signInManager = scope.ServiceProvider.GetRequiredService<SignInManager<ApplicationUser>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByIdAsync(userId.ToString());
        Assert.That(user, Is.Not.Null, "test kullanıcısı okunamadı");

        return await signInManager.CanSignInAsync(user!);
    }

    /// <summary>VKN algoritmik olarak geçerli olmak zorunda; bu numara yalnızca burada kullanılıyor.</summary>
    private const string Vkn = "9000000017";

    /// <summary>
    /// Fixture'ın şirketi. Var olanı döndürüyor: VKN üzerinde tekil indeks var ve her test
    /// kendi şirketini açmaya kalksa ikincisi kısıta takılırdı. Testleri birbirinden ayıran
    /// şey şirket değil, kullanıcılar — her test kendi kullanıcısını açıyor.
    /// </summary>
    private static async Task<Guid> SeedCompanyAsync()
    {
        await using var db = PostgresFixture.CreateSystemContext();

        if (await db.Companies.FirstOrDefaultAsync(c => c.TaxNumber == Vkn) is { } existing)
            return existing.Id;

        var company = Company.Register("Giriş Testi Lojistik A.Ş.", Vkn);
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        return company.Id;
    }

    private async Task<Guid> SeedUserAsync(bool active = true)
    {
        await using var db = NewContext();

        var email = $"{Guid.NewGuid():N}@ornek.test";
        var user = new ApplicationUser
        {
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            // Doğrulanmamış e-posta zaten temel sınıfta eleniyor; buradaki testler
            // onun üstüne eklenen iki kuralı sınıyor.
            EmailConfirmed = true,
            FirstName = "Giriş",
            LastName = "Testi",
            SecurityStamp = Guid.NewGuid().ToString("N"),
        };

        if (!active) user.Deactivate();

        db.Users.Add(user);
        await db.SaveChangesAsync();

        return user.Id;
    }

    private static async Task AddMembershipAsync(Guid companyId, Guid userId)
    {
        await using var db = PostgresFixture.CreateContext(companyId);
        db.CompanyUsers.Add(CompanyUser.Create(userId, companyId, SystemRoles.Member, isDefault: true));
        await db.SaveChangesAsync();
    }

    [Test]
    public async Task Sirketine_bagli_aktif_hesap_girebiliyor()
    {
        var companyId = await SeedCompanyAsync();
        var userId = await SeedUserAsync();
        await AddMembershipAsync(companyId, userId);

        Assert.That(await CanSignInAsync(companyId, userId), Is.True);
    }

    [Test]
    public async Task Sirketsiz_hesap_giremiyor()
    {
        // Üyeliği kaldırılan kullanıcının hâli. Girebilseydi konsolun tamamı açılıyor ama
        // her ekran ayrı ayrı hata veriyordu; sorun ekranda değil, içeri alınmasındaydı.
        var companyId = await SeedCompanyAsync();
        var userId = await SeedUserAsync();

        Assert.That(await CanSignInAsync(companyId, userId), Is.False);
    }

    [Test]
    public async Task Askiya_alinan_hesap_giremiyor()
    {
        // Üyeliği duruyor: eleme askıya almadan geliyor, üyelik eksikliğinden değil.
        var companyId = await SeedCompanyAsync();
        var userId = await SeedUserAsync(active: false);
        await AddMembershipAsync(companyId, userId);

        Assert.That(await CanSignInAsync(companyId, userId), Is.False);
    }
}
