using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Flow;

namespace Rota.Application.Features.Orders.UpdateActivity;

public sealed record ProofInput(Guid? FileId, string? Remarks, string? Data);

/// <summary>
/// Siparişi, yapılandırılmış akışına (OrderConfig.Flow) göre bir sonraki aktiviteye taşır. Geçiş
/// akışça doğrulanır; geçerliyse durum güncellenir, takip geçmişine satır eklenir, opsiyonel POD
/// (imza/foto) ve konum kaydedilir. Fleetbase'in <c>updateActivity(Activity, proof)</c> karşılığı.
/// </summary>
public sealed record UpdateOrderActivityCommand(
    Guid OrderId, string ActivityCode, ProofInput? Proof, double? Longitude, double? Latitude)
    : IRequest<UpdateActivityResult?>;

/// <summary>null = sipariş bulunamadı; Success=false = geçiş akışça reddedildi.</summary>
public sealed record UpdateActivityResult(bool Success, string Status, string? Error);

internal sealed class UpdateOrderActivityHandler(
    IApplicationDbContext db, IDateTime dateTime, ICurrentUserAccessor currentUser,
    IRealtimeNotifier realtime, INotificationService notifications,
    IWebhookPublisher webhooks, ILogger<UpdateOrderActivityHandler> logger)
    : IRequestHandler<UpdateOrderActivityCommand, UpdateActivityResult?>
{
    public async ValueTask<UpdateActivityResult?> Handle(UpdateOrderActivityCommand request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == request.OrderId, cancellationToken);
        if (order is null)
            return null;

        var flowJson = order.OrderConfigId is { } configId
            ? await db.OrderConfigs.Where(c => c.Id == configId).Select(c => c.Flow).FirstOrDefaultAsync(cancellationToken)
            : null;
        var flow = OrderFlow.Parse(flowJson);

        var target = flow.Get(request.ActivityCode);
        if (target is null || !flow.CanTransition(order.Status, target.Code))
            return new UpdateActivityResult(false, order.Status,
                $"'{order.Status}' durumundan '{request.ActivityCode}' aktivitesine geçişe akış izin vermiyor.");

        var now = dateTime.Now;
        if (target.Canceled) order.Cancel();
        else if (target.Complete) order.Complete();
        else if (target.Code == "dispatched") order.Dispatch(now);
        else if (target.Code == "started") order.Start(now);
        else order.SetStatus(target.Code);

        if (order.TrackingNumberId is { } trackingNumberId)
            db.TrackingStatuses.Add(TrackingStatus.Create(
                trackingNumberId, target.Status, target.Code, complete: target.Complete,
                longitude: request.Longitude, latitude: request.Latitude));

        if (request.Proof is { } proof)
            db.Proofs.Add(Proof.Create(order.Id, order.Id, "order", proof.FileId, proof.Remarks, null, proof.Data));

        await SyncManifestStopAsync(order.Id, target.Complete, target.Canceled, cancellationToken);

        await db.SaveChangesAsync(cancellationToken);

        if (currentUser.CompanyId is { } companyId)
            await realtime.OrderActivityChangedAsync(companyId, new OrderActivityEvent(
                order.Id, order.Status, target.Code, order.DriverAssignedId, now), cancellationToken);

        // Müşteri bilgilendirmesi (Adım 8). Bildirim gönderimi siparişin durum değişimini
        // engellememeli: SMS sağlayıcısı çökse bile sipariş ilerlemiş olmalı.
        if (MapToNotification(target.Code) is { } notificationEvent)
        {
            try
            {
                await notifications.NotifyOrderAsync(order.Id, notificationEvent, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Sipariş bildirimi gönderilemedi ({OrderId})", order.Id);
            }
        }

        // Dış sistem bildirimi (Adım 9). Webhook da bildirim gibi siparişin akışını
        // engellemez: müşterinin uç noktası çökse bile sipariş ilerlemiş olmalı.
        if (currentUser.CompanyId is { } webhookCompanyId && MapToWebhook(target.Code) is { } webhookEvent)
        {
            try
            {
                await webhooks.PublishAsync(webhookCompanyId, webhookEvent, new
                {
                    order_id = order.Id,
                    order = order.PublicId,
                    status = order.Status,
                    activity = target.Code,
                    driver_id = order.DriverAssignedId,
                    vehicle_id = order.VehicleAssignedId,
                    occurred_at = now,
                }, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Sipariş webhook'u yayınlanamadı ({OrderId})", order.Id);
            }
        }

        return new UpdateActivityResult(true, order.Status, null);
    }

    /// <summary>
    /// Sipariş kapanınca seferdeki durağını da kapatır.
    ///
    /// <para>İki kayıt aynı olayı anlatıyor: sürücü teslim ettiğinde sipariş "tamamlandı"
    /// oluyordu ama sefer durağı "bekliyor" kalıyor, sefer ekranı bitmiş işi yapılmamış
    /// gösteriyordu. Sürücü mobilde durak kavramını görmediği için bu boşluğu kapatmanın
    /// tek yeri sipariş geçişidir.</para>
    ///
    /// <para>Yalnız <b>yürüyen</b> seferin durakları ilerletiliyor: taslak sefer henüz
    /// başlatılmamış (belge ve sürüş saati kapısından geçmemiş) demektir, onun yürütme
    /// kaydını doldurmak seferi arka kapıdan başlatmak olurdu. Zaten uğranmış duraklara da
    /// dokunulmuyor — dispeçin elle işaretlediği geçmiş yeniden yazılmamalı.</para>
    /// </summary>
    private async Task SyncManifestStopAsync(
        Guid orderId, bool completed, bool canceled, CancellationToken cancellationToken)
    {
        if (!completed && !canceled) return;

        var stops = await db.ManifestStops
            .Where(s => s.OrderId == orderId && (s.Status == "pending" || s.Status == "arrived"))
            .Join(db.Manifests.Where(m => m.Status == "in_progress"),
                s => s.ManifestId, m => m.Id, (s, _) => s)
            .ToListAsync(cancellationToken);

        foreach (var stop in stops)
        {
            if (canceled) stop.MarkSkipped();
            else stop.MarkCompleted();
        }
    }

    /// <summary>
    /// Akış kodunu müşteri bildirimine eşler. Yalnızca müşterinin önemsediği durumlar
    /// bildirilir — her ara durumda mesaj atmak hem maliyet hem rahatsızlıktır.
    /// </summary>
    private static NotificationEvent? MapToNotification(string activityCode) => activityCode switch
    {
        "dispatched" => NotificationEvent.OrderDispatched,
        "started" => NotificationEvent.OrderStarted,
        "completed" => NotificationEvent.OrderCompleted,
        "canceled" or "cancelled" => NotificationEvent.OrderCancelled,
        _ => null,
    };

    /// <summary>
    /// Akış kodunu dış olay adına eşler. Webhook kataloğu bildirimden geniştir: entegre
    /// sistem ara durumları da izlemek isteyebilir, insan gibi rahatsız olmaz.
    /// </summary>
    private static string? MapToWebhook(string activityCode) => activityCode switch
    {
        "dispatched" => WebhookEvents.OrderDispatched,
        "started" => WebhookEvents.OrderStarted,
        "completed" => WebhookEvents.OrderCompleted,
        "canceled" or "cancelled" => WebhookEvents.OrderCancelled,
        _ => null,
    };
}
