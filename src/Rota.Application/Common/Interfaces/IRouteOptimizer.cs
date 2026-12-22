namespace Rota.Application.Common.Interfaces;

/// <summary>Optimize edilecek iş (bir siparişin teslim noktası).</summary>
public sealed record OptimizerJob(
    Guid OrderId, double Longitude, double Latitude, int ServiceSeconds = 0, IReadOnlyList<string>? RequiredSkills = null);

/// <summary>Optimize edilecek araç/sürücü (başlangıç konumu + kapasite/yetenek).</summary>
public sealed record OptimizerVehicle(
    Guid DriverId, Guid? VehicleId, double StartLongitude, double StartLatitude,
    int? MaxTasks = null, IReadOnlyList<string>? Skills = null);

public sealed record OptimizedStop(Guid OrderId, int Sequence, double DistanceFromPrevMeters, double DurationFromPrevSeconds);
public sealed record OptimizedRoute(Guid DriverId, Guid? VehicleId, IReadOnlyList<OptimizedStop> Stops, double TotalDistanceMeters, double TotalDurationSeconds);
public sealed record OptimizationResult(IReadOnlyList<OptimizedRoute> Routes, IReadOnlyList<Guid> Unassigned);

/// <summary>
/// Rota optimizasyonu (GeoSdk/VROOM seam). İşleri araçlara atar ve her aracın durak sırasını üretir.
/// Sağlayıcı yapılandırmayla seçilir (yerleşik greedy / VROOM). Fleetbase'in VROOM orchestrator'ının karşılığı.
/// </summary>
public interface IRouteOptimizer
{
    string Provider { get; }

    Task<OptimizationResult> OptimizeAsync(
        IReadOnlyList<OptimizerVehicle> vehicles, IReadOnlyList<OptimizerJob> jobs, CancellationToken cancellationToken = default);
}
