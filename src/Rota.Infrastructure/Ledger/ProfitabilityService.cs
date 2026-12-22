using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Domain.Packing;

namespace Rota.Infrastructure.Ledger;

/// <summary>
/// Sefer kârlılığı. Geliri seferdeki siparişlerin faturalarından, gideri yakıt raporu,
/// sefer masrafları ve taşıyıcı hakedişinden toplar.
///
/// <para><b>Faturalanmamış gelir ayrı gösterilir:</b> sefer tamamlandı ama faturası kesilmediyse
/// kârlılık yanıltıcı biçimde negatif görünür. Bu yüzden konsolidasyondaki maliyet payları
/// (<see cref="ManifestOrder.CostShare"/>) "henüz faturalanmamış" kalem olarak ayrıca
/// raporlanır — toplam gelire dâhil edilir ama operatör ikisini ayırt edebilir.</para>
/// </summary>
public sealed class ProfitabilityService(IApplicationDbContext db) : IProfitabilityService
{
    public async Task<TripProfitability?> GetTripAsync(Guid manifestId, CancellationToken ct = default)
    {
        var manifest = await db.Manifests.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == manifestId, ct);

        if (manifest is null) return null;

        var breakdown = new List<ProfitabilityLine>();

        // ── Gelir ───────────────────────────────────────────────────────────────
        var orderIds = await db.ManifestOrders.AsNoTracking()
            .Where(mo => mo.ManifestId == manifestId)
            .Select(mo => mo.OrderId)
            .ToListAsync(ct);

        var invoices = await db.LedgerInvoices.AsNoTracking()
            .Where(i => i.OrderId != null && orderIds.Contains(i.OrderId.Value)
                        && i.Status != InvoiceStatus.Canceled)
            .Select(i => new { i.Number, i.OrderId, i.Subtotal })
            .ToListAsync(ct);

        // KDV hariç tutar esas alınır — KDV devlete aittir, kâra girmez.
        var invoicedRevenue = invoices.Sum(i => i.Subtotal);
        foreach (var invoice in invoices)
            breakdown.Add(new ProfitabilityLine("Gelir", $"Fatura {invoice.Number}", invoice.Subtotal, true));

        var invoicedOrderIds = invoices.Where(i => i.OrderId != null).Select(i => i.OrderId!.Value).ToHashSet();

        var uninvoiced = await db.ManifestOrders.AsNoTracking()
            .Where(mo => mo.ManifestId == manifestId && !invoicedOrderIds.Contains(mo.OrderId))
            .SumAsync(mo => (long?)mo.CostShare, ct) ?? 0;

        if (uninvoiced > 0)
            breakdown.Add(new ProfitabilityLine("Gelir", "Faturalanmamış maliyet payı", uninvoiced, true));

        // ── Gider ───────────────────────────────────────────────────────────────
        var fuel = await db.FuelReports.AsNoTracking()
            .Where(f => f.ManifestId == manifestId && f.Amount != null)
            .SumAsync(f => (long?)f.Amount, ct) ?? 0;

        if (fuel > 0) breakdown.Add(new ProfitabilityLine("Gider", "Yakıt", fuel, false));

        var expenses = await db.TripExpenses.AsNoTracking()
            .Where(e => e.ManifestId == manifestId)
            .Select(e => new { e.Type, e.Description, e.Amount })
            .ToListAsync(ct);

        long tolls = 0, driverCosts = 0, others = 0;

        foreach (var expense in expenses)
        {
            switch (expense.Type)
            {
                case TripExpenseType.Toll or TripExpenseType.Ferry:
                    tolls += expense.Amount;
                    break;
                case TripExpenseType.PerDiem or TripExpenseType.Accommodation:
                    driverCosts += expense.Amount;
                    break;
                default:
                    others += expense.Amount;
                    break;
            }

            breakdown.Add(new ProfitabilityLine("Gider", expense.Description, expense.Amount, false));
        }

        // Taşerona bu sefer için ödenen (iptal edilmemiş hakedişlerden).
        var carrierCost = await db.CarrierSettlementLines.AsNoTracking()
            .Where(l => l.ManifestId == manifestId)
            .Join(db.CarrierSettlements.Where(s => s.Status != SettlementStatus.Cancelled),
                l => l.SettlementId, s => s.Id, (l, s) => l.Amount)
            .SumAsync(a => (long?)a, ct) ?? 0;

        if (carrierCost > 0)
            breakdown.Add(new ProfitabilityLine("Gider", "Taşıyıcı hakedişi", carrierCost, false));

        var totalRevenue = invoicedRevenue + uninvoiced;
        var totalCost = fuel + tolls + driverCosts + others + carrierCost;
        var profit = totalRevenue - totalCost;

        // Marj gelir üzerinden hesaplanır; gelir sıfırsa marj tanımsızdır (sıfır gösterilir).
        var margin = totalRevenue > 0
            ? Math.Round(profit * 100m / totalRevenue, 2, MidpointRounding.AwayFromZero)
            : 0m;

        var route = await ResolveRouteAsync(manifest, ct);
        var plate = manifest.VehicleId is { } vid
            ? await db.Vehicles.AsNoTracking().Where(v => v.Id == vid)
                .Select(v => v.PlateNumber).FirstOrDefaultAsync(ct)
            : null;

        var standard = await BuildComparisonAsync(
            manifest, route, fuel, tolls, driverCosts, totalCost, totalRevenue, ct);

        return new TripProfitability(
            manifest.Id, manifest.PublicId, manifest.CompletedAt,
            route.Origin, route.Destination, plate, manifest.OrderCount,
            invoicedRevenue, uninvoiced, totalRevenue,
            fuel, tolls, driverCosts, others, carrierCost, totalCost,
            profit, margin, breakdown, standard);
    }

    public async Task<ProfitabilitySummary> GetSummaryAsync(
        DateTime from, DateTime to, CancellationToken ct = default)
    {
        var manifestIds = await db.Manifests.AsNoTracking()
            .Where(m => m.Status == "completed" && m.CompletedAt >= from && m.CompletedAt <= to)
            .Select(m => m.Id)
            .ToListAsync(ct);

        if (manifestIds.Count == 0)
            return new ProfitabilitySummary(0, 0, 0, 0, 0, []);

        var trips = new List<TripProfitability>();
        foreach (var id in manifestIds)
            if (await GetTripAsync(id, ct) is { } trip) trips.Add(trip);

        var revenue = trips.Sum(t => t.TotalRevenue);
        var cost = trips.Sum(t => t.TotalCost);

        var byRoute = trips
            .GroupBy(t => RouteLabel(t.OriginCity, t.DestinationCity))
            .Select(g =>
            {
                var groupRevenue = g.Sum(t => t.TotalRevenue);
                var groupCost = g.Sum(t => t.TotalCost);
                var groupProfit = groupRevenue - groupCost;

                return new RouteProfitability(
                    g.Key, g.Count(), groupRevenue, groupCost, groupProfit,
                    groupRevenue > 0 ? Math.Round(groupProfit * 100m / groupRevenue, 2) : 0);
            })
            // Zarar ettiren güzergâhlar başta — asıl bakılması gereken onlar.
            .OrderBy(r => r.MarginPercent)
            .ToList();

        return new ProfitabilitySummary(
            trips.Count, revenue, cost, revenue - cost,
            revenue > 0 ? Math.Round((revenue - cost) * 100m / revenue, 2) : 0,
            byRoute);
    }

    public async Task<StandardCost?> ResolveStandardAsync(Guid manifestId, CancellationToken ct = default)
    {
        var manifest = await db.Manifests.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == manifestId, ct);

        if (manifest is null) return null;

        var route = await ResolveRouteAsync(manifest, ct);
        return await MatchStandardAsync(route, manifest.VehicleId, ct);
    }

    // ── Yardımcılar ─────────────────────────────────────────────────────────────

    private sealed record RouteInfo(string? Origin, string? Destination);

    /// <summary>
    /// Seferin güzergâhı: ilk durağın şehri kalkış, son durağın şehri varış sayılır.
    /// </summary>
    private async Task<RouteInfo> ResolveRouteAsync(Manifest manifest, CancellationToken ct)
    {
        var stops = await db.ManifestStops.AsNoTracking()
            .Where(s => s.ManifestId == manifest.Id && s.PlaceId != null)
            .OrderBy(s => s.Sequence)
            .Select(s => s.PlaceId!.Value)
            .ToListAsync(ct);

        if (stops.Count == 0) return new RouteInfo(null, null);

        var places = await db.Places.AsNoTracking()
            .Where(p => stops.Contains(p.Id))
            .Select(p => new { p.Id, p.City })
            .ToDictionaryAsync(p => p.Id, p => p.City, ct);

        return new RouteInfo(places.GetValueOrDefault(stops[0]), places.GetValueOrDefault(stops[^1]));
    }

    private async Task<StandardCost?> MatchStandardAsync(
        RouteInfo route, Guid? vehicleId, CancellationToken ct)
    {
        if (route.Origin is null || route.Destination is null) return null;

        CargoBodyType? bodyType = null;
        if (vehicleId is { } id)
            bodyType = await db.Vehicles.AsNoTracking()
                .Where(v => v.Id == id)
                .Select(v => v.BodyType)
                .FirstOrDefaultAsync(ct);

        var origin = StandardCost.Normalize(route.Origin);
        var destination = StandardCost.Normalize(route.Destination);

        var candidates = await db.StandardCosts.AsNoTracking()
            .Where(c => c.IsActive && c.OriginCityKey == origin && c.DestinationCityKey == destination)
            .ToListAsync(ct);

        // Araç tipine özel kayıt, genel kayıttan önce gelir.
        return candidates.FirstOrDefault(c => c.BodyType is { } own && bodyType is { } actual && own.Equals(actual))
               ?? candidates.FirstOrDefault(c => c.BodyType == null);
    }

    private async Task<StandardComparison?> BuildComparisonAsync(
        Manifest manifest, RouteInfo route, long fuel, long tolls, long driverCosts,
        long totalCost, long totalRevenue, CancellationToken ct)
    {
        var standard = await MatchStandardAsync(route, manifest.VehicleId, ct);
        if (standard is null) return null;

        return new StandardComparison(
            standard.Id, standard.StandardDistanceKm,
            manifest.TotalDistanceMeters is { } m ? Math.Round(m / 1000, 1) : null,
            standard.StandardFuelCost, fuel,
            standard.StandardTollCost, tolls,
            standard.StandardDriverCost, driverCosts,
            standard.StandardTotalCost, totalCost,
            standard.StandardRevenue, totalRevenue,
            // Pozitif sapma = standardın üstünde gider (kötü) / standardın üstünde gelir (iyi).
            totalCost - standard.StandardTotalCost,
            totalRevenue - standard.StandardRevenue);
    }

    private static string RouteLabel(string? origin, string? destination) =>
        origin is null && destination is null
            ? "Güzergâh belirsiz"
            : $"{origin ?? "?"} → {destination ?? "?"}";
}
