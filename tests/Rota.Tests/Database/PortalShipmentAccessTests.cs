using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.Portal;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Portalda sevkiyat erişimi.
///
/// <para><b>Tek kritik kural:</b> müşteri yalnızca kendi sevkiyatını görebilir. Kimlik
/// istekten değil oturumdan geliyor, ama sorgunun kendisi de bunu doğrulamak zorunda —
/// aksi hâlde ileride kimliği parametre olarak alan başka bir çağıran, farkında olmadan
/// başkasının verisini açardı.</para>
///
/// <para>Kiracı kapsamı (global süzgeç) ile müşteri kapsamı ayrı katmanlar; ikisi de
/// ayrı ayrı sınanıyor.</para>
/// </summary>
[TestFixture]
public sealed class PortalShipmentAccessTests : DatabaseTestBase
{
    private async Task<(Guid CustomerId, Guid OrderId)> SeedOrderAsync(string customerName)
    {
        await using var db = NewContext();

        var contact = Contact.Create(customerName);
        db.Contacts.Add(contact);

        var place = Place.Create("Depo", new PlaceAddress(Street1: "Atatürk Cd. 1", District: "Kadıköy", City: "İstanbul"));
        db.Places.Add(place);
        await db.SaveChangesAsync();

        var payload = Payload.Create();
        db.Payloads.Add(payload);
        await db.SaveChangesAsync();

        var order = Order.Create(payload.Id, customerId: contact.Id, customerType: "contact");
        db.Orders.Add(order);

        db.Waypoints.Add(Waypoint.Create(payload.Id, place.Id, sequence: 1, type: "pickup"));
        await db.SaveChangesAsync();

        return (contact.Id, order.Id);
    }

    [Test]
    public async Task Musteri_kendi_sevkiyatini_gorebiliyor()
    {
        var (customerId, orderId) = await SeedOrderAsync("Kendi Müşterisi");

        await using var db = NewContext();
        var result = await new GetPortalShipmentHandler(db)
            .Handle(new GetPortalShipmentQuery(orderId, customerId), default);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Not.Null, "müşteri kendi sevkiyatını göremiyor");
            Assert.That(result!.Id, Is.EqualTo(orderId));
            Assert.That(result.StatusLabel, Is.Not.Empty, "durum Türkçe karşılığıyla dönmeli");
        });
    }

    [Test]
    public async Task Baskasinin_sevkiyati_gorunmuyor()
    {
        // Asıl kural. Aynı şirketteki iki müşteri birbirinin sevkiyatını görmemeli.
        var (_, orderId) = await SeedOrderAsync("Birinci Müşteri");
        var (digerMusteri, _) = await SeedOrderAsync("İkinci Müşteri");

        await using var db = NewContext();
        var result = await new GetPortalShipmentHandler(db)
            .Handle(new GetPortalShipmentQuery(orderId, digerMusteri), default);

        Assert.That(result, Is.Null, "başka müşterinin sevkiyatı görülebildi");
    }

    [Test]
    public async Task Duraklar_adresleriyle_donuyor()
    {
        // Müşteriye PlaceId göstermenin anlamı yok; adres tek satıra indiriliyor.
        var (customerId, orderId) = await SeedOrderAsync("Adres Müşterisi");

        await using var db = NewContext();
        var result = await new GetPortalShipmentHandler(db)
            .Handle(new GetPortalShipmentQuery(orderId, customerId), default);

        Assert.That(result!.Stops, Has.Count.EqualTo(1));

        var stop = result.Stops[0];

        Assert.Multiple(() =>
        {
            Assert.That(stop.PlaceName, Is.EqualTo("Depo"));
            Assert.That(stop.Address, Does.Contain("Kadıköy").And.Contain("İstanbul"));
            // Boş parçalar virgül yığını bırakmamalı.
            Assert.That(stop.Address, Does.Not.Contain(", ,"));
        });
    }

    [Test]
    public async Task Olmayan_sevkiyat_null_donuyor()
    {
        var (customerId, _) = await SeedOrderAsync("Boş Müşteri");

        await using var db = NewContext();
        var result = await new GetPortalShipmentHandler(db)
            .Handle(new GetPortalShipmentQuery(Guid.NewGuid(), customerId), default);

        Assert.That(result, Is.Null);
    }
}
