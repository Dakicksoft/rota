using Rota.Application.Common.Interfaces;

namespace Rota.Infrastructure.Orchestration;

/// <summary>
/// Yerleşik greedy VRP sezgiseli (varsayılan optimizer, harici bağımlılık yok). İki aşama:
/// (1) her iş, yetenek+kapasite uyan en yakın araca atanır; (2) her aracın işleri en-yakın-komşu
/// (nearest-neighbor) ile sıralanır. Mesafe haversine, süre 40 km/h varsayımıyla. Saf ve test edilebilir.
/// VROOM ile aynı <see cref="IRouteOptimizer"/> arayüzü — sağlayıcı sonra değiştirilebilir.
/// </summary>
public sealed class GreedyRouteOptimizer : IRouteOptimizer
{
    private const double EarthRadiusMeters = 6_371_000d;
    private const double AverageSpeedMps = 40_000d / 3600d;  // 40 km/h

    public string Provider => "greedy";

    public Task<OptimizationResult> OptimizeAsync(
        IReadOnlyList<OptimizerVehicle> vehicles, IReadOnlyList<OptimizerJob> jobs, CancellationToken cancellationToken = default)
    {
        var assignments = vehicles.ToDictionary(v => v.DriverId, _ => new List<OptimizerJob>());
        var unassigned = new List<Guid>();

        // ── Aşama 1: atama (yetenek + kapasite uyan en yakın araç) ──────────────
        foreach (var job in jobs)
        {
            OptimizerVehicle? best = null;
            var bestDistance = double.MaxValue;

            foreach (var vehicle in vehicles)
            {
                if (!SkillsSatisfied(vehicle, job))
                    continue;
                if (vehicle.MaxTasks is { } max && assignments[vehicle.DriverId].Count >= max)
                    continue;

                var d = Haversine(vehicle.StartLongitude, vehicle.StartLatitude, job.Longitude, job.Latitude);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = vehicle;
                }
            }

            if (best is null)
                unassigned.Add(job.OrderId);
            else
                assignments[best.DriverId].Add(job);
        }

        // ── Aşama 2: sıralama (nearest-neighbor) ────────────────────────────────
        var routes = new List<OptimizedRoute>();
        foreach (var vehicle in vehicles)
        {
            var pending = assignments[vehicle.DriverId];
            if (pending.Count == 0)
                continue;

            var stops = new List<OptimizedStop>(pending.Count);
            double curLon = vehicle.StartLongitude, curLat = vehicle.StartLatitude;
            double totalDistance = 0, totalDuration = 0;
            var seq = 1;
            var remaining = pending.ToList();

            while (remaining.Count > 0)
            {
                var next = remaining[0];
                var nextDist = Haversine(curLon, curLat, next.Longitude, next.Latitude);
                for (var i = 1; i < remaining.Count; i++)
                {
                    var d = Haversine(curLon, curLat, remaining[i].Longitude, remaining[i].Latitude);
                    if (d < nextDist) { next = remaining[i]; nextDist = d; }
                }

                var duration = nextDist / AverageSpeedMps + next.ServiceSeconds;
                stops.Add(new OptimizedStop(next.OrderId, seq++, Math.Round(nextDist), Math.Round(duration)));
                totalDistance += nextDist;
                totalDuration += duration;
                curLon = next.Longitude;
                curLat = next.Latitude;
                remaining.Remove(next);
            }

            routes.Add(new OptimizedRoute(vehicle.DriverId, vehicle.VehicleId, stops, Math.Round(totalDistance), Math.Round(totalDuration)));
        }

        return Task.FromResult(new OptimizationResult(routes, unassigned));
    }

    private static bool SkillsSatisfied(OptimizerVehicle vehicle, OptimizerJob job)
    {
        if (job.RequiredSkills is not { Count: > 0 })
            return true;
        if (vehicle.Skills is not { Count: > 0 })
            return false;
        return job.RequiredSkills.All(rs => vehicle.Skills.Any(vs => string.Equals(vs, rs, StringComparison.OrdinalIgnoreCase)));
    }

    private static double Haversine(double lon1, double lat1, double lon2, double lat2)
    {
        var dLat = ToRadians(lat2 - lat1);
        var dLon = ToRadians(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return EarthRadiusMeters * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180d;
}
