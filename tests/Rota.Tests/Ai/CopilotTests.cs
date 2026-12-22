using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Domain.Entities;
using Rota.Infrastructure.Ai;

namespace Rota.Tests.Ai;

/// <summary>Testler için sahte yetenek — kayıt/izin süzme davranışını izole eder.</summary>
internal sealed class FakeCapability(
    string name, AiCapabilityKind kind, string permission) : IAiCapability
{
    public string Name => name;
    public AiCapabilityKind Kind => kind;
    public string Description => $"{name} test yeteneği";
    public string RequiredPermission => permission;
    public string? ArgumentsSchema => null;

    public Task<AiCapabilityResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default) =>
        Task.FromResult(AiCapabilityResult.Ok("{}"));
}

[TestFixture]
public sealed class AiCapabilityRegistryTests
{
    private static AiCapabilityRegistry BuildRegistry() => new(
    [
        new FakeCapability("order.count", AiCapabilityKind.Context, Permissions.FleetOpsListOrder),
        new FakeCapability("driver.availability", AiCapabilityKind.Context, Permissions.FleetOpsListDriver),
        new FakeCapability("finance.summary", AiCapabilityKind.Context, Permissions.LedgerViewReport),
        new FakeCapability("order.assign", AiCapabilityKind.Action, Permissions.FleetOpsAssignOrder),
    ]);

    [Test]
    public void Capability_without_permission_is_not_available()
    {
        var available = BuildRegistry().AvailableFor([Permissions.FleetOpsListOrder]);

        Assert.Multiple(() =>
        {
            Assert.That(available.Select(c => c.Name), Does.Contain("order.count"));
            Assert.That(available.Select(c => c.Name), Does.Not.Contain("finance.summary"),
                "İzni olmayan yetenek listeye girmemeli — verisi modele hiç gitmez.");
            Assert.That(available.Select(c => c.Name), Does.Not.Contain("order.assign"));
        });
    }

    [Test]
    public void Wildcard_permission_unlocks_the_whole_service()
    {
        var available = BuildRegistry().AvailableFor([Permissions.FleetOpsAll]);

        Assert.Multiple(() =>
        {
            Assert.That(available.Select(c => c.Name), Does.Contain("order.count"));
            Assert.That(available.Select(c => c.Name), Does.Contain("driver.availability"));
            Assert.That(available.Select(c => c.Name), Does.Contain("order.assign"));
            Assert.That(available.Select(c => c.Name), Does.Not.Contain("finance.summary"),
                "fleet-ops jokeri muhasebe yeteneğini açmamalı.");
        });
    }

    [Test]
    public void Superadmin_sees_every_capability()
    {
        var available = BuildRegistry().AvailableFor([Permissions.All]);

        Assert.That(available, Has.Count.EqualTo(4));
    }

    [Test]
    public void No_permissions_means_no_capabilities()
    {
        Assert.That(BuildRegistry().AvailableFor([]), Is.Empty);
    }

    [Test]
    public void Kind_filter_separates_read_from_write()
    {
        var registry = BuildRegistry();

        var context = registry.AvailableFor([Permissions.All], AiCapabilityKind.Context);
        var actions = registry.AvailableFor([Permissions.All], AiCapabilityKind.Action);

        Assert.Multiple(() =>
        {
            Assert.That(context, Has.Count.EqualTo(3));
            Assert.That(actions, Has.Count.EqualTo(1));
            Assert.That(actions[0].Name, Is.EqualTo("order.assign"));
        });
    }

    [Test]
    public void Find_is_case_insensitive_and_returns_null_for_unknown()
    {
        var registry = BuildRegistry();

        Assert.Multiple(() =>
        {
            Assert.That(registry.Find("ORDER.COUNT")?.Name, Is.EqualTo("order.count"));
            Assert.That(registry.Find("bilinmeyen.yetenek"), Is.Null);
        });
    }
}

[TestFixture]
public sealed class AiTaskTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private static AiTask NewTask() => AiTask.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), "kaç sipariş var?");

    [Test]
    public void Answer_without_action_completes_the_task()
    {
        var task = NewTask();

        task.SetAnswer("12 aktif sipariş var.", "gpt-4o-mini", 100, 50);

        Assert.Multiple(() =>
        {
            Assert.That(task.Status, Is.EqualTo(AiTaskStatus.Answered));
            Assert.That(task.ProposedAction, Is.Null);
        });
    }

    [Test]
    public void Proposed_action_puts_the_task_in_approval_state()
    {
        var task = NewTask();

        task.SetAnswer("Atama önerdim.", "gpt-4o-mini", 100, 50,
            "order.assign", """{"orderIds":[],"driverId":"x"}""", "3 sipariş atanacak");

        Assert.Multiple(() =>
        {
            Assert.That(task.Status, Is.EqualTo(AiTaskStatus.AwaitingApproval),
                "Model kendi başına uygulayamaz; onay beklemeli.");
            Assert.That(task.ActionSummary, Is.EqualTo("3 sipariş atanacak"));
        });
    }

    [Test]
    public void Apply_requires_approval_state_and_is_single_use()
    {
        var task = NewTask();
        task.SetAnswer("…", "m", 1, 1, "order.assign", "{}", "özet");
        var approver = Guid.CreateVersion7();

        Assert.Multiple(() =>
        {
            Assert.That(task.Apply(approver, Now, "{}"), Is.True);
            Assert.That(task.Status, Is.EqualTo(AiTaskStatus.Applied));
            Assert.That(task.ApprovedByUserId, Is.EqualTo(approver));
            Assert.That(task.Apply(approver, Now, "{}"), Is.False,
                "Aynı aksiyon iki kez uygulanamaz.");
        });
    }

    [Test]
    public void Answered_task_cannot_be_applied()
    {
        var task = NewTask();
        task.SetAnswer("Sadece bilgi.", "m", 1, 1);

        Assert.That(task.Apply(Guid.CreateVersion7(), Now, "{}"), Is.False,
            "Aksiyon önerilmemiş tur uygulanamaz.");
    }

    [Test]
    public void Rejected_action_cannot_be_applied_afterwards()
    {
        var task = NewTask();
        task.SetAnswer("…", "m", 1, 1, "order.cancel", "{}", "özet");
        var user = Guid.CreateVersion7();

        Assert.Multiple(() =>
        {
            Assert.That(task.Reject(user, Now), Is.True);
            Assert.That(task.Status, Is.EqualTo(AiTaskStatus.Rejected));
            Assert.That(task.Apply(user, Now, "{}"), Is.False);
        });
    }

    [Test]
    public void Steps_record_denied_capabilities_for_audit()
    {
        var step = AiTaskStep.Create(
            Guid.CreateVersion7(), 1, AiStepKind.Denied, "finance.summary",
            message: "İzin yok: ledger:view:report");

        Assert.Multiple(() =>
        {
            Assert.That(step.Kind, Is.EqualTo(AiStepKind.Denied));
            Assert.That(step.Message, Does.Contain("ledger:view:report"));
        });
    }

    [Test]
    public void Session_titles_itself_from_the_first_prompt()
    {
        var session = AiSession.Create(Guid.CreateVersion7());
        Assert.That(session.Title, Is.EqualTo("Yeni sohbet"));

        session.Rename("Bugün kaç sipariş var?");
        Assert.That(session.Title, Is.EqualTo("Bugün kaç sipariş var?"));
    }
}
