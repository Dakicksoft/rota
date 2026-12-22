using System.Text.Json;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Orchestration.OptimizeOrders;

public sealed record ManifestSummary(Guid ManifestId, Guid DriverId, int StopCount, double TotalDistanceMeters);

/// <summary>Rota iyileştirmesinin sonucu.</summary>
/// <param name="Warnings">
/// Engellemeyen uyarılar: zaten seferde olduğu için elenen siparişler, kapasite/ekipman
/// uyumsuzlukları. Sevkiyatçı ekranında gösterilir — sessizce yutulmaz.
/// </param>
public sealed record OptimizeOrdersResult(
    IReadOnlyList<ManifestSummary> Manifests, IReadOnlyList<Guid> Unassigned, string Optimizer,
    IReadOnlyList<string>? Warnings = null);

/// <summary>
/// Orkestrasyon commit'i (Fleetbase orchestrator karşılığı) — verilen siparişleri verilen sürücülere
/// optimize eder. <see cref="AssignAndCommit"/> true ise her rota için bir <see cref="Manifest"/> +
/// sıralı <see cref="ManifestStop"/> üretir ve siparişleri sürücüye atar.
/// </summary>
public sealed record OptimizeOrdersCommand(
    IReadOnlyList<Guid> OrderIds, IReadOnlyList<Guid> DriverIds, bool AssignAndCommit) : IRequest<OptimizeOrdersResult>;

internal sealed class OptimizeOrdersHandler(
    IApplicationDbContext db, IRouteOptimizer optimizer, IConsolidationService consolidation, IDateTime dateTime)
    : IRequestHandler<OptimizeOrdersCommand, OptimizeOrdersResult>
{
    public async ValueTask<OptimizeOrdersResult> Handle(OptimizeOrdersCommand request, CancellationToken cancellationToken)
    {
        var warnings = new List<string>();

        // 0. Zaten aktif bir seferde taşınan sipariş (operasyonel durak YA DA ticari bağ)
        //    optimize edilmez — yük fiziksel olarak tek araçta. Elenenler "atanamadı"
        //    listesine düşer ve gerekçesi uyarı olarak döner.
        var routedOrderIds = await db.ManifestStops
            .Where(s => s.OrderId != null && request.OrderIds.Contains(s.OrderId.Value))
            .Join(db.Manifests.Where(m => m.Status != "cancelled"),
                s => s.ManifestId, m => m.Id, (s, m) => s.OrderId!.Value)
            .Union(db.ManifestOrders
                .Where(mo => request.OrderIds.Contains(mo.OrderId))
                .Join(db.Manifests.Where(m => m.Status != "cancelled"),
                    mo => mo.ManifestId, m => m.Id, (mo, m) => mo.OrderId))
            .Distinct()
            .ToListAsync(cancellationToken);

        // 1. Siparişler + alım/teslim konumları (order → payload → pickup/dropoff place → location).
        var orders = await db.Orders.Where(o => request.OrderIds.Contains(o.Id)).ToListAsync(cancellationToken);

        if (routedOrderIds.Count > 0)
        {
            var routedPublicIds = orders
                .Where(o => routedOrderIds.Contains(o.Id))
                .Select(o => o.PublicId);
            warnings.Add($"Zaten bir seferde taşındığı için atlandı: {string.Join(", ", routedPublicIds)}");
            orders = orders.Where(o => !routedOrderIds.Contains(o.Id)).ToList();
        }
        var payloadIds = orders.Select(o => o.PayloadId).Distinct().ToList();
        var payloadPlaces = await db.Payloads.Where(p => payloadIds.Contains(p.Id))
            .Select(p => new { p.Id, p.PickupId, p.DropoffId })
            .ToDictionaryAsync(p => p.Id, cancellationToken);
        var dropoffByPayload = payloadPlaces.ToDictionary(kv => kv.Key, kv => kv.Value.DropoffId);
        var placeIds = payloadPlaces.Values
            .SelectMany(p => new[] { p.PickupId, p.DropoffId })
            .Where(v => v is not null).Select(v => v!.Value).Distinct().ToList();
        var locationByPlace = await db.Places.Where(pl => placeIds.Contains(pl.Id))
            .Select(pl => new { pl.Id, pl.Location })
            .ToDictionaryAsync(x => x.Id, x => x.Location, cancellationToken);

        var jobs = new List<OptimizerJob>();
        var placeByOrder = new Dictionary<Guid, Guid>();
        var noLocation = new List<Guid>();
        foreach (var order in orders)
        {
            var dropoffId = dropoffByPayload.GetValueOrDefault(order.PayloadId);
            var location = dropoffId is { } placeId ? locationByPlace.GetValueOrDefault(placeId) : null;
            if (dropoffId is null || location is null)
            {
                noLocation.Add(order.Id);
                continue;
            }
            jobs.Add(new OptimizerJob(order.Id, location.X, location.Y));
            placeByOrder[order.Id] = dropoffId.Value;
        }

        // 2. Sürücüler + konumları.
        var drivers = await db.Drivers.Where(d => request.DriverIds.Contains(d.Id)).ToListAsync(cancellationToken);
        var vehicles = drivers
            .Where(d => d.Location is not null)
            .Select(d => new OptimizerVehicle(d.Id, d.VehicleId, d.Location!.X, d.Location.Y, d.MaxTasks, ParseSkills(d.Skills)))
            .ToList();

        if (jobs.Count == 0 || vehicles.Count == 0)
            return new OptimizeOrdersResult(
                [], [.. routedOrderIds, .. noLocation, .. jobs.Select(j => j.OrderId)],
                optimizer.Provider, warnings);

        // 3. Optimize.
        var result = await optimizer.OptimizeAsync(vehicles, jobs, cancellationToken);
        var unassigned = new List<Guid>(routedOrderIds);
        unassigned.AddRange(noLocation);
        unassigned.AddRange(result.Unassigned);

        if (!request.AssignAndCommit)
            return new OptimizeOrdersResult([], unassigned, optimizer.Provider, warnings);

        // 4. Commit: Manifest + duraklar + ticari bağlar TEK SaveChanges ile kalıcılaşır —
        //    ikinci bir kayıt turu yarıda kalıp "atamalar yazıldı, bağlar eksik" durumu
        //    bırakamasın.
        var orderById = orders.ToDictionary(o => o.Id);
        var driverById = drivers.ToDictionary(d => d.Id);
        var summaries = new List<ManifestSummary>();

        // Yoldaki bir seferi yürüten sürücünün güncel işi (konum kırıntılarının bağlandığı
        // sipariş) taslak seferle ezilmez.
        var busyDrivers = (await db.Manifests
            .Where(m => m.Status == "in_progress" && m.DriverId != null
                        && request.DriverIds.Contains(m.DriverId.Value))
            .Select(m => m.DriverId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken)).ToHashSet();

        foreach (var route in result.Routes)
        {
            if (route.Stops.Count == 0)
                continue;

            var manifest = Manifest.Create(
                route.DriverId, route.VehicleId, dateTime.Now,
                route.Stops.Count, route.TotalDistanceMeters, route.TotalDurationSeconds);
            db.Manifests.Add(manifest);

            // Alım durakları rotanın başına: araç önce yükünü alır, sonra teslimata çıkar.
            // Optimizer yalnız teslim sırasını çözer; alım bloğu (rotadaki siparişlerin
            // benzersiz, konumu bilinen alım yerleri) buraya eklenir ve bacaklar buna göre
            // haversine ile yeniden hesaplanır — varsayılan (greedy) optimizer da aynı ölçüyü
            // kullandığı için tutarlıdır.
            var stopEntities = new List<ManifestStop>();
            var sequence = 1;

            foreach (var pickupPlace in route.Stops
                         .Select(s => orderById.GetValueOrDefault(s.OrderId))
                         .Where(o => o is not null)
                         .Select(o => payloadPlaces.GetValueOrDefault(o!.PayloadId)?.PickupId)
                         .Where(id => id is not null && locationByPlace.GetValueOrDefault(id.Value) is not null)
                         .Select(id => id!.Value)
                         .Distinct())
                stopEntities.Add(ManifestStop.Create(
                    manifest.Id, sequence++, placeId: pickupPlace, stopType: "pickup"));

            foreach (var stop in route.Stops)
            {
                stopEntities.Add(ManifestStop.Create(
                    manifest.Id, sequence++, orderId: stop.OrderId, placeId: placeByOrder.GetValueOrDefault(stop.OrderId),
                    distanceFromPrevMeters: stop.DistanceFromPrevMeters, durationFromPrevSeconds: stop.DurationFromPrevSeconds,
                    stopType: "dropoff"));

                if (orderById.TryGetValue(stop.OrderId, out var order))
                    order.Assign(route.DriverId, route.VehicleId);
            }

            if (stopEntities.Any(s => s.StopType == "pickup"))
            {
                var locations = locationByPlace
                    .Where(kv => kv.Value is not null)
                    .ToDictionary(kv => kv.Key, kv => (kv.Value!.X, kv.Value.Y));

                var driverOrigin = driverById.TryGetValue(route.DriverId, out var routeDriver)
                                   && routeDriver.Location is { } dl
                    ? ((double, double)?)(dl.X, dl.Y)
                    : null;

                var (totalDistance, totalDuration) = Manifests.ManifestRouting.RecalculateLegs(
                    stopEntities, locations, driverOrigin);
                manifest.SetTotals(totalDistance, totalDuration, stopEntities.Count);
            }

            foreach (var stopEntity in stopEntities)
                db.ManifestStops.Add(stopEntity);

            // Ticari bağ (konsolidasyon satırları): yük toplamları, kapasite ve maliyet
            // paylaştırma ekranları bu satırlardan çalışır. Bellekte kurulur, kaydetmez;
            // kapasite/ekipman uyarıları sonuçla sevkiyatçıya döner.
            warnings.AddRange(await consolidation.LinkOrdersForCommitAsync(
                manifest, route.Stops.Select(s => s.OrderId).ToList(), cancellationToken));

            // Sürücünün güncel işi = ilk teslim durağı (yoldaki sefer yürüten sürücüde ezilmez).
            if (driverById.TryGetValue(route.DriverId, out var driver) && !busyDrivers.Contains(route.DriverId))
                driver.AssignToJob(route.Stops[0].OrderId);

            // Özet mesafe, alım durakları eklendiyse yeniden hesaplanan sefer toplamıdır —
            // ekrandaki özet ile sefer detayı aynı sayıyı göstersin.
            summaries.Add(new ManifestSummary(
                manifest.Id, route.DriverId, stopEntities.Count,
                manifest.TotalDistanceMeters ?? route.TotalDistanceMeters));
        }

        await db.SaveChangesAsync(cancellationToken);

        return new OptimizeOrdersResult(summaries, unassigned, optimizer.Provider, warnings.Distinct().ToList());
    }

    private static IReadOnlyList<string>? ParseSkills(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try { return JsonSerializer.Deserialize<List<string>>(json); }
        catch (JsonException) { return null; }
    }
}
