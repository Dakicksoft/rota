using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Barkod ile teslim doğrulama ──────────────────────────────────────────────
// Aşama ve sonuç sunucudaki enum adlarıyla string olarak taşınır.
public sealed record ParcelScanDto(
    Guid Id, Guid OrderId, Guid? ParcelId, string? ParcelName, Guid? WaypointId,
    string Barcode, string ScanType, string ScanTypeLabel, string Result, string ResultLabel,
    DateTime ScannedAt, string? Note);

public sealed record ScanResultDto(
    string Result, string ResultLabel, string Message,
    Guid? ParcelId, string? ParcelName, int ScannedCount, int ExpectedCount);

public sealed record ScanReconciliationDto(
    int ExpectedCount, int ScannedCount, bool IsComplete,
    List<string> MissingParcels, List<string> ExtraBarcodes);

public sealed class ParcelScanService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<ScanResultDto?> ScanAsync(
        Guid orderId, string barcode, string scanType, Guid? waypointId = null,
        CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/orders/{orderId}/scans", new
        {
            barcode, scanType, waypointId, latitude = (double?)null, longitude = (double?)null,
        }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<ScanResultDto>(ct)
            : null;
    }

    public async Task<List<ParcelScanDto>?> GetScansAsync(Guid orderId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<ParcelScanDto>>($"/int/v1/orders/{orderId}/scans", ct);

    public async Task<ScanReconciliationDto?> GetReconciliationAsync(
        Guid orderId, Guid? waypointId = null, string scanType = "Delivery",
        CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<ScanReconciliationDto>(
            $"/int/v1/orders/{orderId}/scans/reconciliation?scanType={scanType}"
            + (waypointId is null ? "" : $"&waypointId={waypointId}"), ct);
}
