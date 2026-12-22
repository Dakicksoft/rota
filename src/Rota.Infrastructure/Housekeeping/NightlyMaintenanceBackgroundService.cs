using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;

// Ad alanı bilinçli olarak Housekeeping: 'Maintenance' araç bakımı varlığının adı,
// aynı adı ad alanı olarak kullanmak her iki tarafı da belirsizleştiriyor.
namespace Rota.Infrastructure.Housekeeping;

/// <summary>
/// Gece bakım turunu günde bir kez çalıştırır.
///
/// <para><b>Neden ayrı bir hosted service:</b> uyarı motoru beş dakikada bir koşuyor;
/// vade ve sözleşme geçişleri o sıklıkta taranacak işler değil ve her turda tüm defteri
/// okumak boşuna yük. Ayrı bir zamanlayıcı, günlük işlerin sıklığını uyarı turundan
/// bağımsız ayarlamayı da mümkün kılıyor.</para>
///
/// <para>Zamanlayıcı saatte bir uyanıp "bugün çalıştım mı" diye bakar. Sabit bir
/// 24 saatlik gecikme yerine bu desen seçildi: uygulama gün içinde yeniden başlatılırsa
/// tur atlanmaz, iki kez de çalışmaz.</para>
/// </summary>
public sealed class NightlyMaintenanceBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<NightlyMaintenanceSettings> options,
    ILogger<NightlyMaintenanceBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(30);

    /// <summary>Açılışta migration ve seed'in bitmesi için beklenen süre.</summary>
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(2);

    private readonly NightlyMaintenanceSettings _settings = options.Value;

    private DateOnly? _lastRunDate;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_settings.Enabled)
        {
            logger.LogInformation("Gece bakım turu kapalı (NightlyMaintenance:Enabled).");
            return;
        }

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
            await TickAsync(stoppingToken);
        }
        while (await SafeWaitAsync(timer, stoppingToken));
    }

    private async Task TickAsync(CancellationToken ct)
    {
        // Zamanlayıcı makine saatini doğrudan okur: hosted service singleton'dır ve
        // scoped IDateTime'ı tüketemez. Turun kendi işi enjekte edilen saati kullanıyor;
        // burada sorulan tek şey "günün hangi saatindeyiz".
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);

        if (_lastRunDate == today) return;
        if (now.Hour < Math.Clamp(_settings.HourOfDay, 0, 23)) return;

        // Tarih önce işaretlenir: tur uzun sürerse bir sonraki tetik aynı günü ikinci
        // kez çalıştırmasın.
        _lastRunDate = today;

        using var scope = scopeFactory.CreateScope();

        try
        {
            var maintenance = scope.ServiceProvider.GetRequiredService<INightlyMaintenanceService>();
            await maintenance.RunAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Gece bakım turu başarısız");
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
