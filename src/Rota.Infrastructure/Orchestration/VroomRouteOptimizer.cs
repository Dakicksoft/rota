using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Rota.Application.Common.Interfaces;

namespace Rota.Infrastructure.Orchestration;

/// <summary>
/// VROOM (Vehicle Routing Open-source Optimization Machine) tabanlı optimizasyon. Guid↔int indeks ve
/// string↔int yetenek eşlemesi yapar, VROOM'a POST eder, sonucu <see cref="OptimizationResult"/>'a çevirir.
/// Yapısal implementasyon — canlı doğrulama bir VROOM sunucusu ister.
/// </summary>
public sealed class VroomRouteOptimizer(HttpClient http) : IRouteOptimizer
{
    public string Provider => "vroom";

    public async Task<OptimizationResult> OptimizeAsync(
        IReadOnlyList<OptimizerVehicle> vehicles, IReadOnlyList<OptimizerJob> jobs, CancellationToken cancellationToken = default)
    {
        var skillIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int SkillId(string s)
        {
            if (!skillIds.TryGetValue(s, out var id)) { id = skillIds.Count + 1; skillIds[s] = id; }
            return id;
        }

        var request = new VroomRequest
        {
            Vehicles = vehicles.Select((v, i) => new VroomVehicle
            {
                Id = i + 1,
                Start = [v.StartLongitude, v.StartLatitude],
                Capacity = v.MaxTasks is { } m ? [m] : null,
                Skills = v.Skills?.Select(SkillId).ToList(),
            }).ToList(),
            Jobs = jobs.Select((j, i) => new VroomJob
            {
                Id = i + 1,
                Location = [j.Longitude, j.Latitude],
                Service = j.ServiceSeconds,
                Delivery = [1],
                Skills = j.RequiredSkills?.Select(SkillId).ToList(),
            }).ToList(),
        };

        var httpResponse = await http.PostAsJsonAsync("", request, cancellationToken);
        httpResponse.EnsureSuccessStatusCode();
        var response = await httpResponse.Content.ReadFromJsonAsync<VroomResponse>(cancellationToken);

        var routes = new List<OptimizedRoute>();
        foreach (var route in response?.Routes ?? [])
        {
            if (route.Vehicle < 1 || route.Vehicle > vehicles.Count) continue;
            var vehicle = vehicles[route.Vehicle - 1];

            var stops = new List<OptimizedStop>();
            var seq = 1;
            double prevDistance = 0, prevDuration = 0;
            foreach (var step in route.Steps ?? [])
            {
                if (step.Type != "job" || step.Job is not { } jobIndex || jobIndex < 1 || jobIndex > jobs.Count)
                    continue;
                stops.Add(new OptimizedStop(
                    jobs[jobIndex - 1].OrderId, seq++,
                    Math.Max(0, step.Distance - prevDistance), Math.Max(0, step.Duration - prevDuration)));
                prevDistance = step.Distance;
                prevDuration = step.Duration;
            }

            routes.Add(new OptimizedRoute(vehicle.DriverId, vehicle.VehicleId, stops, route.Distance, route.Duration));
        }

        var unassigned = (response?.Unassigned ?? [])
            .Where(u => u.Id >= 1 && u.Id <= jobs.Count)
            .Select(u => jobs[u.Id - 1].OrderId)
            .ToList();

        return new OptimizationResult(routes, unassigned);
    }

    private sealed class VroomRequest
    {
        [JsonPropertyName("vehicles")] public List<VroomVehicle> Vehicles { get; set; } = [];
        [JsonPropertyName("jobs")] public List<VroomJob> Jobs { get; set; } = [];
    }

    private sealed class VroomVehicle
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("start")] public double[]? Start { get; set; }
        [JsonPropertyName("capacity")] public int[]? Capacity { get; set; }
        [JsonPropertyName("skills")] public List<int>? Skills { get; set; }
    }

    private sealed class VroomJob
    {
        [JsonPropertyName("id")] public int Id { get; set; }
        [JsonPropertyName("location")] public double[]? Location { get; set; }
        [JsonPropertyName("service")] public int Service { get; set; }
        [JsonPropertyName("delivery")] public int[]? Delivery { get; set; }
        [JsonPropertyName("skills")] public List<int>? Skills { get; set; }
    }

    private sealed class VroomResponse
    {
        [JsonPropertyName("routes")] public List<VroomRouteDto>? Routes { get; set; }
        [JsonPropertyName("unassigned")] public List<VroomUnassigned>? Unassigned { get; set; }
    }

    private sealed class VroomRouteDto
    {
        [JsonPropertyName("vehicle")] public int Vehicle { get; set; }
        [JsonPropertyName("distance")] public double Distance { get; set; }
        [JsonPropertyName("duration")] public double Duration { get; set; }
        [JsonPropertyName("steps")] public List<VroomStep>? Steps { get; set; }
    }

    private sealed class VroomStep
    {
        [JsonPropertyName("type")] public string? Type { get; set; }
        [JsonPropertyName("job")] public int? Job { get; set; }
        [JsonPropertyName("distance")] public double Distance { get; set; }
        [JsonPropertyName("duration")] public double Duration { get; set; }
    }

    private sealed class VroomUnassigned
    {
        [JsonPropertyName("id")] public int Id { get; set; }
    }
}
