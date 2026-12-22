using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Sabit kıymet ve amortisman ───────────────────────────────────────────────
public sealed record FixedAssetDto(
    Guid Id, string PublicId, string Number, string Name, string Class, string ClassLabel,
    DateOnly AcquiredOn, long Cost, long SalvageValue, int UsefulLifeYears,
    string Method, string MethodLabel, long AccumulatedDepreciation, long BookValue,
    string Status, string StatusLabel, Guid? VehicleId, string? VehiclePlate,
    string AssetAccountCode, string ExpenseAccountCode,
    int? LastDepreciatedYear, int? LastDepreciatedMonth,
    DateOnly? DisposedOn, long? DisposalProceeds);

public sealed record DepreciationYearDto(
    int Year, long Amount, long Accumulated, long BookValue, int Months);

public sealed record AssetRegisterDto(
    long TotalCost, long TotalAccumulated, long TotalBookValue, int ActiveCount,
    int FullyDepreciatedCount, long MonthlyDepreciation, List<FixedAssetDto> Assets);

public sealed record DepreciationRunDto(
    int Year, int Month, int Processed, long TotalAmount, List<string> Skipped);

public sealed class AssetClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/ledger/assets";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<AssetRegisterDto?> GetRegisterAsync(
        string? status = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<AssetRegisterDto>(
            $"{Root}/" + (string.IsNullOrWhiteSpace(status) ? "" : $"?status={status}"), ct);

    public async Task<List<DepreciationYearDto>?> GetScheduleAsync(
        Guid assetId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<DepreciationYearDto>>($"{Root}/{assetId}/schedule", ct);

    public async Task<bool> CreateAsync(
        string name, string assetClass, DateOnly acquiredOn, long cost, int usefulLifeYears,
        string method, long salvageValue, bool postAcquisition, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync(Root + "/", new
        {
            name, @class = assetClass, acquiredOn, cost, usefulLifeYears, method,
            salvageValue, vehicleId = (Guid?)null, serialNumber = (string?)null,
            location = (string?)null, notes = (string?)null, postAcquisition,
        }, ct)).IsSuccessStatusCode;

    public async Task<DepreciationRunDto?> PreviewDepreciationAsync(
        int year, int month, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<DepreciationRunDto>(
            $"{Root}/depreciation?year={year}&month={month}", ct);

    public async Task<DepreciationRunDto?> PostDepreciationAsync(
        int year, int month, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"{Root}/depreciation?year={year}&month={month}", null, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<DepreciationRunDto>(ct)
            : null;
    }

    public async Task<string?> DisposeAsync(
        Guid assetId, DateOnly disposedOn, long proceeds, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"{Root}/{assetId}/dispose",
            new { disposedOn, proceeds, cashAccountCode = (string?)null }, ct);

        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem başarısız.";
    }
}
