using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

/// <summary>Kod rengi seçmek, karşılık göstermek için — ikisi birlikte taşınıyor.</summary>
public sealed record OrderStatusCountDto(string Status, string StatusLabel, int Count);

public sealed record AnalyticsOverviewDto(
    int TotalOrders, List<OrderStatusCountDto> OrdersByStatus, int ActiveOrders,
    int Drivers, int OnlineDrivers, int Vehicles);

/// <summary>Yeni şirketin ilk teslimata kadarki adımlarının durumu.</summary>
public sealed record SetupStatusDto(
    bool HasVehicle, bool HasDriver, bool HasPlace, bool HasServiceRate, bool HasOrder)
{
    public int CompletedSteps =>
        (HasVehicle ? 1 : 0) + (HasDriver ? 1 : 0) + (HasPlace ? 1 : 0) +
        (HasServiceRate ? 1 : 0) + (HasOrder ? 1 : 0);

    public int TotalSteps => 5;

    public bool IsComplete => CompletedSteps == TotalSteps;
}

/// <summary>Analitik özet API'sinin ClientApp tarafı.</summary>
public sealed class AnalyticsService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<AnalyticsOverviewDto?> GetOverviewAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<AnalyticsOverviewDto>("/int/v1/analytics/overview", ct);

    public async Task<SetupStatusDto?> GetSetupStatusAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<SetupStatusDto>("/int/v1/analytics/setup-status", ct);
}
