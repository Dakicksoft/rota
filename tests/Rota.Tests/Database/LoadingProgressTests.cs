using System.Security.Claims;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Application.Features.LoadPlans;
using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Tests.Database;

/// <summary>Rampada yükleme takibi: yüklendi işareti, kim ve ne zaman, sıradaki kalem.</summary>
[TestFixture]
public sealed class LoadingProgressTests : DatabaseTestBase
{
    private static readonly DateTime Now = new(2026, 12, 18, 9, 30, 0, DateTimeKind.Utc);
    private static readonly Guid UserId = Guid.NewGuid();

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => LoadingProgressTests.Now;
    }

    private sealed class Warehouse : ICurrentUserAccessor
    {
        public ClaimsPrincipal? User { get; } =
            new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "Depo Görevlisi")], "test"));

        public Guid? UserId => LoadingProgressTests.UserId;
        public Guid? CompanyId => null;
    }

    private static SetItemsLoadedHandler Handler(Rota.Infrastructure.Persistence.ApplicationDbContext db) =>
        new(db, new FixedClock(), new Warehouse());

    /// <summary>İki palet ve iki koli; isteğe bağlı olarak bir sürücünün seferine bağlı.</summary>
    private async Task<(Guid PlanId, List<Guid> ItemIds)> SeedPlanAsync(Guid? manifestId = null)
    {
        await using var db = NewContext();

        var plan = LoadPlan.Create("Rampa 3", Guid.NewGuid(), new Dimensions3D(13_600, 2_450, 2_700), 24_000,
            manifestId is null ? LoadPlanSource.Manual : LoadPlanSource.Manifest, manifestId);
        db.LoadPlans.Add(plan);
        await db.SaveChangesAsync();

        var items = new[]
        {
            LoadPlanItem.Create(plan.Id, "Palet", new Position3D(0, 0, 0), new Dimensions3D(1_200, 800, 1_000), 300, 0),
            LoadPlanItem.Create(plan.Id, "Palet", new Position3D(0, 800, 0), new Dimensions3D(1_200, 800, 1_000), 300, 1),
            LoadPlanItem.Create(plan.Id, "Koli", new Position3D(1_200, 0, 0), new Dimensions3D(600, 400, 400), 20, 2),
            LoadPlanItem.Create(plan.Id, "Koli", new Position3D(1_200, 400, 0), new Dimensions3D(600, 400, 400), 20, 3),
        };
        db.LoadPlanItems.AddRange(items);
        await db.SaveChangesAsync();

        return (plan.Id, items.Select(i => i.Id).ToList());
    }

    [Test]
    public async Task Marking_records_who_and_when_and_moves_the_next_item()
    {
        var (planId, ids) = await SeedPlanAsync();

        LoadPlanDetailDto? detail;
        await using (var db = NewContext())
            detail = await Handler(db).Handle(new SetItemsLoadedCommand(planId, [ids[0], ids[1]], true), default);

        Assert.That(detail, Is.Not.Null);
        var first = detail!.Items.Single(i => i.Id == ids[0]);
        var progress = LoadingProgress.Of(detail.Items);

        Assert.Multiple(() =>
        {
            Assert.That(first.LoadedAt, Is.EqualTo(Now));
            Assert.That(first.LoadedByName, Is.EqualTo("Depo Görevlisi"));
            Assert.That(progress.LoadedCount, Is.EqualTo(2));
            Assert.That(progress.NextSequence, Is.EqualTo(3));
            Assert.That(progress.NextLabel, Is.EqualTo("Koli"));
        });

        await using (var db = NewContext())
        {
            var stored = db.LoadPlanItems.Single(i => i.Id == ids[0]);
            Assert.That(stored.LoadedByUserId, Is.EqualTo(UserId), "kayıtta da kalır");
        }
    }

    [Test]
    public async Task Clearing_undoes_the_mark_and_marking_twice_keeps_the_first_time()
    {
        var (planId, ids) = await SeedPlanAsync();

        await using (var db = NewContext())
            await Handler(db).Handle(new SetItemsLoadedCommand(planId, [ids[0]], true, "İlk"), default);

        LoadPlanDetailDto? again, cleared;
        await using (var db = NewContext())
            again = await Handler(db).Handle(new SetItemsLoadedCommand(planId, [ids[0]], true, "İkinci"), default);
        await using (var db = NewContext())
            cleared = await Handler(db).Handle(new SetItemsLoadedCommand(planId, [ids[0]], false), default);

        Assert.Multiple(() =>
        {
            Assert.That(again!.Items.Single(i => i.Id == ids[0]).LoadedByName, Is.EqualTo("İlk"));
            Assert.That(cleared!.Items.Single(i => i.Id == ids[0]).LoadedAt, Is.Null);
            Assert.That(LoadingProgress.Of(cleared.Items).NextSequence, Is.EqualTo(1));
        });
    }

    private sealed class RecordingWebhooks : IWebhookPublisher
    {
        public List<(Guid CompanyId, string Event, string Payload)> Sent { get; } = [];

        public Task<WebhookPublishResult> PublishAsync(
            Guid companyId, string eventName, object payload, CancellationToken ct = default)
        {
            Sent.Add((companyId, eventName, System.Text.Json.JsonSerializer.Serialize(payload)));
            return Task.FromResult(WebhookPublishResult.None);
        }

        public Task<WebhookPublishResult> RetryDueAsync(int limit = 100, CancellationToken ct = default) =>
            Task.FromResult(WebhookPublishResult.None);

        public Task<WebhookPublishResult> PingAsync(Guid endpointId, CancellationToken ct = default) =>
            Task.FromResult(WebhookPublishResult.None);
    }

    [Test]
    public async Task Completing_the_load_is_reported_once_and_reopening_is_reported_too()
    {
        Guid manifestId;
        await using (var db = NewContext())
        {
            var manifest = Manifest.Create(null, null);
            db.Manifests.Add(manifest);
            await db.SaveChangesAsync();
            manifestId = manifest.Id;
        }
        var (planId, ids) = await SeedPlanAsync(manifestId);
        var webhooks = new RecordingWebhooks();

        async Task MarkAsync(List<Guid> items, bool loaded)
        {
            await using var db = NewContext();
            await Handler(db).Handle(new SetItemsLoadedCommand(planId, items, loaded), default);
            await new LoadingCompletionTracker(db, new FixedClock(), new Warehouse(), webhooks,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<LoadingCompletionTracker>.Instance)
                .RefreshAsync(planId, default);
        }

        async Task<ManifestLoadingDto> LoadingAsync()
        {
            await using var db = NewContext();
            return (await ManifestLoading.ReadAsync(db, [manifestId], default))[manifestId];
        }

        await MarkAsync(ids[..3], true);
        var partial = await LoadingAsync();
        Assert.That(webhooks.Sent, Is.Empty);

        await MarkAsync(ids[3..], true);
        await MarkAsync(ids[3..], true);
        var complete = await LoadingAsync();
        await MarkAsync(ids[..1], false);
        var reopened = await LoadingAsync();

        Assert.Multiple(() =>
        {
            Assert.That(partial, Is.EqualTo(new ManifestLoadingDto(3, 4, null)));
            Assert.That(complete.CompletedAt, Is.EqualTo(Now));
            Assert.That(reopened, Is.EqualTo(new ManifestLoadingDto(3, 4, null)));
            Assert.That(webhooks.Sent.Select(s => s.Event),
                Is.EqualTo(new[] { WebhookEvents.LoadingCompleted, WebhookEvents.LoadingReopened }));
            Assert.That(webhooks.Sent[0].CompanyId, Is.EqualTo(CompanyId));
            Assert.That(webhooks.Sent[0].Payload, Does.Contain("\"item_count\":4"));
        });
    }

    [Test]
    public async Task An_item_of_another_plan_marks_nothing()
    {
        var (planId, ids) = await SeedPlanAsync();
        var (_, otherIds) = await SeedPlanAsync();

        await using (var db = NewContext())
        {
            var result = await Handler(db).Handle(
                new SetItemsLoadedCommand(planId, [ids[0], otherIds[0]], true), default);
            Assert.That(result, Is.Null);
        }

        await using (var db = NewContext())
            Assert.That(db.LoadPlanItems.Where(i => i.LoadPlanId == planId).All(i => i.LoadedAt == null), Is.True);
    }

    [Test]
    public async Task Driver_sees_steps_of_the_current_manifest_plan()
    {
        Guid driverId, manifestId;
        await using (var db = NewContext())
        {
            var driver = Driver.Create("Sürücü Test");
            db.Drivers.Add(driver);
            await db.SaveChangesAsync();

            var manifest = Manifest.Create(driver.Id, null);
            db.Manifests.Add(manifest);
            await db.SaveChangesAsync();
            (driverId, manifestId) = (driver.Id, manifest.Id);
        }

        var (planId, ids) = await SeedPlanAsync(manifestId);

        await using (var db = NewContext())
            await Handler(db).Handle(new SetItemsLoadedCommand(planId, [ids[0], ids[1]], true), default);

        DriverLoadPlanDto? plan;
        await using (var db = NewContext())
            plan = await new GetDriverLoadPlanHandler(db).Handle(new GetDriverLoadPlanQuery(driverId), default);

        Assert.That(plan, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(plan!.PlanId, Is.EqualTo(planId));
            Assert.That(plan.Steps.Select(s => (s.Label, s.Count, s.IsLoaded)),
                Is.EqualTo(new[] { ("Palet", 2, true), ("Koli", 2, false) }));
            Assert.That(plan.Steps[1].ItemIds, Is.EqualTo(ids.Skip(2)));
            Assert.That(plan.NextSequence, Is.EqualTo(3));
        });
    }
}
