using Rota.Application.Common.Interfaces;

namespace Rota.Tests.Realtime;

[TestFixture]
public sealed class RealtimeChannelsTests
{
    [Test]
    public void Group_names_use_stable_prefixes_and_compact_guid()
    {
        var id = Guid.CreateVersion7();
        Assert.Multiple(() =>
        {
            Assert.That(RealtimeChannels.Company(id), Is.EqualTo($"company:{id:N}"));
            Assert.That(RealtimeChannels.Order(id), Is.EqualTo($"order:{id:N}"));
            Assert.That(RealtimeChannels.Driver(id), Is.EqualTo($"driver:{id:N}"));
        });
    }

    [Test]
    public void Event_names_are_fleetbase_style_dotted()
    {
        Assert.Multiple(() =>
        {
            Assert.That(RealtimeChannels.DriverLocationChanged, Is.EqualTo("driver.location_changed"));
            Assert.That(RealtimeChannels.OrderActivityChanged, Is.EqualTo("order.activity_changed"));
            Assert.That(RealtimeChannels.OrderAssigned, Is.EqualTo("order.assigned"));
        });
    }

    [Test]
    public void Event_records_carry_expected_payload()
    {
        var driverId = Guid.CreateVersion7();
        var loc = new DriverLocationEvent(driverId, 28.9784, 41.0082, 90, 42, DateTime.UtcNow, null, "Ali Vural");
        Assert.Multiple(() =>
        {
            Assert.That(loc.DriverId, Is.EqualTo(driverId));
            Assert.That(loc.Longitude, Is.EqualTo(28.9784));
            Assert.That(loc.OrderId, Is.Null);
            // Harita marker'ının etiketi bu alandan geliyor; düşerse isimsiz nokta kalır.
            Assert.That(loc.Name, Is.EqualTo("Ali Vural"));
        });
    }
}
