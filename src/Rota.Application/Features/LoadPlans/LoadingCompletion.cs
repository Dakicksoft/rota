using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.LoadPlans;

/// <summary>Kasadaki kalemleri ya da yüklendi işaretlerini değiştiren komutlar.</summary>
public interface IChangesLoading
{
    Guid PlanId { get; }
}

/// <summary>
/// Yüklemenin bitişini izler: kasadaki son kalem de yüklenince planı tamamlandı yazar ve dış
/// sistemlere bildirir; sonradan bir işaret kalkarsa ya da kasaya yeni kalem girerse geri açar.
/// </summary>
public sealed class LoadingCompletionTracker(
    IApplicationDbContext db, IDateTime clock, ICurrentUserAccessor currentUser,
    IWebhookPublisher webhooks, ILogger<LoadingCompletionTracker> logger)
{
    public async Task RefreshAsync(Guid planId, CancellationToken cancellationToken)
    {
        // Durum kaydedilmiş satırlardan okunur: iki kişi son iki kalemi aynı anda işaretlerse
        // ikisi de diğerininkini görmeden hesaplardı ve yükleme hiç tamamlanmazdı.
        var inBay = db.LoadPlanItems.AsNoTracking().Where(i => i.LoadPlanId == planId && !i.IsOnRamp);
        var complete = await inBay.AnyAsync(cancellationToken)
                       && !await inBay.AnyAsync(i => i.LoadedAt == null, cancellationToken);

        // Koşullu tek güncelleme: aynı geçişi yalnız bir istek yapar, olay bir kez yayınlanır.
        // Sürüm belirtecine dokunmaz; açık bir kutu taşıması bu yüzden çakışma almaz.
        DateTime? at = complete ? clock.Now : null;
        var changed = await db.LoadPlans
            .Where(p => p.Id == planId && (p.LoadingCompletedAt == null) == complete)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.LoadingCompletedAt, at), cancellationToken);

        if (changed > 0) await PublishAsync(planId, complete, cancellationToken);
    }

    private async Task PublishAsync(Guid planId, bool complete, CancellationToken cancellationToken)
    {
        var plan = await db.LoadPlans.AsNoTracking().FirstAsync(p => p.Id == planId, cancellationToken);
        var items = await db.LoadPlanItems.AsNoTracking()
            .Where(i => i.LoadPlanId == planId && !i.IsOnRamp)
            .Select(i => new { i.OrderId, i.LoadedAt, i.PalletNumber }).ToListAsync(cancellationToken);

        // Dolu palette siparişler paletin içindedir; kutu satırı karışık palette boş kalır.
        var loadedPallets = items.Select(i => i.PalletNumber).ToHashSet();
        var orderIds = items.Select(i => i.OrderId)
            .Concat((plan.Pallets ?? []).Where(p => loadedPallets.Contains(p.Number))
                .SelectMany(p => p.Items.Select(i => i.OrderId)))
            .OfType<Guid>().Distinct().ToList();
        var orders = await db.Orders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
            .Select(o => o.PublicId).ToListAsync(cancellationToken);
        var plate = await db.Vehicles.AsNoTracking().Where(v => v.Id == plan.VehicleId)
            .Select(v => v.PlateNumber).FirstOrDefaultAsync(cancellationToken);
        var manifest = plan.Source == LoadPlanSource.Manifest
            ? await db.Manifests.AsNoTracking().Where(m => m.Id == plan.SourceId)
                .Select(m => m.PublicId).FirstOrDefaultAsync(cancellationToken)
            : null;

        try
        {
            await webhooks.PublishAsync(plan.CompanyId,
                complete ? WebhookEvents.LoadingCompleted : WebhookEvents.LoadingReopened, new
                {
                    load_plan_id = plan.PublicId,
                    name = plan.Name,
                    manifest,
                    orders,
                    vehicle_plate = plate,
                    work_order = plan.WorkOrder?.Reference,
                    container_number = plan.WorkOrder?.ContainerNumber,
                    seal_number = plan.WorkOrder?.SealNumber,
                    vehicle_index = plan.SplitIndex ?? 1,
                    vehicle_count = plan.SplitCount ?? 1,
                    item_count = items.Count,
                    left_behind_count = plan.UnplacedCount,
                    total_weight_kg = plan.TotalWeightKg,
                    started_at = items.Min(i => i.LoadedAt),
                    completed_at = plan.LoadingCompletedAt,
                    by = currentUser.User?.Identity?.Name,
                }, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Yayın hatası rampadaki işareti düşürmez.
            logger.LogWarning(ex, "Yükleme olayı yayınlanamadı ({Plan})", plan.PublicId);
        }
    }
}

/// <summary>Yüklemeyi etkileyen her komuttan sonra bitişi yeniden hesaplar.</summary>
public sealed class LoadingCompletionBehaviour<TMessage, TResponse>(LoadingCompletionTracker tracker)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage, IChangesLoading
{
    public async ValueTask<TResponse> Handle(
        TMessage message, MessageHandlerDelegate<TMessage, TResponse> next, CancellationToken cancellationToken)
    {
        var response = await next(message, cancellationToken);
        // Yanıt null ise plan bulunamamış ya da kimlikler geçersizdir; hiçbir şey değişmedi.
        if (response is not null) await tracker.RefreshAsync(message.PlanId, cancellationToken);
        return response;
    }
}

/// <summary>Seferin yükleme durumu — en yeni yükleme planından okunur.</summary>
public sealed record ManifestLoadingDto(int LoadedCount, int TotalCount, DateTime? CompletedAt);

public static class ManifestLoading
{
    /// <summary>Planı olan seferlerin yükleme durumu.</summary>
    public static async Task<Dictionary<Guid, ManifestLoadingDto>> ReadAsync(
        IApplicationDbContext db, IReadOnlyCollection<Guid> manifestIds, CancellationToken cancellationToken)
    {
        var plans = await db.LoadPlans.AsNoTracking()
            .Where(p => p.Source == LoadPlanSource.Manifest && p.SourceId != null && manifestIds.Contains(p.SourceId.Value))
            .Select(p => new { p.Id, ManifestId = p.SourceId!.Value, p.Created, p.LoadingCompletedAt, p.SplitGroupId })
            .ToListAsync(cancellationToken);
        // Yük araçlara bölünmüşse grubun bütün planları birlikte sayılır.
        var current = plans.GroupBy(p => p.ManifestId).SelectMany(g =>
        {
            var newest = g.MaxBy(p => p.Created)!;
            return newest.SplitGroupId is { } group ? g.Where(p => p.SplitGroupId == group) : [newest];
        }).ToList();

        var planIds = current.Select(p => p.Id).ToList();
        var counts = await db.LoadPlanItems.AsNoTracking()
            .Where(i => planIds.Contains(i.LoadPlanId) && !i.IsOnRamp)
            .GroupBy(i => i.LoadPlanId)
            .Select(g => new { g.Key, Total = g.Count(), Loaded = g.Count(i => i.LoadedAt != null) })
            .ToDictionaryAsync(g => g.Key, cancellationToken);

        return current.Where(p => counts.ContainsKey(p.Id)).GroupBy(p => p.ManifestId).ToDictionary(g => g.Key,
            g => new ManifestLoadingDto(
                g.Sum(p => counts[p.Id].Loaded), g.Sum(p => counts[p.Id].Total),
                g.All(p => p.LoadingCompletedAt is not null) ? g.Max(p => p.LoadingCompletedAt) : null));
    }
}
