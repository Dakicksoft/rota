using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Flow;

namespace Rota.Application.Features.Analytics.GetOverview;

/// <summary>
/// Duruma göre sipariş sayısı.
///
/// <para>Kod ve Türkçe karşılık birlikte taşınıyor: ekran rengi koda göre seçiyor ama
/// kullanıcıya karşılığı gösteriyor. Eskiden burası <c>Dictionary&lt;string, int&gt;</c>
/// idi ve panelde ham kod ("created", "dispatched") yazıyordu.</para>
/// </summary>
public sealed record OrderStatusCountDto(string Status, string StatusLabel, int Count);

public sealed record AnalyticsOverviewDto(
    int TotalOrders, IReadOnlyList<OrderStatusCountDto> OrdersByStatus, int ActiveOrders,
    int Drivers, int OnlineDrivers, int Vehicles);

/// <summary>Aktif şirket için operasyon özet metrikleri (dashboard).</summary>
public sealed record GetAnalyticsOverviewQuery : IRequest<AnalyticsOverviewDto>;

internal sealed class GetAnalyticsOverviewHandler(IApplicationDbContext db, IDateTime dateTime) : IRequestHandler<GetAnalyticsOverviewQuery, AnalyticsOverviewDto>
{
    private static readonly string[] TerminalStatuses = ["completed", "canceled"];

    public async ValueTask<AnalyticsOverviewDto> Handle(GetAnalyticsOverviewQuery request, CancellationToken cancellationToken)
    {
        var byStatus = await db.Orders.AsNoTracking()
            .GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        // Karşılık OrderFlow'dan geliyor — sipariş listesindeki StatusLabel ile aynı kaynak,
        // dolayısıyla panel ve liste aynı durumu farklı adlandıramaz.
        var ordersByStatus = byStatus
            .Select(x => new OrderStatusCountDto(x.Status, OrderFlow.Label(x.Status), x.Count))
            .OrderByDescending(x => x.Count)
            .ToList();

        var totalOrders = byStatus.Sum(x => x.Count);
        var activeOrders = byStatus.Where(x => !TerminalStatuses.Contains(x.Status)).Sum(x => x.Count);

        var drivers = await db.Drivers.AsNoTracking().CountAsync(cancellationToken);
        // Saklanan Online bayrağı yalnızca seed tarafından yazılıyordu; bu sayaç panoda
        // demo kayıtlarının adedini gösteriyordu.
        var onlineSince = dateTime.Now - Driver.OnlineWindow;
        var onlineDrivers = await db.Drivers.AsNoTracking()
            .CountAsync(d => d.LastSeenAt != null && d.LastSeenAt >= onlineSince, cancellationToken);
        var vehicles = await db.Vehicles.AsNoTracking().CountAsync(cancellationToken);

        return new AnalyticsOverviewDto(totalOrders, ordersByStatus, activeOrders, drivers, onlineDrivers, vehicles);
    }
}
