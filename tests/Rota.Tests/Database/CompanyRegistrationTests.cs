using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;
using Rota.Domain.Identities;

namespace Rota.Tests.Database;

/// <summary>
/// Kayıt = yeni kiracı açmak.
///
/// <para>Kural: bir şirket = bir kiracı, anahtar VKN. Aynı VKN ile ikinci bir hesap
/// açılabilseydi aynı şirketin iki çalışanı birbirinin verisini göremeyen iki ayrı
/// kiracı kurar, ikisi de eksik bir tabloya bakardı — üstelik bunu fark etmeden.</para>
///
/// <para>Tekillik uygulama katmanındaki sorguya değil, veritabanındaki kısmi tekil
/// indekse emanet: iki kayıt aynı anda geldiğinde ikisi de "bu VKN boş" görür ve
/// yalnızca indeks ikinciyi durdurabilir. Buradaki testler o indeksi sınıyor.</para>
/// </summary>
[TestFixture]
public sealed class CompanyRegistrationTests : DatabaseTestBase
{
    /// <summary>
    /// Her testin kendi VKN'si.
    ///
    /// <para>Sabit bir numara kullanılamıyor: <see cref="Company"/> kiracı kökü olduğu
    /// için <c>ICompanyScoped</c> değil, yani global süzgeç onu kiracıya göre ayırmıyor.
    /// Aynı numarayı iki test kullanırsa ikincisi birincinin bıraktığı satıra takılır ve
    /// sıraya bağlı, açıklaması zor bir kırılma çıkar.</para>
    ///
    /// <para>İlk 9 hane sayaçtan, 10. hane VKN sağlama algoritmasından geliyor —
    /// böylece üretilen her numara gerçekten geçerli.</para>
    /// </summary>
    private static string NextVkn()
    {
        var body = Interlocked.Increment(ref _vknCounter).ToString("D9", CultureInfo.InvariantCulture);
        return body + CheckDigit(body);
    }

    private static int _vknCounter = 100_000_000;

    private static char CheckDigit(string body)
    {
        long sum = 0;

        for (var i = 0; i < 9; i++)
        {
            var t = (body[i] - '0' + (9 - i)) % 10;

            if (t != 0)
            {
                t = (t * (1 << (9 - i))) % 9;
                if (t == 0) t = 9;
            }

            sum += t;
        }

        return (char)('0' + (10 - (sum % 10)) % 10);
    }

    [Test]
    public void Gecerli_vkn_ile_kiraci_acilir()
    {
        var vkn = NextVkn();
        var company = Company.Register("Rota Lojistik Taşımacılık A.Ş.", vkn);

        Assert.Multiple(() =>
        {
            Assert.That(company.Name, Is.EqualTo("Rota Lojistik Taşımacılık A.Ş."));
            Assert.That(company.TaxNumber, Is.EqualTo(vkn));
            Assert.That(company.PublicId, Does.StartWith("company_"));
        });
    }

    [Test]
    public void Gecersiz_vkn_kabul_edilmiyor()
    {
        // Uçtaki doğrulama kullanıcıya anlamlı hata vermek için; buradaki ise geçersiz
        // bir numaranın hiçbir yoldan (seed, içe aktarma, betik) içeri girmemesi için.
        Assert.Multiple(() =>
        {
            Assert.That(() => Company.Register("Test A.Ş.", "4540536921"), Throws.ArgumentException,
                "sağlama hanesi tutmayan numara kabul edildi");
            Assert.That(() => Company.Register("Test A.Ş.", "123456789"), Throws.ArgumentException,
                "9 haneli numara kabul edildi");
            Assert.That(() => Company.Register("Test A.Ş.", "abcdefghij"), Throws.ArgumentException,
                "harf içeren numara kabul edildi");
            Assert.That(() => Company.Register("Test A.Ş.", "   "), Throws.ArgumentException);
            Assert.That(() => Company.Register("  ", NextVkn()), Throws.ArgumentException,
                "unvansız kayıt kabul edildi");
        });
    }

    [Test]
    public async Task Ayni_vkn_ile_ikinci_kiraci_acilamaz()
    {
        var vkn = NextVkn();

        await using var db = NewContext();
        db.Companies.Add(Company.Register("Birinci Lojistik A.Ş.", vkn));
        await db.SaveChangesAsync();

        await using var second = NewContext();
        second.Companies.Add(Company.Register("İkinci Lojistik A.Ş.", vkn));

        Assert.That(async () => await second.SaveChangesAsync(),
            Throws.InstanceOf<DbUpdateException>(),
            "aynı VKN ile ikinci şirket yazılabildi — kısmi tekil indeks çalışmıyor");
    }

    [Test]
    public async Task Farkli_vkn_ile_ikinci_kiraci_acilir()
    {
        await using var db = NewContext();
        db.Companies.Add(Company.Register("Birinci Lojistik A.Ş.", NextVkn()));
        db.Companies.Add(Company.Register("İkinci Lojistik A.Ş.", NextVkn()));

        Assert.That(async () => await db.SaveChangesAsync(), Throws.Nothing);
        Assert.That(await db.Companies.CountAsync(c => c.TaxNumber != null), Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public async Task Vkn_siz_eski_kayitlar_birbirini_engellemiyor()
    {
        // VKN alanı gelmeden önce açılmış şirketler var; hepsinin tax_number'ı null.
        // Süzgeçsiz bir tekil indeks bunların ikincisinden itibaren hepsini reddederdi.
        await using var db = NewContext();
        db.Companies.Add(Company.Create("Eski Şirket 1"));
        db.Companies.Add(Company.Create("Eski Şirket 2"));

        Assert.That(async () => await db.SaveChangesAsync(), Throws.Nothing);
    }

    [Test]
    public async Task Pasife_alinan_sirketin_vkn_si_yeniden_kullanilabilir()
    {
        // Şirket kapanıp yeniden kaydolabilir. Damgalanmış bir kayıt VKN'yi süresiz
        // rehin tutsaydı, o VKN bir daha hiç kullanılamazdı.
        var vkn = NextVkn();

        await using (var db = NewContext())
        {
            db.Companies.Add(Company.Register("Kapanan Lojistik A.Ş.", vkn));
            await db.SaveChangesAsync();
        }

        await using (var db = NewContext())
        {
            var company = await db.Companies.SingleAsync(c => c.TaxNumber == vkn);
            db.Companies.Remove(company);
            await db.SaveChangesAsync();
        }

        await using var fresh = NewContext();
        fresh.Companies.Add(Company.Register("Yeniden Kurulan Lojistik A.Ş.", vkn));

        Assert.That(async () => await fresh.SaveChangesAsync(), Throws.Nothing,
            "pasife alınan şirketin VKN'si yeniden kullanılamıyor");
    }

    [Test]
    public async Task Ilk_kullanici_sahip_ve_varsayilan_uyelik_aliyor()
    {
        // Kaydolan kişi şirketin ilk ve o an tek kullanıcısı. Sahip o olmazsa kimse
        // ekip davet edemez, faturalandırmaya dokunamaz — şirket yönetilemez kalır.
        // IsDefault ise giriş sonrası CompanyId claim'ini üreten alan; false kalırsa
        // kullanıcı giriş yapar ama hiçbir kiracıya bağlanamaz.
        await using var db = NewContext();

        // Gerçek kullanıcı satırı gerekiyor: company_users.user_id, users tablosuna
        // yabancı anahtarla bağlı. Uydurma bir Guid ile kurulan üyelik üretimde
        // oluşamayacak bir durumu sınardı.
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = $"sahip-{suffix}@example.com",
            NormalizedUserName = $"SAHIP-{suffix}@EXAMPLE.COM",
            Email = $"sahip-{suffix}@example.com",
            NormalizedEmail = $"SAHIP-{suffix}@EXAMPLE.COM",
            FirstName = "Sahip",
            LastName = "Kullanıcı",
            SecurityStamp = Guid.NewGuid().ToString(),
        };
        db.Users.Add(user);

        var company = Company.Register("Sahiplik Testi A.Ş.", NextVkn());
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var userId = user.Id;
        db.CompanyUsers.Add(CompanyUser.Create(userId, company.Id, SystemRoles.Owner, isDefault: true));
        await db.SaveChangesAsync();

        var membership = await db.CompanyUsers.SingleAsync(cu => cu.UserId == userId);

        Assert.Multiple(() =>
        {
            Assert.That(membership.Role, Is.EqualTo(SystemRoles.Owner));
            Assert.That(membership.IsDefault, Is.True, "varsayılan üyelik değil — CompanyId claim'i üretilemez");
            Assert.That(membership.CompanyId, Is.EqualTo(company.Id));
        });
    }
}
