using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Infrastructure.Orchestration;

namespace Rota.Tests.Orchestration;

[TestFixture]
public sealed class GreedyRouteOptimizerTests
{
    private readonly GreedyRouteOptimizer _optimizer = new();

    private static OptimizerVehicle Vehicle(double lon, double lat, int? maxTasks = null, string[]? skills = null)
        => new(Guid.CreateVersion7(), null, lon, lat, maxTasks, skills);

    private static OptimizerJob Job(double lon, double lat, string[]? skills = null)
        => new(Guid.CreateVersion7(), lon, lat, 0, skills);

    [Test]
    public async Task Single_vehicle_gets_all_jobs_in_nearest_neighbor_order()
    {
        var v = Vehicle(0, 0);
        var near = Job(0, 0.01);
        var mid = Job(0, 0.02);
        var far = Job(0, 0.03);

        var result = await _optimizer.OptimizeAsync([v], [far, near, mid]);

        Assert.That(result.Routes, Has.Count.EqualTo(1));
        var stops = result.Routes[0].Stops;
        Assert.Multiple(() =>
        {
            Assert.That(result.Unassigned, Is.Empty);
            Assert.That(stops.Select(s => s.OrderId), Is.EqualTo(new[] { near.OrderId, mid.OrderId, far.OrderId }));
            Assert.That(result.Routes[0].TotalDistanceMeters, Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task Max_tasks_leaves_excess_unassigned()
    {
        var v = Vehicle(0, 0, maxTasks: 2);
        var result = await _optimizer.OptimizeAsync([v], [Job(0, 0.01), Job(0, 0.02), Job(0, 0.03)]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Routes[0].Stops, Has.Count.EqualTo(2));
            Assert.That(result.Unassigned, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Skill_mismatch_leaves_job_unassigned()
    {
        var plain = Vehicle(0, 0);
        var coldJob = Job(0, 0.01, skills: ["cold-chain"]);

        var noMatch = await _optimizer.OptimizeAsync([plain], [coldJob]);
        Assert.That(noMatch.Unassigned, Does.Contain(coldJob.OrderId));

        var coldVehicle = Vehicle(0, 0, skills: ["cold-chain", "fragile"]);
        var match = await _optimizer.OptimizeAsync([coldVehicle], [coldJob]);
        Assert.That(match.Routes.SelectMany(r => r.Stops).Select(s => s.OrderId), Does.Contain(coldJob.OrderId));
    }

    [Test]
    public async Task Jobs_go_to_the_nearest_vehicle()
    {
        var a = Vehicle(0, 0);
        var b = Vehicle(1, 1);
        var nearA = Job(0, 0.01);
        var nearB = Job(1, 1.01);

        var result = await _optimizer.OptimizeAsync([a, b], [nearA, nearB]);
        var routeA = result.Routes.First(r => r.DriverId == a.DriverId);
        var routeB = result.Routes.First(r => r.DriverId == b.DriverId);

        Assert.Multiple(() =>
        {
            Assert.That(routeA.Stops.Select(s => s.OrderId), Does.Contain(nearA.OrderId));
            Assert.That(routeB.Stops.Select(s => s.OrderId), Does.Contain(nearB.OrderId));
        });
    }
}

[TestFixture]
public sealed class ManifestEntityTests
{
    [Test]
    public void Manifest_lifecycle_transitions()
    {
        var m = Manifest.Create(Guid.CreateVersion7(), null, stopCount: 3);
        Assert.That(m.Status, Is.EqualTo("draft"));
        m.Start(DateTime.UtcNow);
        Assert.That(m.Status, Is.EqualTo("in_progress"));
        m.Complete(DateTime.UtcNow);
        Assert.Multiple(() =>
        {
            Assert.That(m.Status, Is.EqualTo("completed"));
            Assert.That(m.PublicId, Does.StartWith("manifest_"));
            Assert.That(m.CompletedAt, Is.Not.Null);
        });
    }

    [Test]
    public void Stop_marks_update_status()
    {
        var s = ManifestStop.Create(Guid.CreateVersion7(), 1, orderId: Guid.CreateVersion7());
        Assert.That(s.Status, Is.EqualTo("pending"));
        s.MarkArrived(DateTime.UtcNow);
        Assert.Multiple(() =>
        {
            Assert.That(s.Status, Is.EqualTo("arrived"));
            Assert.That(s.ActualArrival, Is.Not.Null);
        });
        s.MarkCompleted();
        Assert.That(s.Status, Is.EqualTo("completed"));
    }
}
