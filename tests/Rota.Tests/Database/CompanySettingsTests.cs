using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Şirket ayarları: yasal unvan, VKN ve saat dilimi.
///
/// <para>Üçü de görsel tercih değil. Unvan ve VKN faturaya, e-İrsaliyeye ve U-ETDS
/// bildirimine birebir geçiyor; saat dilimi ise basılan her belgedeki saati kaydırıyor.
/// Bu yüzden doğrulama alan düzeyinde yapılıyor ve değiştirme yetkisi sahipte.</para>
/// </summary>
[TestFixture]
public sealed class CompanySettingsTests : DatabaseTestBase
{
    private static int _vknCounter = 200_000_000;

    /// <summary>Her teste kendi VKN'si — Company kiracı kökü, tablo testler arasında paylaşılıyor.</summary>
    private static string NextVkn()
    {
        var body = Interlocked.Increment(ref _vknCounter).ToString("D9", CultureInfo.InvariantCulture);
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

        return body + (char)('0' + (10 - (sum % 10)) % 10);
    }

    [Test]
    public void Saat_dilimi_degistirilebiliyor()
    {
        var company = Company.Register("Saat Testi A.Ş.", NextVkn());

        company.SetTimezone("Europe/Berlin");

        Assert.That(company.Timezone, Is.EqualTo("Europe/Berlin"));
    }

    [Test]
    public void Taninmayan_saat_dilimi_kaydedilmiyor()
    {
        // Yanlış bir kimlik kaydedilirse basılan her belgede saat kayar ve bu, ancak
        // biri çıktıya bakıp "saat yanlış" diyene kadar fark edilmez.
        var company = Company.Register("Saat Testi A.Ş.", NextVkn());

        Assert.Multiple(() =>
        {
            Assert.That(() => company.SetTimezone("Mars/Olympus_Mons"), Throws.ArgumentException);
            Assert.That(() => company.SetTimezone("  "), Throws.ArgumentException);
            // Reddedilen değer yazılmamış olmalı.
            Assert.That(company.Timezone, Is.EqualTo("Europe/Istanbul"));
        });
    }

    [Test]
    public void Varsayilan_saat_dilimi_istanbul()
    {
        // Ürün Türkiye pazarı için; UTC varsayılanı bütün saatleri üç saat geriye alırdı.
        Assert.That(Company.Register("Varsayılan A.Ş.", NextVkn()).Timezone,
            Is.EqualTo("Europe/Istanbul"));
    }

    [Test]
    public async Task Ayarlar_veritabanina_yaziliyor()
    {
        Guid id;
        await using (var seed = NewContext())
        {
            var company = Company.Register("İlk Unvan A.Ş.", NextVkn());
            seed.Companies.Add(company);
            await seed.SaveChangesAsync();
            id = company.Id;
        }

        var yeniVkn = NextVkn();

        await using (var db = NewContext())
        {
            var company = await db.Companies.SingleAsync(c => c.Id == id);
            company.Rename("Yeni Unvan A.Ş.");
            company.SetTaxNumber(yeniVkn);
            company.SetTimezone("Europe/Berlin");
            await db.SaveChangesAsync();
        }

        await using var check = NewContext();
        var saved = await check.Companies.SingleAsync(c => c.Id == id);

        Assert.Multiple(() =>
        {
            Assert.That(saved.Name, Is.EqualTo("Yeni Unvan A.Ş."));
            Assert.That(saved.TaxNumber, Is.EqualTo(yeniVkn));
            Assert.That(saved.Timezone, Is.EqualTo("Europe/Berlin"));
        });
    }

    [Test]
    public async Task Baskasina_ait_vkn_ye_gecilemiyor()
    {
        // Tekillik kısmi tekil indekste; güncelleme yolu da ona takılmalı, aksi hâlde
        // aynı VKN'li iki kiracı oluşurdu.
        var baskasininVkn = NextVkn();

        await using (var seed = NewContext())
        {
            seed.Companies.Add(Company.Register("Diğer Şirket A.Ş.", baskasininVkn));
            seed.Companies.Add(Company.Register("Bizim Şirket A.Ş.", NextVkn()));
            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var bizim = await db.Companies.SingleAsync(c => c.Name == "Bizim Şirket A.Ş.");
        bizim.SetTaxNumber(baskasininVkn);

        Assert.That(async () => await db.SaveChangesAsync(), Throws.InstanceOf<DbUpdateException>());
    }

    [Test]
    public void Degistirme_izni_yoneticide_yok_sahipte_var()
    {
        var owner = SystemRoles.All.Single(r => r.Name == SystemRoles.Owner);
        var admin = SystemRoles.All.Single(r => r.Name == SystemRoles.Admin);

        Assert.Multiple(() =>
        {
            // Sahip joker izin taşıyor, dolayısıyla yeni izin otomatik kapsanıyor.
            Assert.That(owner.Permissions, Does.Contain(Permissions.All));

            // Yönetici görebiliyor ama değiştiremiyor: unvan ve VKN şirketin kimliğine
            // dair kararlar, operasyonel ayar değil.
            Assert.That(admin.Permissions, Does.Contain(Permissions.CompanyViewSettings));
            Assert.That(admin.Permissions, Does.Not.Contain(Permissions.CompanyManageSettings));
        });
    }

    [Test]
    public void Izinler_katalogda_tanimli()
    {
        // Katalogda olmayan izin seed'de satır üretmez; endpoint herkese kapalı kalır.
        var names = Permissions.Catalog.Select(p => p.Name).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(names, Does.Contain(Permissions.CompanyViewSettings));
            Assert.That(names, Does.Contain(Permissions.CompanyManageSettings));
        });
    }
}
