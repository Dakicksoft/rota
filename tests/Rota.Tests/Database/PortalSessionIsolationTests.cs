using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Domain.Entities;
using Rota.Infrastructure.Services;

namespace Rota.Tests.Database;

/// <summary>
/// Vitrin ve kurumsal portal oturumlarının birbirine karışmaması.
///
/// <para><b>Neden kritik:</b> iki portal aynı <c>CustomerAccount</c> tablosunu ve aynı
/// oturum tablosunu paylaşıyor. Kapsam ayrımı tutmazsa, bir mağazadan alışveriş yapmak
/// için açılmış bir oturumla o şirketin sevkiyat, fatura ve teslim kanıtı verisine
/// ulaşılabilir — ya da tersi. İki yön de ayrı ayrı sınanıyor çünkü biri tutup öteki
/// tutmayabilir.</para>
/// </summary>
[TestFixture]
public sealed class PortalSessionIsolationTests : DatabaseTestBase
{
    private const string Password = "P@ssw0rd!123";

    private CustomerAuthService NewService() =>
        new(PostgresFixture.CreateContext(CompanyId), NullLogger<CustomerAuthService>.Instance);

    /// <summary>Kişi + giriş hesabı hazırlar; her test kendi kiracısında çalışıyor.</summary>
    private async Task<(Guid ContactId, string Email)> SeedCustomerAsync()
    {
        var email = $"musteri-{Guid.NewGuid():N}@ornek.com";

        await using var db = NewContext();
        var contact = Contact.Create("Portal Müşterisi");
        db.Contacts.Add(contact);
        await db.SaveChangesAsync();

        var result = await NewService().CreateAccountForContactAsync(contact.Id, email, Password);
        Assert.That(result.Succeeded, Is.True, result.Error);

        return (contact.Id, email);
    }

    private async Task<Guid> SeedStoreAsync()
    {
        await using var db = NewContext();
        var store = Store.Create("Test Mağazası", $"store_{Guid.NewGuid():N}");
        db.Stores.Add(store);
        await db.SaveChangesAsync();
        return store.Id;
    }

    [Test]
    public async Task Portal_girisi_calisiyor()
    {
        var (contactId, email) = await SeedCustomerAsync();

        var result = await NewService().LoginToPortalAsync(CompanyId, email, Password);

        Assert.Multiple(() =>
        {
            Assert.That(result.Succeeded, Is.True, result.Error);
            Assert.That(result.ContactId, Is.EqualTo(contactId));
            Assert.That(result.Token, Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public async Task Portal_oturumu_magazaya_bagli_degil()
    {
        var (_, email) = await SeedCustomerAsync();

        var login = await NewService().LoginToPortalAsync(CompanyId, email, Password);

        await using var db = NewContext();
        var session = await db.CustomerSessions.IgnoreQueryFilters()
            .Where(s => s.CompanyId == CompanyId)
            .OrderByDescending(s => s.ExpiresAt)
            .FirstAsync();

        Assert.Multiple(() =>
        {
            Assert.That(login.Succeeded, Is.True);
            Assert.That(session.StoreId, Is.Null, "portal oturumu bir mağazaya bağlanmış");
        });
    }

    [Test]
    public async Task Vitrin_jetonu_portalda_gecmiyor()
    {
        // En tehlikeli yön: mağaza müşterisi olan biri, taşıyıcının sevkiyat ve fatura
        // verisine ulaşamamalı.
        var (_, email) = await SeedCustomerAsync();
        var storeId = await SeedStoreAsync();

        var storefront = await NewService().LoginAsync(CompanyId, storeId, email, Password);
        Assert.That(storefront.Succeeded, Is.True, storefront.Error);

        var asPortal = await NewService().ValidatePortalTokenAsync(storefront.Token!, CompanyId);

        Assert.That(asPortal, Is.Null, "vitrin jetonu portalda kabul edildi");
    }

    [Test]
    public async Task Portal_jetonu_vitrinde_gecmiyor()
    {
        var (_, email) = await SeedCustomerAsync();
        var storeId = await SeedStoreAsync();

        var portal = await NewService().LoginToPortalAsync(CompanyId, email, Password);
        Assert.That(portal.Succeeded, Is.True, portal.Error);

        var asStorefront = await NewService().ValidateTokenAsync(portal.Token!, storeId);

        Assert.That(asStorefront, Is.Null, "portal jetonu vitrinde kabul edildi");
    }

    [Test]
    public async Task Portal_jetonu_kendi_sirketinde_gecerli()
    {
        var (contactId, email) = await SeedCustomerAsync();

        var portal = await NewService().LoginToPortalAsync(CompanyId, email, Password);
        var session = await NewService().ValidatePortalTokenAsync(portal.Token!, CompanyId);

        Assert.Multiple(() =>
        {
            Assert.That(session, Is.Not.Null, "portal jetonu kendi şirketinde reddedildi");
            Assert.That(session!.ContactId, Is.EqualTo(contactId));
            Assert.That(session.StoreId, Is.Null);
        });
    }

    [Test]
    public async Task Baska_sirketin_portalinda_gecmiyor()
    {
        // Anahtar yanlış kiracıya işaret etse bile oturum kabul edilmemeli.
        var (_, email) = await SeedCustomerAsync();

        var portal = await NewService().LoginToPortalAsync(CompanyId, email, Password);
        var elsewhere = await NewService().ValidatePortalTokenAsync(portal.Token!, Guid.NewGuid());

        Assert.That(elsewhere, Is.Null, "jeton başka şirketin portalında kabul edildi");
    }

    [Test]
    public async Task Cikis_yapilan_jeton_gecersiz()
    {
        var (_, email) = await SeedCustomerAsync();

        var portal = await NewService().LoginToPortalAsync(CompanyId, email, Password);
        await NewService().LogoutAsync(portal.Token!);

        Assert.That(await NewService().ValidatePortalTokenAsync(portal.Token!, CompanyId), Is.Null);
    }
}
