using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Rota.ClientApp.Services.FleetOps;

public sealed record ManifestDto(
    Guid Id, string PublicId, Guid? DriverId, Guid? VehicleId, string Status, int StopCount,
    double? TotalDistanceMeters, double? TotalDurationSeconds,
    DateTime? ScheduledDate, DateTime? StartedAt, DateTime? CompletedAt, DateTime? Created,
    ManifestLoadingDto? Loading = null);

/// <summary>Seferin en yeni yükleme planında kaç kalem araca yüklendi.</summary>
public sealed record ManifestLoadingDto(int LoadedCount, int TotalCount, DateTime? CompletedAt);

public sealed record ManifestStopDto(
    Guid Id, int Sequence, Guid? OrderId, Guid? PlaceId, string Status,
    DateTime? EstimatedArrival, DateTime? ActualArrival, double? DistanceFromPrevMeters,
    string StopType = "dropoff", string? PlaceName = null,
    double? Longitude = null, double? Latitude = null);

/// <summary>Haritaya çizilecek rota; geometri yoksa istemci durakları düz çizgiyle birleştirir.</summary>
public sealed record ManifestRouteDto(
    string? GeometryJson, double DistanceMeters, double DurationSeconds,
    int WaypointCount, bool IsRoadRoute);

public sealed record ManifestDetailDto(ManifestDto Manifest, IReadOnlyList<ManifestStopDto> Stops);

/// <summary>Elle sefer oluşturma sonucu — kapasite/ekipman uyarıları bilgilendirir, engellemez.</summary>
public sealed record ManifestCreateResult(bool Ok, Guid? Id, string? Error, IReadOnlyList<string> Warnings);

/// <summary>
/// Sefer planı (manifest) API'sinin istemci tarafı. Sefer, optimize edilmiş bir sürücü turudur:
/// duraklar teslim sırasındadır ve yük planlaması bu sırayı LIFO kısıtı olarak kullanır.
/// </summary>
public sealed class ManifestService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<ManifestDto>?> GetManifestsAsync(
        int page = 1, int pageSize = 50, string? status = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PagedResult<ManifestDto>>(
            $"/int/v1/manifests?page={page}&pageSize={pageSize}"
            + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={Uri.EscapeDataString(status)}"), ct);

    public async Task<ManifestDetailDto?> GetManifestAsync(Guid id, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<ManifestDetailDto>($"/int/v1/manifests/{id}", ct);

    /// <summary>Seferin harita rotası. Rotalama servisi erişilemezse geometri boş döner.</summary>
    public async Task<ManifestRouteDto?> GetRouteAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.GetAsync($"/int/v1/manifests/{id}/route", ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<ManifestRouteDto>(ct)
            : null;
    }

    /// <summary>Seçili siparişlerden, optimizasyona sokmadan sefer planı kurar (duraklar sipariş sırasında).</summary>
    public async Task<ManifestCreateResult> CreateAsync(
        Guid driverId, Guid? vehicleId, IReadOnlyList<Guid> orderIds,
        DateTime? scheduledDate = null, string? notes = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/manifests",
            new { driverId, vehicleId, orderIds, scheduledDate, notes }, ct);

        if (response.IsSuccessStatusCode)
        {
            var payload = await response.Content.ReadFromJsonAsync<CreatePayload>(ct);
            return new ManifestCreateResult(true, payload?.Id, null, payload?.Warnings ?? []);
        }

        return new ManifestCreateResult(
            false, null, await ReadErrorAsync(response, ct) ?? "Sefer oluşturulamadı.", []);
    }

    /// <summary>Taslak seferin sürücü/aracını değiştirir; sipariş atamaları da taşınır.</summary>
    public async Task<(bool Ok, string? Error)> ReassignAsync(
        Guid id, Guid driverId, Guid? vehicleId, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/manifests/{id}/assignment", new { driverId, vehicleId }, ct);

        if (response.IsSuccessStatusCode) return (true, null);
        return (false, await ReadErrorAsync(response, ct) ?? "Atama değiştirilemedi.");
    }

    /// <summary>Taslak seferin duraklarını verilen sırayla kaydeder; mesafeler yeniden hesaplanır.</summary>
    public async Task<(bool Ok, string? Error)> ReorderStopsAsync(
        Guid id, IReadOnlyList<Guid> stopIds, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/manifests/{id}/stops/order", new { stopIds }, ct);

        if (response.IsSuccessStatusCode) return (true, null);
        return (false, await ReadErrorAsync(response, ct) ?? "Sıra kaydedilemedi.");
    }

    /// <summary>Durağı işaretler: <c>arrived</c> | <c>completed</c> | <c>skipped</c>.</summary>
    public async Task<(bool Ok, string? Error)> MarkStopAsync(
        Guid stopId, string action, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            $"/int/v1/manifests/stops/{stopId}/mark", new { action }, ct);

        if (response.IsSuccessStatusCode) return (true, null);
        return (false, await ReadErrorAsync(response, ct) ?? "Durak işaretlenemedi.");
    }

    public async Task<bool> StartAsync(Guid id, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/manifests/{id}/start", null, ct)).IsSuccessStatusCode;

    public async Task<bool> CompleteAsync(Guid id, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/manifests/{id}/complete", null, ct)).IsSuccessStatusCode;

    public async Task<bool> CancelAsync(Guid id, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/manifests/{id}/cancel", null, ct)).IsSuccessStatusCode;

    private sealed record CreatePayload(Guid? Id, List<string>? Warnings);

    /// <summary>
    /// Hata gövdesini dayanıklı okur: 404 boş gövde döndürür (JSON okumak fırlatırdı),
    /// doğrulama hataları 400 ProblemDetails gelir ({error} değil) — hepsinden okunur bir
    /// mesaj çıkarılır.
    /// </summary>
    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
            return "Sefer bulunamadı — listeyi yenileyin.";

        try
        {
            if (await response.Content.ReadFromJsonAsync<JsonElement?>(ct) is not { } body)
                return null;

            if (body.ValueKind != JsonValueKind.Object) return null;

            if (body.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
                return error.GetString();

            // ProblemDetails: doğrulama sözlüğündeki ilk mesaj > detail > title.
            if (body.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                foreach (var property in errors.EnumerateObject())
                    if (property.Value.ValueKind == JsonValueKind.Array && property.Value.GetArrayLength() > 0)
                        return property.Value[0].GetString();

            if (body.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String)
                return detail.GetString();

            if (body.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String)
                return title.GetString();
        }
        catch (JsonException) { /* boş ya da JSON olmayan gövde */ }

        return null;
    }
}

// ── Konsolidasyon (Adım 3) ───────────────────────────────────────────────────
// Mod ve paylaştırma ölçüsü sunucudaki enum adlarıyla string olarak taşınır.
public sealed record ManifestOrderDto(
    Guid Id, Guid ManifestId, Guid OrderId, string OrderPublicId, string OrderStatus,
    int Sequence, double WeightKg, double VolumeM3, double Desi, double ChargeableWeightKg,
    int StopCount, long CostShare, decimal SharePercent, Guid? InvoiceId, string? Notes);

public sealed record ManifestLoadDto(
    Guid ManifestId, string Mode, string AllocationBasis, long LinehaulCost,
    double TotalWeightKg, double TotalVolumeM3, double TotalChargeableWeightKg, int OrderCount,
    double? VehicleMaxPayloadKg, double CapacityUsedPercent,
    IReadOnlyList<ManifestOrderDto> Orders);

public sealed record AllocationLineDto(
    Guid OrderId, string OrderPublicId, double BasisValue, long Amount, decimal Percent, bool IsInvoiced);

public sealed record AllocationSummaryDto(
    long TotalCost, string Basis, IReadOnlyList<AllocationLineDto> Lines);

public sealed record ConsolidationAddResult(
    bool Ok, string? Error, double TotalWeightKg, double CapacityUsedPercent, IReadOnlyList<string> Warnings);

public sealed class ConsolidationService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<ManifestLoadDto?> GetLoadAsync(Guid manifestId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<ManifestLoadDto>($"/int/v1/manifests/{manifestId}/load", ct);

    public async Task<ConsolidationAddResult> AddOrderAsync(
        Guid manifestId, Guid orderId, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/manifests/{manifestId}/orders?orderId={orderId}", null, ct);

        if (response.IsSuccessStatusCode)
        {
            var ok = await response.Content.ReadFromJsonAsync<AddPayload>(ct);
            return new ConsolidationAddResult(true, null,
                ok?.TotalWeightKg ?? 0, ok?.CapacityUsedPercent ?? 0, ok?.Warnings ?? []);
        }

        var error = await response.Content.ReadFromJsonAsync<ErrorPayload>(ct);
        return new ConsolidationAddResult(false, error?.Error ?? "Eklenemedi.", 0, 0, []);
    }

    public async Task<(bool Ok, string? Error)> RemoveOrderAsync(
        Guid manifestId, Guid orderId, CancellationToken ct = default)
    {
        var response = await Http.DeleteAsync($"/int/v1/manifests/{manifestId}/orders/{orderId}", ct);
        if (response.IsSuccessStatusCode) return (true, null);

        var error = await response.Content.ReadFromJsonAsync<ErrorPayload>(ct);
        return (false, error?.Error ?? "Çıkarılamadı.");
    }

    public async Task<bool> SetCostingAsync(
        Guid manifestId, long linehaulCost, string basis, string? mode = null,
        CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/manifests/{manifestId}/costing",
            new { linehaulCost, basis, mode }, ct)).IsSuccessStatusCode;

    public async Task<AllocationSummaryDto?> PreviewAllocationAsync(
        Guid manifestId, long? cost = null, string? basis = null, CancellationToken ct = default)
    {
        var url = $"/int/v1/manifests/{manifestId}/allocation/preview"
                  + (cost is null ? "" : $"?cost={cost}")
                  + (basis is null ? "" : (cost is null ? "?" : "&") + $"basis={basis}");

        var response = await Http.GetAsync(url, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<AllocationSummaryDto>(ct)
            : null;
    }

    public async Task<AllocationSummaryDto?> AllocateAsync(Guid manifestId, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/manifests/{manifestId}/allocation", null, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<AllocationSummaryDto>(ct)
            : null;
    }

    private sealed record AddPayload(Guid? Id, double TotalWeightKg, double CapacityUsedPercent, List<string>? Warnings);
    private sealed record ErrorPayload(string? Error);
}
