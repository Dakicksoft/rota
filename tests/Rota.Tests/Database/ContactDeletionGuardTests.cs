using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.Contacts.DeleteContact;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Kişi silmenin ticari geçmiş koruması.
///
/// <para><b>Neden var:</b> silme yumuşak, yani satır duruyor — ama global süzgeç onu
/// gizlediği için kişiyi müşteri olarak taşıyan sipariş ve faturalar ekranda <b>adı boş</b>
/// görünmeye başlar. Faturada müşteri adının kaybolması muhasebe açısından sıradan bir
/// görüntü sorunu değil.</para>
///
/// <para><c>Order.CustomerId</c> çok biçimli (contact | vendor) ve yabancı anahtar değil;
/// veritabanı bu bağı korumuyor, kontrol bu yüzden uygulama katmanında.</para>
/// </summary>
[TestFixture]
public sealed class ContactDeletionGuardTests : DatabaseTestBase
{
    private async Task<Contact> SeedContactAsync()
    {
        await using var db = NewContext();
        var contact = Contact.Create("Demir Nakliyat", type: "customer");
        db.Contacts.Add(contact);
        await db.SaveChangesAsync();
        return contact;
    }

    [Test]
    public async Task Gecmisi_olmayan_kisi_silinir()
    {
        var contact = await SeedContactAsync();

        await using var db = NewContext();
        var result = await new DeleteContactHandler(db).Handle(new DeleteContactCommand(contact.Id), default);

        Assert.That(result.Deleted, Is.True);

        await using var check = NewContext();
        Assert.That(await check.Contacts.AnyAsync(c => c.Id == contact.Id), Is.False);
    }

    [Test]
    public async Task Siparisi_olan_kisi_silinmez()
    {
        var contact = await SeedContactAsync();

        await using (var seed = NewContext())
        {
            // PayloadId gevşek bir Guid; bu test için gerçek bir yük kaydı gerekmiyor.
            seed.Orders.Add(Order.Create(payloadId: Guid.CreateVersion7(), customerId: contact.Id));
            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new DeleteContactHandler(db).Handle(new DeleteContactCommand(contact.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Found, Is.True);
            Assert.That(result.Deleted, Is.False);
            Assert.That(result.Error, Does.Contain("sipariş"));
            // Mesaj ne yapılacağını da söylemeli, yoksa kullanıcı çıkmazda kalır.
            Assert.That(result.Error, Does.Contain("pasife"));
        });

        await using var check = NewContext();
        Assert.That(await check.Contacts.AnyAsync(c => c.Id == contact.Id), Is.True);
    }

    [Test]
    public async Task Portal_hesabi_olan_kisi_silinmez()
    {
        var contact = await SeedContactAsync();

        await using (var seed = NewContext())
        {
            seed.CustomerAccounts.Add(CustomerAccount.Create(contact.Id, "musteri@ornek.com", "hash"));
            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new DeleteContactHandler(db).Handle(new DeleteContactCommand(contact.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Deleted, Is.False);
            // Hesap kalsaydı müşteri giriş yapabilir ama arkasındaki kişi hiçbir ekranda
            // görünmezdi.
            Assert.That(result.Error, Does.Contain("portalı hesabı"));
        });
    }
}
