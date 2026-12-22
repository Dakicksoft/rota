using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Application.Features.LoadPlans;

// ── Elle düzenleme: sabitleme, rampa, sabitlerin çevresinde yeniden planlama, geri alma ──────

/// <summary>Elle düzenleme sonucu. Başarısızsa plan değişmemiştir.</summary>
public sealed record LoadPlanEditResult(
    bool Success, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, LoadPlanDetailDto? Plan)
{
    internal static LoadPlanEditResult Fail(string error) => new(false, [error], [], null);
}

/// <summary>Kalemleri sabitler ya da sabitlemesini kaldırır.</summary>
public sealed record SetItemsPinnedCommand(Guid PlanId, IReadOnlyList<Guid> ItemIds, bool Pinned)
    : IRequest<LoadPlanEditResult?>, IRequiresValidation;

/// <summary>Kalemleri kasadan çıkarıp rampaya indirir.</summary>
public sealed record MoveItemsToRampCommand(Guid PlanId, IReadOnlyList<Guid> ItemIds)
    : IRequest<LoadPlanEditResult?>, IRequiresValidation, IChangesLoading;

/// <summary>Rampadaki kalemleri kasaya geri alır; motor yerleşik yükün arasında yer arar.</summary>
public sealed record LoadItemsFromRampCommand(Guid PlanId, IReadOnlyList<Guid> ItemIds)
    : IRequest<LoadPlanEditResult?>, IRequiresValidation, IChangesLoading;

/// <summary>
/// "Otomatiğe dön": sabitlenmiş kalemlere dokunmadan kasadaki diğer kalemleri yeniden yerleştirir.
/// Sığmayan kalem rampaya iner. Rampadaki kalemler rampada kalır.
/// </summary>
public sealed record ReplanAroundPinnedCommand(Guid PlanId) : IRequest<LoadPlanEditResult?>, IChangesLoading;

/// <summary>Bir kalemin tam yerleşim durumu — geri alma için anlık görüntü.</summary>
public sealed record ItemLayout(
    Guid ItemId, int X, int Y, int Z, int LengthMm, int WidthMm, int HeightMm,
    bool IsOnRamp, bool IsPinned, int PackingSequence);

/// <summary>Önceki bir yerleşimi geri yükler (geri al). Geometri yine sunucuda doğrulanır.</summary>
public sealed record RestoreLayoutCommand(Guid PlanId, IReadOnlyList<ItemLayout> Items)
    : IRequest<LoadPlanEditResult?>, IRequiresValidation, IChangesLoading;

public sealed class SetItemsPinnedValidator : AbstractValidator<SetItemsPinnedCommand>
{
    public SetItemsPinnedValidator() => RuleFor(x => x.ItemIds).NotEmpty().Must(i => i.Count <= 2_000);
}

public sealed class MoveItemsToRampValidator : AbstractValidator<MoveItemsToRampCommand>
{
    public MoveItemsToRampValidator() => RuleFor(x => x.ItemIds).NotEmpty().Must(i => i.Count <= 2_000);
}

public sealed class LoadItemsFromRampValidator : AbstractValidator<LoadItemsFromRampCommand>
{
    // Geri alma her kalem için motoru bir kez çalıştırır; sınır kaynak korumasıdır.
    public LoadItemsFromRampValidator() => RuleFor(x => x.ItemIds).NotEmpty().Must(i => i.Count <= 200)
        .WithMessage("Tek seferde en fazla 200 kalem geri alınabilir.");
}

public sealed class RestoreLayoutValidator : AbstractValidator<RestoreLayoutCommand>
{
    public RestoreLayoutValidator() => RuleFor(x => x.Items).NotEmpty().Must(i => i.Count <= 2_000);
}

/// <summary>Elle düzenleme komutlarının ortak adımları.</summary>
internal static class LoadPlanEditing
{
    public static async Task<(LoadPlan Plan, List<LoadPlanItem> Items, Vehicle? Vehicle)?> LoadAsync(
        IApplicationDbContext db, Guid planId, CancellationToken cancellationToken)
    {
        var plan = await db.LoadPlans.FirstOrDefaultAsync(p => p.Id == planId, cancellationToken);
        if (plan is null) return null;

        var items = await db.LoadPlanItems
            .Where(i => i.LoadPlanId == planId)
            .OrderBy(i => i.PackingSequence)
            .ToListAsync(cancellationToken);

        var vehicle = await db.Vehicles.AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == plan.VehicleId, cancellationToken);

        return (plan, items, vehicle);
    }

    public static CargoBaySpec SpecOf(LoadPlan plan, Vehicle? vehicle) => new()
    {
        Bay = plan.Bay,
        MaxPayloadKg = plan.MaxPayloadKg,
        // Sınırlar ve geometri plandan (planlama anındaki değer): ekrandaki aks tablosu da onlara bakar.
        MaxFrontAxleLoadKg = plan.MaxFrontAxleLoadKg ?? vehicle?.MaxFrontAxleLoadKg,
        MaxRearAxleLoadKg = plan.MaxRearAxleLoadKg ?? vehicle?.MaxRearAxleLoadKg,
        Axles = plan.AxleProfile,
        DoorWidthMm = vehicle?.DoorWidthMm,
        DoorHeightMm = vehicle?.DoorHeightMm,
    };

    /// <summary>Kalemi motor girdisine çevirir; kimlik aynı kalır ki sonuç geri eşlensin.</summary>
    public static CargoItemInput ToInput(LoadPlanItem i) => new()
    {
        Id = i.Id,
        ParcelId = i.ParcelId,
        OrderId = i.OrderId,
        Label = i.Label,
        Sku = i.Sku,
        Dimensions = i.Dimensions,
        WeightKg = i.WeightKg,
        Quantity = 1,
        StackingRule = i.StackingRule,
        AllowedRotations = i.AllowedRotations,
        MaxStackWeightOnTopKg = i.MaxStackWeightOnTopKg,
        DeliverySequence = i.DeliverySequence,
    };

    /// <summary>
    /// Yükleme sırasını boşluksuz yeniden numaralar: kasadakiler mevcut sırasıyla 0'dan, rampadakiler
    /// arkalarından. Yükleme adımları ve sürücü ekranı kasadaki sıranın kesintisiz olmasına dayanır.
    /// </summary>
    public static void Renumber(List<LoadPlanItem> items)
    {
        var ordered = items.OrderBy(i => i.IsOnRamp).ThenBy(i => i.PackingSequence).ToList();
        for (var n = 0; n < ordered.Count; n++) ordered[n].SetPackingSequence(n);
        items.Sort((a, b) => a.PackingSequence.CompareTo(b.PackingSequence));
    }

    /// <summary>Kasadaki kalemlere göre doluluk, aks ve ağırlık merkezini yeniden yazar.</summary>
    public static void Recalculate(LoadPlan plan, IReadOnlyList<LoadPlanItem> items, CargoBaySpec spec)
    {
        var placed = items.Where(i => !i.IsOnRamp).Select(LoadPlanMapper.ToPlaced).ToList();
        var totalWeightKg = placed.Sum(p => p.WeightKg);
        var (volumePct, weightPct) = PlacementRules.ComputeUtilization(spec, placed, totalWeightKg);
        var (frontKg, rearKg, axleOk) = PlacementRules.ComputeAxleBalance(spec, placed);
        var centre = PlacementRules.ComputeCentreOfGravity(spec, placed, totalWeightKg);

        plan.SetResult(
            volumePct, weightPct, Math.Round(totalWeightKg, 1), axleOk, frontKg, rearKg,
            plan.UnplacedCount, plan.UnplacedItems);
        plan.SetCentreOfGravity(
            centre?.XMm, centre?.YMm, centre?.ZMm,
            centre?.LateralOffsetPercent, centre?.LongitudinalPositionPercent);
    }

    /// <summary>Kaydeder; araya başka bir kullanıcının değişikliği girdiyse hata döner.</summary>
    public static async Task<LoadPlanEditResult> SaveAsync(
        IApplicationDbContext db, LoadPlan plan, List<LoadPlanItem> items, CargoBaySpec spec,
        IReadOnlyList<string> warnings, CancellationToken cancellationToken)
    {
        Renumber(items);
        Recalculate(plan, items, spec);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return LoadPlanEditResult.Fail(
                "Plan az önce başka bir kullanıcı tarafından değiştirildi — görünüm tazelendi, lütfen tekrar deneyin.");
        }

        return new(true, [], warnings, LoadPlanMapper.ToDetail(plan, items));
    }

    /// <summary>a doğrudan b'nin altında mı (b, a'nın tepesine oturuyor)?</summary>
    private static bool Supports(LoadPlanItem a, LoadPlanItem b) =>
        a.PositionZ + a.HeightMm == b.PositionZ
        && a.PositionX < b.PositionX + b.LengthMm && b.PositionX < a.PositionX + a.LengthMm
        && a.PositionY < b.PositionY + b.WidthMm && b.PositionY < a.PositionY + a.WidthMm;

    /// <summary>
    /// Yeniden planlamada yerinden oynamayacak kalemler: sabitlenenler, fiilen yüklenmiş olanlar ve
    /// bunların altında duran her şey — altındaki çekilirse sabit kutu havada kalırdı.
    /// </summary>
    public static HashSet<Guid> Immovable(IReadOnlyList<LoadPlanItem> items)
    {
        var inBay = items.Where(i => !i.IsOnRamp).ToList();
        var pending = new Queue<LoadPlanItem>(inBay.Where(i => i.IsPinned || i.IsLoaded));
        var immovable = pending.Select(i => i.Id).ToHashSet();

        while (pending.TryDequeue(out var top))
            foreach (var below in inBay.Where(i => Supports(i, top)))
                if (immovable.Add(below.Id)) pending.Enqueue(below);

        return immovable;
    }

    /// <summary>
    /// Kasadakilere uygulanabilir bir yükleme sırası verir: fiilen yüklenmiş olanlar önce, sonra
    /// burundan kapıya; hiçbir kutu altındakinden önce gelmez.
    /// </summary>
    public static void Resequence(IReadOnlyList<LoadPlanItem> items)
    {
        var remaining = items.Where(i => !i.IsOnRamp)
            .OrderByDescending(i => i.IsLoaded)
            .ThenBy(i => i.IsLoaded ? i.PackingSequence : 0)
            .ThenBy(i => i.PositionX).ThenBy(i => i.PositionZ).ThenBy(i => i.PositionY)
            .ToList();

        var sequence = 0;
        while (remaining.Count > 0)
        {
            var next = remaining.First(i => !remaining.Any(o => Supports(o, i)));
            remaining.Remove(next);
            next.SetPackingSequence(sequence++);
        }

        // Rampadakiler kasadakilerle çakışmasın; kesin numarayı Renumber verir.
        foreach (var item in items.Where(i => i.IsOnRamp)) item.SetPackingSequence(sequence++);
    }

    public static List<LoadPlanItem>? Targets(List<LoadPlanItem> items, IReadOnlyList<Guid> ids)
    {
        var wanted = ids.ToHashSet();
        var targets = items.Where(i => wanted.Contains(i.Id)).ToList();
        // Başka plana ait kimlik varsa hiçbirine dokunulmaz.
        return targets.Count == wanted.Count ? targets : null;
    }
}

internal sealed class SetItemsPinnedHandler(IApplicationDbContext db)
    : IRequestHandler<SetItemsPinnedCommand, LoadPlanEditResult?>
{
    public async ValueTask<LoadPlanEditResult?> Handle(SetItemsPinnedCommand request, CancellationToken cancellationToken)
    {
        if (await LoadPlanEditing.LoadAsync(db, request.PlanId, cancellationToken) is not var (plan, items, vehicle))
            return null;
        if (LoadPlanEditing.Targets(items, request.ItemIds) is not { } targets) return null;

        foreach (var item in targets) item.SetPinned(request.Pinned);

        return await LoadPlanEditing.SaveAsync(
            db, plan, items, LoadPlanEditing.SpecOf(plan, vehicle), [], cancellationToken);
    }
}

internal sealed class MoveItemsToRampHandler(IApplicationDbContext db)
    : IRequestHandler<MoveItemsToRampCommand, LoadPlanEditResult?>
{
    public async ValueTask<LoadPlanEditResult?> Handle(MoveItemsToRampCommand request, CancellationToken cancellationToken)
    {
        if (await LoadPlanEditing.LoadAsync(db, request.PlanId, cancellationToken) is not var (plan, items, vehicle))
            return null;
        if (LoadPlanEditing.Targets(items, request.ItemIds) is not { } targets) return null;

        foreach (var item in targets) item.MoveToRamp();

        // Altındaki kutu çekilince havada kalan yük olabilir: engellenmez (kullanıcı sırayla
        // boşaltıyor olabilir) ama söylenir.
        var placed = items.Where(i => !i.IsOnRamp).Select(LoadPlanMapper.ToPlaced).ToList();
        var floating = placed.Count(p =>
            !PlacementRules.HasSupport(p.Position, p.OrientedDimensions,
                placed.Where(o => o.CargoItemId != p.CargoItemId).ToList(), plan.PackingOptions.MinSupportRatio));

        IReadOnlyList<string> warnings = floating > 0
            ? [$"{floating} kalem artık yeterince desteklenmiyor — onları da rampaya indirin ya da yeniden planlayın."]
            : [];

        return await LoadPlanEditing.SaveAsync(
            db, plan, items, LoadPlanEditing.SpecOf(plan, vehicle), warnings, cancellationToken);
    }
}

internal sealed class LoadItemsFromRampHandler(IApplicationDbContext db, IBinPackingEngine engine)
    : IRequestHandler<LoadItemsFromRampCommand, LoadPlanEditResult?>
{
    public async ValueTask<LoadPlanEditResult?> Handle(LoadItemsFromRampCommand request, CancellationToken cancellationToken)
    {
        if (await LoadPlanEditing.LoadAsync(db, request.PlanId, cancellationToken) is not var (plan, items, vehicle))
            return null;
        if (LoadPlanEditing.Targets(items, request.ItemIds) is not { } targets) return null;

        var spec = LoadPlanEditing.SpecOf(plan, vehicle);
        var notFitting = new List<string>();
        var rampTargets = targets.Where(t => t.IsOnRamp).ToList();
        if (rampTargets.Count == 0) return LoadPlanEditResult.Fail("Seçilen kalemler zaten kasada.");

        foreach (var item in rampTargets)
        {
            // Kasadaki her şey sabit kabul edilir: geri alınan parça yalnız boşluklara girer.
            var fixedItems = items.Where(i => !i.IsOnRamp).Select(LoadPlanMapper.ToPlaced).ToList();
            var result = await engine.PackAsync(
                new BinPackingRequest(spec, [LoadPlanEditing.ToInput(item)],
                    Options: plan.PackingOptions, Fixed: fixedItems),
                cancellationToken);

            var spot = result.PlacedItems.FirstOrDefault(p => p.CargoItemId == item.Id);
            if (spot is null)
            {
                notFitting.Add(item.Label);
                continue;
            }

            item.LoadFromRamp(spot.Position, spot.OrientedDimensions);
        }

        if (notFitting.Count == rampTargets.Count)
            return LoadPlanEditResult.Fail(rampTargets.Count == 1
                ? "Kasada bu kalem için uygun boşluk yok."
                : "Kasada bu kalemler için uygun boşluk yok.");

        IReadOnlyList<string> warnings = notFitting.Count > 0
            ? [$"{notFitting.Count} kalem için kasada yer bulunamadı, rampada kaldı."]
            : [];

        // Boşluk burunda olabilir: geri alınan kalem sıranın sonuna değil, yerinin gerektirdiği yere girer.
        LoadPlanEditing.Resequence(items);
        return await LoadPlanEditing.SaveAsync(db, plan, items, spec, warnings, cancellationToken);
    }
}

internal sealed class ReplanAroundPinnedHandler(IApplicationDbContext db, IBinPackingEngine engine)
    : IRequestHandler<ReplanAroundPinnedCommand, LoadPlanEditResult?>
{
    public async ValueTask<LoadPlanEditResult?> Handle(ReplanAroundPinnedCommand request, CancellationToken cancellationToken)
    {
        if (await LoadPlanEditing.LoadAsync(db, request.PlanId, cancellationToken) is not var (plan, items, vehicle))
            return null;

        var spec = LoadPlanEditing.SpecOf(plan, vehicle);
        var immovable = LoadPlanEditing.Immovable(items);
        var pinned = items.Where(i => immovable.Contains(i.Id)).ToList();
        var free = items.Where(i => !i.IsOnRamp && !immovable.Contains(i.Id)).ToList();
        if (free.Count == 0) return LoadPlanEditResult.Fail("Yeniden yerleştirilecek sabitlenmemiş kalem yok.");

        var result = await engine.PackAsync(
            new BinPackingRequest(spec, free.Select(LoadPlanEditing.ToInput).ToList(),
                Options: plan.PackingOptions, Fixed: pinned.Select(LoadPlanMapper.ToPlaced).ToList()),
            cancellationToken);

        var byId = result.PlacedItems.ToDictionary(p => p.CargoItemId);
        foreach (var item in free)
        {
            if (byId.TryGetValue(item.Id, out var spot))
            {
                item.Reposition(spot.Position, spot.OrientedDimensions);
                item.SetPackingSequence(spot.PackingSequence);
            }
            else
            {
                item.MoveToRamp();
            }
        }

        // Motor sabitleri listenin başına yazar; kapıdaki sabit bir kutu önce yüklenemez. Sabit
        // yoksa motorun kendi sırası (durak ve sıra bilgisiyle) korunur.
        if (pinned.Count > 0) LoadPlanEditing.Resequence(items);

        var ramped = free.Count(i => i.IsOnRamp);
        IReadOnlyList<string> warnings = ramped > 0
            ? [$"{ramped} kalem sabitlenenlerin çevresine sığmadı ve rampaya indi."]
            : [];

        return await LoadPlanEditing.SaveAsync(db, plan, items, spec, warnings, cancellationToken);
    }
}

internal sealed class RestoreLayoutHandler(IApplicationDbContext db)
    : IRequestHandler<RestoreLayoutCommand, LoadPlanEditResult?>
{
    public async ValueTask<LoadPlanEditResult?> Handle(RestoreLayoutCommand request, CancellationToken cancellationToken)
    {
        if (await LoadPlanEditing.LoadAsync(db, request.PlanId, cancellationToken) is not var (plan, items, vehicle))
            return null;

        var byId = items.ToDictionary(i => i.Id);
        if (request.Items.Any(l => !byId.ContainsKey(l.ItemId))) return null;

        // Önce doğrula, sonra uygula: geçersiz bir anlık görüntü planı yarım bırakmamalı.
        var layout = items.ToDictionary(i => i.Id, i => new ItemLayout(
            i.Id, i.PositionX, i.PositionY, i.PositionZ, i.LengthMm, i.WidthMm, i.HeightMm,
            i.IsOnRamp, i.IsPinned, i.PackingSequence));
        foreach (var l in request.Items) layout[l.ItemId] = l;

        foreach (var l in request.Items)
        {
            var item = byId[l.ItemId];
            int[] before = [item.LengthMm, item.WidthMm, item.HeightMm];
            int[] after = [l.LengthMm, l.WidthMm, l.HeightMm];
            Array.Sort(before);
            Array.Sort(after);
            if (!before.SequenceEqual(after) || l.X < 0 || l.Y < 0 || l.Z < 0)
                return LoadPlanEditResult.Fail("Geri alınacak yerleşim bu planla uyuşmuyor.");
        }

        var inBay = layout.Values.Where(l => !l.IsOnRamp)
            .Select(l => (Position: new Position3D(l.X, l.Y, l.Z), Dims: new Dimensions3D(l.LengthMm, l.WidthMm, l.HeightMm), l.ItemId))
            .ToList();
        var asPlaced = inBay.Select(b => LoadPlanMapper.ToPlaced(byId[b.ItemId]) with
        {
            Position = b.Position, OrientedDimensions = b.Dims,
        }).ToList();

        foreach (var b in inBay)
        {
            if (!PlacementRules.FitsWithinBay(b.Position, b.Dims, plan.Bay)
                || PlacementRules.Overlaps(b.Position, b.Dims, asPlaced.Where(p => p.CargoItemId != b.ItemId).ToList(), 0))
                return LoadPlanEditResult.Fail("Geri alınacak yerleşim artık geçerli değil (çakışma ya da kasa dışı).");
        }

        foreach (var l in request.Items)
        {
            var item = byId[l.ItemId];
            if (l.IsOnRamp)
            {
                item.MoveToRamp();
            }
            else
            {
                item.LoadFromRamp(new Position3D(l.X, l.Y, l.Z), new Dimensions3D(l.LengthMm, l.WidthMm, l.HeightMm));
                item.SetPinned(l.IsPinned);
            }
            item.SetPackingSequence(Math.Max(0, l.PackingSequence));
        }

        return await LoadPlanEditing.SaveAsync(
            db, plan, items, LoadPlanEditing.SpecOf(plan, vehicle), [], cancellationToken);
    }
}
