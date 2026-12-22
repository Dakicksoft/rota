using Rota.Domain.Entities;

namespace Rota.Tests.Actors;

[TestFixture]
public sealed class ActorEntityTests
{
    [Test]
    public void Contact_create_assigns_public_id_and_normalises_type()
    {
        var contact = Contact.Create("Ahmet Yılmaz", type: "CUSTOMER", email: "a@b.com");
        Assert.Multiple(() =>
        {
            Assert.That(contact.PublicId, Does.StartWith("contact_"));
            Assert.That(contact.Type, Is.EqualTo("customer"));
            Assert.That(contact.Status, Is.EqualTo("active"));
        });
    }

    [Test]
    public void Vendor_create_assigns_public_id()
    {
        Assert.That(Vendor.Create("Aras Kargo", businessId: "1234567890").PublicId, Does.StartWith("vendor_"));
    }

    [Test]
    public void Driver_create_and_update_location()
    {
        var driver = Driver.Create("Mehmet Şoför", phone: "05001112233");
        driver.UpdateLocation(28.9784, 41.0082, DateTime.UtcNow, heading: 90, speed: 42);
        driver.SetOnline(true);
        Assert.Multiple(() =>
        {
            Assert.That(driver.PublicId, Does.StartWith("driver_"));
            Assert.That(driver.Status, Is.EqualTo("available"));
            Assert.That(driver.Online, Is.True);
            Assert.That(driver.Location, Is.Not.Null);
            Assert.That(driver.Location!.X, Is.EqualTo(28.9784));
            Assert.That(driver.Heading, Is.EqualTo(90));
        });
    }

    [Test]
    public void Fleet_and_membership_pivots()
    {
        var fleet = Fleet.Create("İstanbul Filosu", task: "delivery");
        var link = FleetDriver.Create(fleet.Id, Guid.CreateVersion7());
        Assert.Multiple(() =>
        {
            Assert.That(fleet.PublicId, Does.StartWith("fleet_"));
            Assert.That(fleet.Status, Is.EqualTo("active"));
            Assert.That(link.FleetId, Is.EqualTo(fleet.Id));
        });
    }

    [Test]
    public void Vehicle_create_assigns_public_id_and_holds_identity()
    {
        var vehicle = Vehicle.Create("Kamyon-1", plateNumber: "34 ABC 123", make: "Ford", model: "Transit", year: 2022);
        Assert.Multiple(() =>
        {
            Assert.That(vehicle.PublicId, Does.StartWith("vehicle_"));
            Assert.That(vehicle.Make, Is.EqualTo("Ford"));
            Assert.That(vehicle.Year, Is.EqualTo(2022));
        });
    }
}
