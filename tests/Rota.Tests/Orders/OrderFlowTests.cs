using Rota.Domain.Flow;

namespace Rota.Tests.Orders;

[TestFixture]
public sealed class OrderFlowTests
{
    [Test]
    public void Default_flow_allows_sequential_transitions()
    {
        var flow = OrderFlow.Default();
        Assert.Multiple(() =>
        {
            Assert.That(flow.CanTransition("created", "dispatched"), Is.True);
            Assert.That(flow.CanTransition("dispatched", "started"), Is.True);
            Assert.That(flow.CanTransition("started", "completed"), Is.True);
        });
    }

    [Test]
    public void Default_flow_rejects_skipping_activities()
    {
        var flow = OrderFlow.Default();
        Assert.Multiple(() =>
        {
            Assert.That(flow.CanTransition("created", "completed"), Is.False);
            Assert.That(flow.CanTransition("created", "started"), Is.False);
            Assert.That(flow.CanTransition("dispatched", "completed"), Is.False);
        });
    }

    [Test]
    public void Cancel_allowed_from_active_states_but_completed_is_terminal()
    {
        var flow = OrderFlow.Default();
        Assert.Multiple(() =>
        {
            Assert.That(flow.CanTransition("created", "canceled"), Is.True);
            Assert.That(flow.CanTransition("started", "canceled"), Is.True);
            Assert.That(flow.CanTransition("completed", "canceled"), Is.False); // terminal
        });
    }

    [Test]
    public void Activity_flags_are_exposed()
    {
        var flow = OrderFlow.Default();
        Assert.Multiple(() =>
        {
            Assert.That(flow.Get("completed")!.Complete, Is.True);
            Assert.That(flow.Get("canceled")!.Canceled, Is.True);
            Assert.That(flow.Get("dispatched")!.Complete, Is.False);
            Assert.That(flow.Get("unknown"), Is.Null);
        });
    }

    [Test]
    public void Parse_invalid_json_falls_back_to_default()
    {
        Assert.Multiple(() =>
        {
            Assert.That(OrderFlow.Parse("not json").CanTransition("created", "dispatched"), Is.True);
            Assert.That(OrderFlow.Parse(null).Activities, Is.Not.Empty);
            Assert.That(OrderFlow.Parse("{}").Activities, Is.Not.Empty);
        });
    }

    [Test]
    public void Parse_custom_flow_defines_its_own_transitions()
    {
        const string json = """
        { "activities": [
            { "code": "new", "status": "Yeni", "sequence": 1, "next": ["packed"] },
            { "code": "packed", "status": "Paketlendi", "sequence": 2, "next": ["shipped"] },
            { "code": "shipped", "status": "Gönderildi", "sequence": 3, "next": [], "complete": true }
        ]}
        """;
        var flow = OrderFlow.Parse(json);
        Assert.Multiple(() =>
        {
            Assert.That(flow.CanTransition("new", "packed"), Is.True);
            Assert.That(flow.CanTransition("new", "shipped"), Is.False);
            Assert.That(flow.CanTransition("packed", "shipped"), Is.True);
            Assert.That(flow.Get("shipped")!.Complete, Is.True);
            Assert.That(flow.CanTransition("new", "dispatched"), Is.False); // varsayılan akış yok
        });
    }

    [Test]
    public void DefaultJson_round_trips()
    {
        var flow = OrderFlow.Parse(OrderFlow.DefaultJson());
        Assert.That(flow.CanTransition("created", "dispatched"), Is.True);
        Assert.That(flow.Get("completed")!.Complete, Is.True);
    }
}
