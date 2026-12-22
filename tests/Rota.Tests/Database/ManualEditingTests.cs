using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Application.Features.LoadPlans;
using Rota.Domain.Entities;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Database;

/// <summary>Elle düzenleme: rampaya indirme ve geri alma, sabitlenenlerin çevresinde yeniden planlama, geri al.</summary>
[TestFixture]
public sealed class ManualEditingTests : DatabaseTestBase
{
    private static readonly Dimensions3D Bay = new(13_600, 2_450, 2_700);
    private static readonly Dimensions3D Pallet = new(1_200, 800, 1_000);

    /// <summary>Burundan kapıya dizili dört palet.</summary>
    private async Task<(Guid PlanId, List<Guid> ItemIds)> SeedPlanAsync()
    {
        await using var db = NewContext();

        var plan = LoadPlan.Create("Elle", Guid.NewGuid(), Bay, 24_000, LoadPlanSource.Manual, null);
        db.LoadPlans.Add(plan);
        await db.SaveChangesAsync();

        var items = Enumerable.Range(0, 4)
            .Select(n => LoadPlanItem.Create(plan.Id, $"Palet {n + 1}", new Position3D(n * 1_200, 0, 0), Pallet, 300, n))
            .ToArray();
        db.LoadPlanItems.AddRange(items);
        await db.SaveChangesAsync();

        return (plan.Id, items.Select(i => i.Id).ToList());
    }

    private static void AssertNoOverlap(LoadPlanDetailDto detail)
    {
        var inBay = detail.Items.Where(i => !i.IsOnRamp).ToList();
        foreach (var a in inBay)
        foreach (var b in inBay.Where(b => b.Id != a.Id))
        {
            var separated = a.X + a.LengthMm <= b.X || b.X + b.LengthMm <= a.X
                || a.Y + a.WidthMm <= b.Y || b.Y + b.WidthMm <= a.Y
                || a.Z + a.HeightMm <= b.Z || b.Z + b.HeightMm <= a.Z;
            Assert.That(separated, Is.True, $"{a.Label} ile {b.Label} çakışıyor");
        }
    }

    [Test]
    public async Task Ramp_takes_an_item_out_and_loading_it_back_finds_a_free_spot()
    {
        var (planId, ids) = await SeedPlanAsync();

        LoadPlanEditResult? ramped;
        await using (var db = NewContext())
            ramped = await new MoveItemsToRampHandler(db).Handle(new MoveItemsToRampCommand(planId, [ids[1]]), default);

        Assert.That(ramped!.Success, Is.True);
        var onRamp = ramped.Plan!.Items.Single(i => i.Id == ids[1]);
        Assert.Multiple(() =>
        {
            Assert.That(onRamp.IsOnRamp, Is.True);
            Assert.That(onRamp.PackingSequence, Is.EqualTo(3), "rampadaki kalem sıranın sonuna düşer");
            Assert.That(ramped.Plan.Plan.TotalWeightKg, Is.EqualTo(900), "rampadaki ağırlık sayılmaz");
            Assert.That(ramped.Plan.Steps.Sum(s => s.Count), Is.EqualTo(3));
        });

        LoadPlanEditResult? loaded;
        await using (var db = NewContext())
            loaded = await new LoadItemsFromRampHandler(db, new ExtremePointBinPackingEngine())
                .Handle(new LoadItemsFromRampCommand(planId, [ids[1]]), default);

        Assert.That(loaded!.Success, Is.True, string.Join("; ", loaded.Errors));
        Assert.Multiple(() =>
        {
            Assert.That(loaded.Plan!.Items.Single(i => i.Id == ids[1]).IsOnRamp, Is.False);
            Assert.That(loaded.Plan.Plan.TotalWeightKg, Is.EqualTo(1_200));
        });
        AssertNoOverlap(loaded.Plan!);
    }

    [Test]
    public async Task Replan_keeps_pinned_items_where_they_are()
    {
        var (planId, ids) = await SeedPlanAsync();

        // İkinci palet elle kasanın ortasına taşınır: kendiliğinden sabitlenir.
        await using (var db = NewContext())
        {
            var moved = await new UpdateItemPlacementHandler(db).Handle(
                new UpdateItemPlacementCommand(planId, ids[1], 6_000, 0, 0, 1_200, 800, 1_000), default);
            Assert.That(moved!.Success, Is.True, string.Join("; ", moved.Errors));
            Assert.That(moved.Plan!.Items.Single(i => i.Id == ids[1]).IsPinned, Is.True);
        }

        LoadPlanEditResult? replanned;
        await using (var db = NewContext())
            replanned = await new ReplanAroundPinnedHandler(db, new ExtremePointBinPackingEngine())
                .Handle(new ReplanAroundPinnedCommand(planId), default);

        Assert.That(replanned!.Success, Is.True, string.Join("; ", replanned.Errors));
        var pinned = replanned.Plan!.Items.Single(i => i.Id == ids[1]);
        Assert.Multiple(() =>
        {
            Assert.That((pinned.X, pinned.Y, pinned.Z), Is.EqualTo((6_000, 0, 0)));
            Assert.That(replanned.Plan.Items.Count(i => i.IsOnRamp), Is.Zero);
            Assert.That(replanned.Plan.Items.Select(i => i.PackingSequence).Order(), Is.EqualTo(new[] { 0, 1, 2, 3 }));
        });
        AssertNoOverlap(replanned.Plan!);
    }

    [Test]
    public async Task Replan_keeps_what_stands_under_a_pinned_item_and_orders_loading_bottom_up()
    {
        var (planId, ids) = await SeedPlanAsync();

        // Dördüncü palet ikincinin üstüne konur: yalnız üstteki sabittir ama alttaki de oynayamaz.
        await using (var db = NewContext())
        {
            var first = await new UpdateItemPlacementHandler(db).Handle(
                new UpdateItemPlacementCommand(planId, ids[1], 6_000, 0, 0, 1_200, 800, 1_000), default);
            Assert.That(first!.Success, Is.True, string.Join("; ", first.Errors));
        }
        await using (var db = NewContext())
        {
            var second = await new UpdateItemPlacementHandler(db).Handle(
                new UpdateItemPlacementCommand(planId, ids[3], 6_000, 0, 1_000, 1_200, 800, 1_000), default);
            Assert.That(second!.Success, Is.True, string.Join("; ", second.Errors));
        }
        await using (var db = NewContext())
            await new SetItemsPinnedHandler(db).Handle(new SetItemsPinnedCommand(planId, [ids[1]], false), default);

        LoadPlanEditResult? replanned;
        await using (var db = NewContext())
            replanned = await new ReplanAroundPinnedHandler(db, new ExtremePointBinPackingEngine())
                .Handle(new ReplanAroundPinnedCommand(planId), default);

        Assert.That(replanned!.Success, Is.True, string.Join("; ", replanned.Errors));
        var below = replanned.Plan!.Items.Single(i => i.Id == ids[1]);
        var top = replanned.Plan.Items.Single(i => i.Id == ids[3]);
        Assert.Multiple(() =>
        {
            Assert.That((below.X, below.Z), Is.EqualTo((6_000, 0)));
            Assert.That((top.X, top.Z), Is.EqualTo((6_000, 1_000)));
            Assert.That(below.PackingSequence, Is.LessThan(top.PackingSequence));
            Assert.That(replanned.Plan.Items.Where(i => i.X < 6_000).All(i => i.PackingSequence < below.PackingSequence),
                Is.True, "burundakiler kapıdaki sabit kutudan önce yüklenir");
        });
        AssertNoOverlap(replanned.Plan);
    }

    [Test]
    public async Task Restore_brings_back_an_earlier_layout_and_rejects_an_overlapping_one()
    {
        var (planId, ids) = await SeedPlanAsync();

        IReadOnlyList<ItemLayout> snapshot;
        await using (var db = NewContext())
        {
            var before = await new MoveItemsToRampHandler(db).Handle(new MoveItemsToRampCommand(planId, [ids[0]]), default);
            Assert.That(before!.Success, Is.True);
        }

        // Rampadan önceki hâl: dört palet de kasada.
        snapshot = Enumerable.Range(0, 4)
            .Select(n => new ItemLayout(ids[n], n * 1_200, 0, 0, 1_200, 800, 1_000, false, false, n))
            .ToList();

        LoadPlanEditResult? restored;
        await using (var db = NewContext())
            restored = await new RestoreLayoutHandler(db).Handle(new RestoreLayoutCommand(planId, snapshot), default);

        Assert.That(restored!.Success, Is.True, string.Join("; ", restored.Errors));
        Assert.Multiple(() =>
        {
            Assert.That(restored.Plan!.Items.Count(i => i.IsOnRamp), Is.Zero);
            Assert.That(restored.Plan.Items.Single(i => i.Id == ids[0]).PackingSequence, Is.Zero);
        });

        LoadPlanEditResult? rejected;
        await using (var db = NewContext())
            rejected = await new RestoreLayoutHandler(db).Handle(new RestoreLayoutCommand(planId,
                [new ItemLayout(ids[3], 0, 0, 0, 1_200, 800, 1_000, false, false, 3)]), default);

        Assert.That(rejected!.Success, Is.False, "ilk paletin üstüne bindiren yerleşim reddedilir");
    }
}
