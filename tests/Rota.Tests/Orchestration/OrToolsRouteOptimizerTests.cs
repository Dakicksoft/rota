using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Infrastructure.Geo;
using Rota.Infrastructure.Orchestration;

namespace Rota.Tests.Orchestration;

/// <summary>
/// OR-Tools çözücüsünün gerçekten çalıştığını ve sözleşmeye uyduğunu doğrular. Yerel çözücü
/// olduğu için dış servis gerektirmez; testler çözüm süresini kısa tutmak adına küçük tutulmuştur.
/// </summary>
[TestFixture]
public sealed class OrToolsRouteOptimizerTests
{
    // Testler kuş uçuşu matrisle çalışır — dış servise bağımlı olmadan deterministik sonuç verir.
    private readonly OrToolsRouteOptimizer _optimizer = new(
        new HaversineDistanceMatrixProvider(), NullLogger<OrToolsRouteOptimizer>.Instance);

    // İstanbul çevresinde birkaç nokta.
    private static OptimizerVehicle Vehicle(double lon = 29.0245, double lat = 40.9900,
        int? maxTasks = null, IReadOnlyList<string>? skills = null) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), lon, lat, maxTasks, skills);

    private static OptimizerJob Job(double lon, double lat, IReadOnlyList<string>? requiredSkills = null) =>
        new(Guid.CreateVersion7(), lon, lat, 300, requiredSkills);

    private OptimizationResult Optimize(
        IReadOnlyList<OptimizerVehicle> vehicles, IReadOnlyList<OptimizerJob> jobs) =>
        _optimizer.OptimizeAsync(vehicles, jobs).GetAwaiter().GetResult();

    [Test]
    public void Provider_is_reported()
    {
        Assert.That(_optimizer.Provider, Is.EqualTo("ortools"));
    }

    [Test]
    public void Empty_input_assigns_nothing()
    {
        var result = Optimize([], [Job(29.01, 41.08)]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Routes, Is.Empty);
            Assert.That(result.Unassigned, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void All_jobs_are_assigned_when_capacity_allows()
    {
        var jobs = new[] { Job(29.01, 41.08), Job(29.00, 41.04), Job(29.13, 40.99) };
        var result = Optimize([Vehicle()], jobs);

        Assert.Multiple(() =>
        {
            Assert.That(result.Unassigned, Is.Empty, "Kapasite yeterliyken iş bırakılmamalı.");
            Assert.That(result.Routes, Has.Count.EqualTo(1));
            Assert.That(result.Routes[0].Stops, Has.Count.EqualTo(3));
        });
    }

    [Test]
    public void Stops_are_sequenced_from_one()
    {
        var result = Optimize([Vehicle()], [Job(29.01, 41.08), Job(29.00, 41.04)]);

        Assert.That(result.Routes[0].Stops.Select(s => s.Sequence), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public void Work_is_split_across_vehicles_when_capacity_is_limited()
    {
        var jobs = new[] { Job(29.01, 41.08), Job(29.00, 41.04), Job(29.13, 40.99), Job(29.02, 41.11) };

        // Her araç en fazla 2 iş alabilir → 4 iş iki araca dağılmalı.
        var result = Optimize([Vehicle(maxTasks: 2), Vehicle(lon: 29.13, lat: 40.99, maxTasks: 2)], jobs);

        Assert.Multiple(() =>
        {
            Assert.That(result.Unassigned, Is.Empty);
            Assert.That(result.Routes, Has.Count.EqualTo(2));
            Assert.That(result.Routes.All(r => r.Stops.Count <= 2), Is.True, "Kapasite aşılmamalı.");
        });
    }

    [Test]
    public void Job_requiring_an_unavailable_skill_is_left_unassigned()
    {
        var result = Optimize(
            [Vehicle(skills: ["standart"])],
            [Job(29.01, 41.08, ["frigo"])]);

        Assert.That(result.Unassigned, Has.Count.EqualTo(1),
            "Gerekli beceriye sahip araç yoksa iş atanmamalı.");
    }

    [Test]
    public void Job_is_routed_to_the_vehicle_that_has_the_skill()
    {
        var plain = Vehicle(skills: ["standart"]);
        var refrigerated = Vehicle(lon: 29.20, lat: 41.20, skills: ["standart", "frigo"]);

        var result = Optimize([plain, refrigerated], [Job(29.01, 41.08, ["frigo"])]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Unassigned, Is.Empty);
            Assert.That(result.Routes, Has.Count.EqualTo(1));
            Assert.That(result.Routes[0].DriverId, Is.EqualTo(refrigerated.DriverId),
                "İş, beceriye sahip araca gitmeli — daha uzakta olsa bile.");
        });
    }

    [Test]
    public void Totals_are_consistent_with_the_legs()
    {
        var result = Optimize([Vehicle()], [Job(29.01, 41.08), Job(29.00, 41.04)]);
        var route = result.Routes[0];

        Assert.Multiple(() =>
        {
            Assert.That(route.TotalDistanceMeters,
                Is.EqualTo(route.Stops.Sum(s => s.DistanceFromPrevMeters)).Within(1),
                "Toplam mesafe bacakların toplamı olmalı.");
            Assert.That(route.TotalDistanceMeters, Is.GreaterThan(0));
            Assert.That(route.TotalDurationSeconds, Is.GreaterThan(0));
        });
    }
}
