using Microsoft.EntityFrameworkCore;
using Rota.Infrastructure.Persistence;

namespace Rota.Api.Cors;

/// <summary>
/// Müşterilerin alan adlarını düzenli aralıkla veritabanından okuyup
/// <see cref="TenantOriginProvider"/>'a veriyor.
///
/// <para>Beş dakikalık aralık: bir müşteri kendi alan adını tanımladığında vitrini en geç
/// beş dakika içinde açılıyor. Daha sık okumak her API örneğinden boşuna sorgu demek,
/// daha seyrek okumak yeni müşteriyi bekletmek.</para>
///
/// <para>Sorgu başarısız olursa eldeki liste korunuyor: veritabanı geçici olarak
/// erişilemezken listeyi boşaltmak, çalışan bütün vitrinleri CORS hatasına düşürürdü.</para>
/// </summary>
public sealed class TenantOriginRefresher(
    TenantOriginProvider provider,
    IServiceScopeFactory scopes,
    ILogger<TenantOriginRefresher> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await RefreshAsync(stoppingToken);

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            // Kiracı bağlamı yok; global süzgeç atlanıyor. Sorgu yalnızca alan adlarını
            // okuyor, başka hiçbir veri dönmüyor.
            var storeHosts = await db.Stores.IgnoreQueryFilters().AsNoTracking()
                .Where(s => s.Deleted == null && s.Host != null)
                .Select(s => s.Host!)
                .ToListAsync(cancellationToken);

            var portalHosts = await db.Companies.IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.Deleted == null && c.PortalHost != null)
                .Select(c => c.PortalHost!)
                .ToListAsync(cancellationToken);

            provider.SetTenantHosts(storeHosts.Concat(portalHosts));

            logger.LogDebug("CORS kiracı listesi tazelendi: {Count} kaynak", provider.TenantOriginCount);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "CORS kiracı listesi tazelenemedi; eldeki liste korunuyor.");
        }
    }
}
