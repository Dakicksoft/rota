using Rota.Domain.Entities;

namespace Rota.Tests.Adjuncts;

[TestFixture]
public sealed class FleetOpsAdjunctTests
{
    [Test]
    public void Issue_create_normalises_priority_and_resolves()
    {
        var issue = Issue.Create("Fren arızası", category: "mechanical", priority: "HIGH");
        Assert.Multiple(() =>
        {
            Assert.That(issue.PublicId, Does.StartWith("issue_"));
            Assert.That(issue.Priority, Is.EqualTo("high"));
            Assert.That(issue.Status, Is.EqualTo("pending"));
        });

        issue.Resolve(DateTime.UtcNow);
        Assert.Multiple(() =>
        {
            Assert.That(issue.Status, Is.EqualTo("resolved"));
            Assert.That(issue.ResolvedAt, Is.Not.Null);
        });
    }

    [Test]
    public void Maintenance_totals_labor_plus_parts_and_completes()
    {
        var m = Maintenance.Create(Guid.CreateVersion7(), "Periyodik bakım", laborCost: 30000, partsCost: 20000);
        Assert.Multiple(() =>
        {
            Assert.That(m.PublicId, Does.StartWith("maint_"));
            Assert.That(m.TotalCost, Is.EqualTo(50000));
            Assert.That(m.Status, Is.EqualTo("open"));
        });

        m.Complete(DateTime.UtcNow);
        Assert.Multiple(() =>
        {
            Assert.That(m.Status, Is.EqualTo("completed"));
            Assert.That(m.CompletedAt, Is.Not.Null);
        });
    }

    [Test]
    public void Maintenance_total_is_null_when_no_costs()
    {
        Assert.That(Maintenance.Create(null, "Kontrol").TotalCost, Is.Null);
    }

    [Test]
    public void FuelReport_create_holds_amount_and_public_id()
    {
        var fuel = FuelReport.Create(Guid.CreateVersion7(), null, volume: 45.5, volumeUnit: "L", amount: 120000);
        Assert.Multiple(() =>
        {
            Assert.That(fuel.PublicId, Does.StartWith("fuel_"));
            Assert.That(fuel.Amount, Is.EqualTo(120000));
            Assert.That(fuel.Currency, Is.EqualTo("TRY"));
        });
    }
}
