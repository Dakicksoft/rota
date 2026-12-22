using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;

namespace Rota.Infrastructure.Alerts;

/// <summary>
/// Uyarı motorunu ve webhook yeniden denemelerini periyodik çalıştırır.
///
/// <para><b>Neden arka plan işi:</b> "sipariş gecikti" ya da "fatura vadesi geçti" gibi
/// koşullar kimse bir şey yapmadığı için doğar; olay tabanlı tetikleme bunları
/// yakalayamaz. Tur aralığı kısa tutulmaz — dakikada bir tarama, sorunu birkaç dakika
/// geç görmeye karşı veritabanını sürekli meşgul etmeye değmez.</para>
/// </summary>
public sealed class AlertBackgroundService(
    IServiceScopeFactory scopeFactory,
    ILogger<AlertBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <summary>Uygulama açılışında migration ve seed'in bitmesi için beklenen süre.</summary>
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(Interval);

        do
        {
            await RunOnceAsync(stoppingToken);
        }
        while (await SafeWaitAsync(timer, stoppingToken));
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        // Her tur kendi scope'unda: DbContext scoped, singleton bir hosted service içinde
        // paylaşılamaz.
        using var scope = scopeFactory.CreateScope();

        try
        {
            var engine = scope.ServiceProvider.GetRequiredService<IAlertEngine>();
            var result = await engine.EvaluateAllAsync(ct);

            if (result.IncidentsCreated > 0 || result.AutoResolved > 0)
                logger.LogInformation(
                    "Uyarı turu: {Created} yeni, {Resolved} kapandı, {Suppressed} bastırıldı",
                    result.IncidentsCreated, result.AutoResolved, result.Suppressed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Uyarı değerlendirme turu başarısız");
        }

        try
        {
            var webhooks = scope.ServiceProvider.GetRequiredService<IWebhookPublisher>();
            await webhooks.RetryDueAsync(ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Webhook yeniden deneme turu başarısız");
        }

        try
        {
            // U-ETDS bildirimi hareketten önce yapılmalı; kuyruk turu bu yüzden webhook
            // yeniden denemesiyle aynı sıklıkta koşuyor ve hata yutulmuyor.
            var uetds = scope.ServiceProvider.GetRequiredService<IUetdsService>();
            await uetds.ProcessDueAsync(ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "U-ETDS bildirim turu başarısız");
        }
    }

    private static async Task<bool> SafeWaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
