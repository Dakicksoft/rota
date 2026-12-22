using Google.OrTools.ConstraintSolver;
using Google.Protobuf.WellKnownTypes;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Common;

namespace Rota.Infrastructure.Orchestration;

/// <summary>
/// Google OR-Tools tabanlı çok araçlı rota optimizasyonu (kapasiteli VRP).
///
/// <para>Greedy sezgiselden farkı: greedy her işi en yakın araca atayıp sırayı komşu-en-yakın
/// ile kurar; OR-Tools bütün atama ve sıralamayı birlikte çözer, dolayısıyla toplam mesafede
/// belirgin biçimde daha iyi sonuç verir. Karşılığında kurulum ve çözüm süresi daha yüksektir,
/// bu yüzden yapılandırmayla seçilir (<c>Orchestration:Optimizer=ortools</c>).</para>
///
/// <para>Mesafeler kuş uçuşu (haversine) matristen gelir — dış servise bağımlı değildir.
/// Gerçek yol mesafesi istenirse OSRM <c>/table</c> ucuyla beslenen bir matris sağlayıcısı
/// eklenebilir; çözücü tarafı değişmez.</para>
/// </summary>
public sealed class OrToolsRouteOptimizer(
    IDistanceMatrixProvider matrixProvider,
    ILogger<OrToolsRouteOptimizer> logger) : IRouteOptimizer
{
    /// <summary>Ortalama şehir içi hız — süre tahmini için (m/s).</summary>
    private const double AverageSpeedMps = 40_000d / 3_600d;

    /// <summary>Çözücüye tanınan süre. Etkileşimli kullanımda birkaç saniye kabul edilebilir.</summary>
    private const int SolverTimeLimitSeconds = 2;

    public string Provider => "ortools";

    public async Task<OptimizationResult> OptimizeAsync(
        IReadOnlyList<OptimizerVehicle> vehicles, IReadOnlyList<OptimizerJob> jobs,
        CancellationToken cancellationToken = default)
    {
        if (vehicles.Count == 0 || jobs.Count == 0)
            return new OptimizationResult([], jobs.Select(j => j.OrderId).ToList());

        // Düğüm dizilimi: [0..V-1] araç başlangıçları, ardından işler.
        var vehicleCount = vehicles.Count;
        var nodeCount = vehicleCount + jobs.Count;

        // Düğüm koordinatları: önce araç başlangıçları, sonra iş noktaları.
        var points = new List<MatrixPoint>(nodeCount);
        points.AddRange(vehicles.Select(v => new MatrixPoint(v.StartLongitude, v.StartLatitude)));
        points.AddRange(jobs.Select(j => new MatrixPoint(j.Longitude, j.Latitude)));

        // Mesafe matrisi sağlayıcıdan gelir (kuş uçuşu ya da OSRM gerçek yol mesafesi).
        var matrix = await matrixProvider.GetMatrixAsync(points, cancellationToken);
        var distance = matrix.DistanceMeters;
        var durations = matrix.DurationSeconds;

        // Her araç kendi başlangıcından çıkar; bitiş serbest olsun diye başlangıç düğümüne döner
        // (dönüş maliyeti aşağıda sıfırlanır — sürücünün depoya dönmesi zorunlu değil).
        var starts = Enumerable.Range(0, vehicleCount).ToArray();
        var ends = Enumerable.Range(0, vehicleCount).ToArray();

        using var manager = new RoutingIndexManager(nodeCount, vehicleCount, starts, ends);
        using var routing = new RoutingModel(manager);

        var transitCallback = routing.RegisterTransitCallback((fromIndex, toIndex) =>
        {
            var from = manager.IndexToNode(fromIndex);
            var to = manager.IndexToNode(toIndex);

            // Araç başlangıcına dönüş bedava — turu kapatmaya zorlamamak için.
            if (to < vehicleCount) return 0;
            return distance[from, to];
        });

        routing.SetArcCostEvaluatorOfAllVehicles(transitCallback);

        ApplyCapacityConstraint(routing, manager, vehicles, vehicleCount, nodeCount);
        ApplySkillConstraints(routing, manager, vehicles, jobs, vehicleCount);

        // Atanamayan işin cezası: bir işi bırakmak, onu çok uzaktan gidip almaktan pahalı olmalı;
        // ama beceri/kapasite yüzünden imkânsızsa çözücü bırakabilmeli.
        var penalty = Math.Max(1, distance.Cast<long>().Max()) * 10;
        for (var j = 0; j < jobs.Count; j++)
            routing.AddDisjunction([manager.NodeToIndex(vehicleCount + j)], penalty);

        var searchParameters = operations_research_constraint_solver.DefaultRoutingSearchParameters();
        searchParameters.FirstSolutionStrategy = FirstSolutionStrategy.Types.Value.PathCheapestArc;
        searchParameters.LocalSearchMetaheuristic = LocalSearchMetaheuristic.Types.Value.GuidedLocalSearch;
        searchParameters.TimeLimit = new Duration { Seconds = SolverTimeLimitSeconds };

        Assignment? solution;
        try
        {
            solution = routing.SolveWithParameters(searchParameters);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "OR-Tools çözümü başarısız");
            return new OptimizationResult([], jobs.Select(j => j.OrderId).ToList());
        }

        if (solution is null)
        {
            logger.LogWarning("OR-Tools çözüm bulamadı; işler atanmadı.");
            return new OptimizationResult([], jobs.Select(j => j.OrderId).ToList());
        }

        return BuildResult(routing, manager, solution, vehicles, jobs, distance, durations, vehicleCount);
    }

    /// <summary>
    /// Araç başına iş sayısı sınırı (<c>MaxTasks</c>). Sınırı olmayan araca pratik bir üst değer
    /// verilir; aksi hâlde boyut tanımlanamaz.
    /// </summary>
    private static void ApplyCapacityConstraint(
        RoutingModel routing, RoutingIndexManager manager,
        IReadOnlyList<OptimizerVehicle> vehicles, int vehicleCount, int nodeCount)
    {
        var demandCallback = routing.RegisterUnaryTransitCallback(index =>
            manager.IndexToNode(index) < vehicleCount ? 0 : 1);

        var capacities = vehicles
            .Select(v => (long)(v.MaxTasks is > 0 ? v.MaxTasks.Value : nodeCount))
            .ToArray();

        routing.AddDimensionWithVehicleCapacity(
            demandCallback, 0, capacities, fix_start_cumul_to_zero: true, "İşYükü");
    }

    /// <summary>
    /// Beceri kısıtı: bir işin gerektirdiği becerilere sahip olmayan araçlar o iş için
    /// aday listesinden çıkarılır.
    /// </summary>
    private static void ApplySkillConstraints(
        RoutingModel routing, RoutingIndexManager manager,
        IReadOnlyList<OptimizerVehicle> vehicles, IReadOnlyList<OptimizerJob> jobs, int vehicleCount)
    {
        for (var j = 0; j < jobs.Count; j++)
        {
            var required = jobs[j].RequiredSkills;
            if (required is not { Count: > 0 }) continue;

            var allowed = Enumerable.Range(0, vehicleCount)
                .Where(v => required.All(skill =>
                    vehicles[v].Skills?.Any(s => string.Equals(s, skill, StringComparison.OrdinalIgnoreCase)) == true))
                .Select(v => (long)v)
                .ToArray();

            // İşin hangi araca düşebileceğini doğrudan kısıtla. -1 "hiçbir araca atanmadı"
            // demektir ve disjunction ile birlikte işin bırakılabilmesini sağlar; uygun araç
            // yoksa geriye yalnızca -1 kalır, yani iş zorunlu olarak atanmamış sayılır.
            // (SetAllowedVehiclesForIndex .NET sarmalayıcısında SWIG span tipi istediğinden
            // kısıt VehicleVar üzerinden kurulur.)
            routing.VehicleVar(manager.NodeToIndex(vehicleCount + j))
                .SetValues([.. allowed, -1L]);
        }
    }

    private static OptimizationResult BuildResult(
        RoutingModel routing, RoutingIndexManager manager, Assignment solution,
        IReadOnlyList<OptimizerVehicle> vehicles, IReadOnlyList<OptimizerJob> jobs,
        long[,] distance, double[,]? durations, int vehicleCount)
    {
        var routes = new List<OptimizedRoute>();
        var assigned = new HashSet<Guid>();

        for (var v = 0; v < vehicleCount; v++)
        {
            var stops = new List<OptimizedStop>();
            double totalDistance = 0, totalDuration = 0;
            var sequence = 1;

            var index = routing.Start(v);
            var previousNode = manager.IndexToNode(index);

            while (!routing.IsEnd(index))
            {
                index = solution.Value(routing.NextVar(index));
                var node = manager.IndexToNode(index);

                // Araç düğümüne dönüş turun kapanışıdır — durak değildir.
                if (node < vehicleCount) break;

                var job = jobs[node - vehicleCount];
                var legDistance = distance[previousNode, node];

                // Süre gerçek matristen gelir; sağlayıcı süre vermiyorsa ortalama hızdan türetilir.
                var travelSeconds = durations is not null
                    ? durations[previousNode, node]
                    : legDistance / AverageSpeedMps;
                var legDuration = travelSeconds + job.ServiceSeconds;

                stops.Add(new OptimizedStop(job.OrderId, sequence++, legDistance, Math.Round(legDuration)));
                assigned.Add(job.OrderId);

                totalDistance += legDistance;
                totalDuration += legDuration;
                previousNode = node;
            }

            if (stops.Count > 0)
                routes.Add(new OptimizedRoute(
                    vehicles[v].DriverId, vehicles[v].VehicleId, stops,
                    Math.Round(totalDistance), Math.Round(totalDuration)));
        }

        var unassigned = jobs.Where(j => !assigned.Contains(j.OrderId)).Select(j => j.OrderId).ToList();
        return new OptimizationResult(routes, unassigned);
    }
}
