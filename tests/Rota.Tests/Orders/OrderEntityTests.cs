using Rota.Domain.Entities;

namespace Rota.Tests.Orders;

[TestFixture]
public sealed class OrderEntityTests
{
    private static Order NewOrder() => Order.Create(Guid.CreateVersion7(), type: "TRANSPORT");

    [Test]
    public void Create_assigns_public_id_and_defaults()
    {
        var order = NewOrder();
        Assert.Multiple(() =>
        {
            Assert.That(order.PublicId, Does.StartWith("order_"));
            Assert.That(order.Type, Is.EqualTo("transport"));
            Assert.That(order.Status, Is.EqualTo("created"));
            Assert.That(order.Dispatched, Is.False);
        });
    }

    [Test]
    public void Lifecycle_transitions_set_status_and_flags()
    {
        var order = NewOrder();
        order.Assign(Guid.CreateVersion7(), Guid.CreateVersion7());
        order.Dispatch(DateTime.UtcNow);
        Assert.Multiple(() =>
        {
            Assert.That(order.Status, Is.EqualTo("dispatched"));
            Assert.That(order.Dispatched, Is.True);
            Assert.That(order.DriverAssignedId, Is.Not.Null);
        });

        order.Start(DateTime.UtcNow);
        Assert.That(order.Status, Is.EqualTo("started"));
        order.Complete();
        Assert.That(order.Status, Is.EqualTo("completed"));
    }

    [Test]
    public void Cancel_sets_canceled_status()
    {
        var order = NewOrder();
        order.Cancel();
        Assert.That(order.Status, Is.EqualTo("canceled"));
    }

    [Test]
    public void TrackingNumber_generates_rt_prefixed_code()
    {
        var tn = TrackingNumber.Create(Guid.CreateVersion7(), "order");
        Assert.Multiple(() =>
        {
            Assert.That(tn.Code, Does.StartWith("RT"));
            Assert.That(tn.Code, Has.Length.EqualTo(14));   // "RT" + 12 hane
            Assert.That(tn.OwnerType, Is.EqualTo("order"));
        });
    }

    [Test]
    public void Payload_parcel_waypoint_get_public_ids()
    {
        var payload = Payload.Create(dropoffId: Guid.CreateVersion7());
        var parcel = Parcel.Create(payload.Id, "Koli 1", weight: 2.5, weightUnit: "kg");
        var waypoint = Waypoint.Create(payload.Id, Guid.CreateVersion7(), sequence: 1, type: "dropoff");
        Assert.Multiple(() =>
        {
            Assert.That(payload.PublicId, Does.StartWith("payload_"));
            Assert.That(parcel.PublicId, Does.StartWith("parcel_"));
            Assert.That(parcel.PayloadId, Is.EqualTo(payload.Id));
            Assert.That(waypoint.PublicId, Does.StartWith("waypoint_"));
            Assert.That(waypoint.Status, Is.EqualTo("pending"));
        });
    }

    [Test]
    public void OrderConfig_create_and_update_bumps_version()
    {
        var config = OrderConfig.Create("Standart Teslimat", "standard-delivery");
        Assert.That(config.Version, Is.EqualTo(1));
        config.Update("Standart Teslimat v2", flow: "{}", entities: null, tags: null);
        Assert.That(config.Version, Is.EqualTo(2));
    }
}
