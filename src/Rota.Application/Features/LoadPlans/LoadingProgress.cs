using Rota.Application.Common.Packing;
using Rota.Application.Common.Services;

namespace Rota.Application.Features.LoadPlans;

/// <summary>
/// Kalemleri yüklendi işaretler ya da işareti geri alır. Depo konsolu ve sürücü uygulaması
/// aynı komutu kullanır; zaman sunucudan, kişi oturumdan (ya da sürücü adından) gelir.
/// </summary>
/// <param name="ActorName">İşaretleyenin görünen adı; boşsa oturumdaki kullanıcı adı.</param>
public sealed record SetItemsLoadedCommand(
    Guid PlanId, IReadOnlyList<Guid> ItemIds, bool Loaded, string? ActorName = null)
    : IRequest<LoadPlanDetailDto?>, IRequiresValidation, IChangesLoading;

public sealed class SetItemsLoadedValidator : AbstractValidator<SetItemsLoadedCommand>
{
    public const int MaxItems = 500;

    public SetItemsLoadedValidator()
    {
        RuleFor(x => x.ItemIds).NotEmpty().WithMessage("En az bir kalem seçin.");
        RuleFor(x => x.ItemIds.Count).LessThanOrEqualTo(MaxItems)
            .WithMessage($"Tek seferde en fazla {MaxItems} kalem işaretlenebilir.");
    }
}

internal sealed class SetItemsLoadedHandler(
    IApplicationDbContext db, IDateTime clock, ICurrentUserAccessor currentUser)
    : IRequestHandler<SetItemsLoadedCommand, LoadPlanDetailDto?>
{
    public async ValueTask<LoadPlanDetailDto?> Handle(
        SetItemsLoadedCommand request, CancellationToken cancellationToken)
    {
        var plan = await db.LoadPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.PlanId, cancellationToken);
        if (plan is null) return null;

        var items = await db.LoadPlanItems
            .Where(i => i.LoadPlanId == request.PlanId)
            .OrderBy(i => i.PackingSequence)
            .ToListAsync(cancellationToken);

        // Başka plana ait kimlik varsa hiçbirini işaretleme: yarım uygulanmış bir istek
        // rampadaki listeyi sessizce yanlış bırakır.
        var wanted = request.ItemIds.ToHashSet();
        var targets = items.Where(i => wanted.Contains(i.Id)).ToList();
        if (targets.Count != wanted.Count) return null;
        // Rampadaki kalem kasada değildir, yüklendi işaretlenemez.
        targets.RemoveAll(i => i.IsOnRamp);

        var name = string.IsNullOrWhiteSpace(request.ActorName)
            ? currentUser.User?.Identity?.Name
            : request.ActorName;

        foreach (var item in targets)
        {
            if (request.Loaded) item.MarkLoaded(clock.Now, currentUser.UserId, name);
            else item.ClearLoaded();
        }

        await db.SaveChangesAsync(cancellationToken);
        return LoadPlanMapper.ToDetail(plan, items);
    }
}

/// <summary>Yükleme ilerlemesi: kaç kalem kasada, sıradaki hangisi.</summary>
public sealed record LoadingProgress(int LoadedCount, int TotalCount, int? NextSequence, string? NextLabel)
{
    public static LoadingProgress Of(IReadOnlyList<LoadPlanItemDto> items)
    {
        items = items.Where(i => !i.IsOnRamp).ToList();
        // Sıradaki: yüklenmemiş en küçük sıra numarası — sıra dışı işaretlemede de doğru kalır.
        var next = items.Where(i => i.LoadedAt is null).MinBy(i => i.PackingSequence);
        return new(
            items.Count(i => i.LoadedAt is not null), items.Count,
            next is null ? null : next.PackingSequence + 1, next?.Label);
    }
}

// ── Sürücü uygulaması ────────────────────────────────────────────────────────

/// <summary>Sürücü ekranındaki yükleme adımı; kalem kimlikleri adımı tek dokunuşla işaretlemek için.</summary>
public sealed record DriverLoadingStepDto(
    int Number, string Label, int Count, string Location, int? DeliverySequence,
    int FirstSequence, int LastSequence, IReadOnlyList<Guid> ItemIds, int LoadedCount)
{
    public bool IsLoaded => LoadedCount == Count;
}

public sealed record DriverLoadPlanDto(
    Guid PlanId, string PublicId, string Name, int LoadedCount, int TotalCount,
    int? NextSequence, IReadOnlyList<DriverLoadingStepDto> Steps);

/// <summary>
/// Sürücünün güncel seferine ait en yeni yükleme planı. Sefer seçimi
/// <c>GetDriverManifestQuery</c> ile aynıdır: yoldaki sefer önce, yoksa ilk planlanan.
/// </summary>
public sealed record GetDriverLoadPlanQuery(Guid DriverId) : IRequest<DriverLoadPlanDto?>;

internal sealed class GetDriverLoadPlanHandler(IApplicationDbContext db)
    : IRequestHandler<GetDriverLoadPlanQuery, DriverLoadPlanDto?>
{
    public async ValueTask<DriverLoadPlanDto?> Handle(
        GetDriverLoadPlanQuery request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.AsNoTracking()
            .Where(m => m.DriverId == request.DriverId && (m.Status == "in_progress" || m.Status == "draft"))
            .OrderBy(m => m.Status == "in_progress" ? 0 : 1)
            .ThenBy(m => m.ScheduledDate ?? m.Created)
            .Select(m => new { m.Id, m.VehicleId, m.TrailerId })
            .FirstOrDefaultAsync(cancellationToken);

        if (manifest is null) return null;

        var plan = await db.LoadPlans.AsNoTracking()
            .Where(p => p.Source == LoadPlanSource.Manifest && p.SourceId == manifest.Id)
            .OrderByDescending(p => p.Created)
            .FirstOrDefaultAsync(cancellationToken);

        if (plan is null) return null;

        // Yük araçlara bölündüyse sürücü kendi aracının listesini görür; aracı grupta yoksa ilkini.
        if (plan.SplitGroupId is { } group)
            plan = await db.LoadPlans.AsNoTracking().Where(p => p.SplitGroupId == group)
                .OrderBy(p => p.VehicleId == manifest.VehicleId || p.VehicleId == manifest.TrailerId ? 0 : 1)
                .ThenBy(p => p.SplitIndex)
                .FirstAsync(cancellationToken);

        var items = await db.LoadPlanItems.AsNoTracking()
            .Where(i => i.LoadPlanId == plan.Id && !i.IsOnRamp)
            .OrderBy(i => i.PackingSequence)
            .ToListAsync(cancellationToken);

        return Build(plan, items);
    }

    internal static DriverLoadPlanDto Build(LoadPlan plan, IReadOnlyList<LoadPlanItem> items)
    {
        var bySequence = items.ToDictionary(i => i.PackingSequence + 1);
        var steps = LoadingSteps.Build(plan.Bay, items.Select(LoadPlanMapper.ToPlaced).ToList())
            .Select(s =>
            {
                var stepItems = Enumerable.Range(s.FirstSequence, s.LastSequence - s.FirstSequence + 1)
                    .Select(n => bySequence[n]).ToList();
                return new DriverLoadingStepDto(
                    s.Number, s.Label, s.Count, s.Location, s.DeliverySequence,
                    s.FirstSequence, s.LastSequence, stepItems.Select(i => i.Id).ToList(),
                    stepItems.Count(i => i.IsLoaded));
            })
            .ToList();

        var progress = LoadingProgress.Of(items.Select(LoadPlanMapper.ToDto).ToList());
        return new DriverLoadPlanDto(
            plan.Id, plan.PublicId, plan.Name, progress.LoadedCount, progress.TotalCount,
            progress.NextSequence, steps);
    }
}
