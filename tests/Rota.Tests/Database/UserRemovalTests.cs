using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;
using Rota.Application.Features.Iam.ManageUsers;
using Rota.Domain.Entities;
using Rota.Domain.Identities;

namespace Rota.Tests.Database;

/// <summary>
/// Kullanıcıyı şirketten çıkarmanın erişimi gerçekten kesmesi.
///
/// <para>Şirket ve izin talepleri principal'a <b>giriş anında</b> basılıyor ve sonradan
/// kendiliğinden değişmiyor. Üyelik satırını silmek kullanıcının elindeki oturuma
/// dokunmadığı için, çıkarılan kişi oturumu açıkken şirketin verisine tam yetkiyle
/// erişmeye devam ediyordu — çıkarma işlemi tam da bunu engellemek için yapılıyor.</para>
/// </summary>
[TestFixture]
public sealed class UserRemovalTests : DatabaseTestBase
{
    /// <summary>
    /// Gerçek bir şirket satırı: <c>company_users</c> şirkete yabancı anahtarla bağlı,
    /// <see cref="DatabaseTestBase.CompanyId"/> ise yalnızca bağlamın kiracısı — karşılığı
    /// olan bir kayıt yok. VKN algoritmik olarak geçerli olmak zorunda
    /// (<c>Company.Register</c> doğruluyor); bu numara yalnızca burada kullanılıyor.
    /// </summary>
    private const string Vkn = "4540536920";

    private async Task<Guid> SeedCompanyAsync()
    {
        await using var db = PostgresFixture.CreateSystemContext();

        // Var olanı döndürüyor: VKN tekil, her test kendi şirketini açsa ikincisi takılırdı.
        if (await db.Companies.FirstOrDefaultAsync(c => c.TaxNumber == Vkn) is { } existing)
            return existing.Id;

        var company = Company.Register("Çıkarma Testi Lojistik A.Ş.", Vkn);
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        return company.Id;
    }

    private async Task<Guid> SeedUserAsync(string name)
    {
        await using var db = NewContext();

        var email = $"{Guid.NewGuid():N}@ornek.test";
        var user = new ApplicationUser
        {
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            FirstName = name,
            LastName = name,
            SecurityStamp = "giris-aninda-basilan-damga",
        };

        db.Users.Add(user);
        await db.SaveChangesAsync();

        return user.Id;
    }

    private static async Task AddMembershipAsync(Guid companyId, Guid userId, string role)
    {
        await using var db = PostgresFixture.CreateContext(companyId);
        db.CompanyUsers.Add(CompanyUser.Create(userId, companyId, role, isDefault: true));
        await db.SaveChangesAsync();
    }

    [Test]
    public async Task Sirketten_cikarilan_kullanicinin_oturumu_dusuyor()
    {
        var companyId = await SeedCompanyAsync();

        // Şirkette bir sahip kalmalı: sahibi çıkaran istek kuralca reddediliyor ve
        // damganın hiç sınanmadığı bir test olurdu.
        var ownerId = await SeedUserAsync("Sahip");
        var targetId = await SeedUserAsync("Çıkarılan");

        await AddMembershipAsync(companyId, ownerId, SystemRoles.Owner);
        await AddMembershipAsync(companyId, targetId, SystemRoles.Member);

        await using (var db = PostgresFixture.CreateContext(companyId))
        {
            var result = await new RemoveUserHandler(db, new FixedUser(companyId, ownerId))
                .Handle(new RemoveUserCommand(targetId), default);

            Assert.That(result.Success, Is.True, result.Error);
        }

        await using var check = PostgresFixture.CreateContext(companyId);

        var user = await check.Users.AsNoTracking().FirstAsync(u => u.Id == targetId);
        var stillMember = await check.CompanyUsers.AnyAsync(m => m.UserId == targetId);

        Assert.Multiple(() =>
        {
            Assert.That(stillMember, Is.False);
            Assert.That(user.SecurityStamp, Is.Not.EqualTo("giris-aninda-basilan-damga"),
                "damga tazelenmedi — çıkarılan kullanıcı açık oturumuyla çalışmaya devam ederdi");
            // Hesap silinmiyor: geçmiş kayıtlardaki "kim yaptı" izi kopmamalı.
            Assert.That(user.IsActive, Is.True);
        });
    }

    private sealed class FixedUser(Guid companyId, Guid userId) : ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Guid? UserId { get; } = userId;
        public Guid? CompanyId { get; } = companyId;
    }
}
