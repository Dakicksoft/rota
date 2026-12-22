using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Bakım ────────────────────────────────────────────────────────────────────
public sealed record MaintenanceDto(
    Guid Id, string PublicId, Guid? VehicleId, string Title, string? Type, string Status,
    long LaborCost, long PartsCost, long TotalCost, string Currency,
    DateTime? ScheduledAt, DateTime? CompletedAt, DateTime? Created,
    string? Description = null, double? Odometer = null);

public sealed class MaintenanceService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<MaintenanceDto>?> GetMaintenancesAsync(
        int page = 1, int pageSize = 50, string? status = null, Guid? vehicleId = null,
        CancellationToken ct = default)
    {
        var url = $"/int/v1/maintenances?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={Uri.EscapeDataString(status)}")
                  + (vehicleId is null ? "" : $"&vehicleId={vehicleId}");
        return await Http.GetFromJsonAsync<PagedResult<MaintenanceDto>>(url, ct);
    }

    /// <summary>Tutarlar kuruş cinsindendir (Money kararıyla aynı).</summary>
    public async Task<bool> CreateAsync(
        string title, Guid? vehicleId, string? type, long laborCost, long partsCost,
        DateTime? scheduledAt, string? description = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/maintenances",
            new { title, vehicleId, type, laborCost, partsCost, scheduledAt, description, currency = "TRY" }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateStatusAsync(Guid id, string status, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"/int/v1/maintenances/{id}/status", new { status }, ct)).IsSuccessStatusCode;

    /// <summary>Kaydı düzeltir. Toplam maliyet sunucuda yeniden hesaplanır, durum değişmez.</summary>
    public async Task<bool> UpdateAsync(
        Guid id, string title, Guid? vehicleId, string? type, long laborCost, long partsCost,
        DateTime? scheduledAt, string? description = null, double? odometer = null,
        CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/maintenances/{id}",
            new { title, vehicleId, type, laborCost, partsCost, scheduledAt, description, odometer }, ct))
            .IsSuccessStatusCode;

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/maintenances/{id}", ct)).IsSuccessStatusCode;
}

// ── Hizmet alanları ve bölgeler ──────────────────────────────────────────────
public sealed record ServiceAreaDto(
    Guid Id, string PublicId, string Name, string? Type, string? Country, Guid? ParentId,
    string? Color, string? StrokeColor, string Status, double[][][]? Border, DateTime? Created);

public sealed record ZoneDto(
    Guid Id, string PublicId, Guid ServiceAreaId, string Name, string? Description,
    string? Color, string? StrokeColor, string Status, double[][]? Border, DateTime? Created);

public sealed class ServiceAreaService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<ServiceAreaDto>?> GetServiceAreasAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<ServiceAreaDto>>("/int/v1/service-areas", ct);

    /// <summary>
    /// Sınır çokgen halkaları olarak verilir: <c>[poligon][nokta][lon, lat]</c>. Halkanın
    /// kapatılması sunucuda yapılır.
    /// </summary>
    public async Task<bool> CreateServiceAreaAsync(
        string name, string? type, string? country, double[][][]? border,
        string? color = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/service-areas",
            new { name, type, country, border, color }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateServiceAreaAsync(
        Guid id, string name, string? color = null, string? strokeColor = null, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/service-areas/{id}",
            new { name, color, strokeColor }, ct)).IsSuccessStatusCode;

    public async Task<bool> SetServiceAreaStatusAsync(Guid id, string status, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"/int/v1/service-areas/{id}/status", new { status }, ct)).IsSuccessStatusCode;

    /// <summary>
    /// Siler. Alt bölgesi ya da fiyat tanımı olan alan 409 döner; mesaj hangi kaydın
    /// engellediğini söylüyor, o yüzden olduğu gibi taşınıyor.
    /// </summary>
    public async Task<(bool Ok, string? Error)> DeleteServiceAreaAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.DeleteAsync($"/int/v1/service-areas/{id}", ct);

        if (response.IsSuccessStatusCode) return (true, null);

        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
            return (false, problem?.GetValueOrDefault("error") ?? "Hizmet alanı silinemedi.");
        }

        return (false, "Hizmet alanı silinemedi.");
    }

    public async Task<List<ZoneDto>?> GetZonesAsync(Guid? serviceAreaId = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<ZoneDto>>(
            "/int/v1/zones" + (serviceAreaId is null ? "" : $"?serviceAreaId={serviceAreaId}"), ct);

    /// <summary>Bölge sınırı tek halkadır: <c>[nokta][lon, lat]</c>.</summary>
    public async Task<bool> CreateZoneAsync(
        Guid serviceAreaId, string name, double[][]? border, string? description = null,
        string? color = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/zones",
            new { serviceAreaId, name, border, description, color }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteZoneAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/zones/{id}", ct)).IsSuccessStatusCode;
}

// ── Sipariş akışı yapılandırması ─────────────────────────────────────────────
public sealed record OrderConfigDto(
    Guid Id, string PublicId, string Name, string Key, string? Namespace, string Status,
    int Version, bool CoreService, string? Flow, string? Entities, string? Tags, DateTime? Created);

public sealed class OrderConfigService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<OrderConfigDto>?> GetConfigsAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<OrderConfigDto>>("/int/v1/order-configs", ct);

    /// <summary><paramref name="flow"/> akış JSON'udur; boş bırakılırsa sunucu varsayılanı kullanır.</summary>
    public async Task<bool> CreateAsync(
        string name, string key, string? flow, string? tags = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/order-configs",
            new { name, key, flow, tags }, ct);
        return response.IsSuccessStatusCode;
    }
}

// ── Geri bildirim ────────────────────────────────────────────────────────────
// Tür ve durum sunucudaki enum adlarıyla (Suggestion/Request/BugReport/Other,
// New/InReview/Resolved) string olarak taşınır — sayısal değere bağlanmaz.
public sealed record FeedbackDto(
    Guid Id, string PublicId, string Type, string Status, string Subject, string Message,
    string? PageUrl, string? Response, DateTime? ResolvedAt, DateTime? Created, Guid? CreatedBy);

public sealed class FeedbackService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<FeedbackDto>?> GetFeedbacksAsync(
        int page = 1, int pageSize = 50, string? status = null, string? type = null,
        CancellationToken ct = default)
    {
        var url = $"/int/v1/feedback?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={Uri.EscapeDataString(status)}")
                  + (string.IsNullOrWhiteSpace(type) ? "" : $"&type={Uri.EscapeDataString(type)}");
        return await Http.GetFromJsonAsync<PagedResult<FeedbackDto>>(url, ct);
    }

    public async Task<bool> CreateAsync(
        string type, string subject, string message, string? pageUrl = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/feedback",
            new { type, subject, message, pageUrl }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateStatusAsync(
        Guid id, string status, string? response = null, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"/int/v1/feedback/{id}/status", new { status, response }, ct))
            .IsSuccessStatusCode;
}

// ── Dosyalar ─────────────────────────────────────────────────────────────────
public sealed record StoredFileDto(
    Guid Id, string OriginalName, string ContentType, long Size, string Type, string Url,
    string? Caption, DateTime? Created);

public sealed class FileClientService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<StoredFileDto>?> GetFilesAsync(string? type = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<StoredFileDto>>(
            "/int/v1/files" + (string.IsNullOrWhiteSpace(type) ? "" : $"?type={Uri.EscapeDataString(type)}"), ct);

    /// <summary>
    /// Çok parçalı yükleme. Yüklenen dosyayı döndürür; başarısızlıkta sunucunun
    /// gerekçesini <paramref name="error"/> ile verir — "yükleme başarısız" demek
    /// kullanıcının dosyayı küçültmesi mi tür değiştirmesi mi gerektiğini söylemez.
    /// </summary>
    public async Task<(StoredFileDto? File, string? Error)> UploadAsync(
        Stream content, string fileName, string? type = null, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var file = new StreamContent(content);
        form.Add(file, "file", fileName);

        // Tür sorgu dizesinde: uç onu query parametresi olarak bağlıyor, form alanı
        // olarak gönderilse sessizce yok sayılırdı.
        var url = "/int/v1/files"
                  + (string.IsNullOrWhiteSpace(type) ? "" : $"?type={Uri.EscapeDataString(type)}");

        var response = await Http.PostAsync(url, form, ct);

        if (response.IsSuccessStatusCode)
            return (await response.Content.ReadFromJsonAsync<StoredFileDto>(ct), null);

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return (null, problem?.GetValueOrDefault("error") ?? "Dosya yüklenemedi.");
    }

    /// <summary>Yüklenmiş dosyayı bir kayda bağlar; uç yolu çağırana ait.</summary>
    public async Task<string?> AttachAsync(string route, Guid fileId, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(route, new { fileId }, ct);
        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "Dosya kayda bağlanamadı.";
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/files/{id}", ct)).IsSuccessStatusCode;

    // İndirme bağlantısı burada değil: tarayıcının izlediği mutlak adresleri
    // Services.ApiLinkService kuruyor. Bu servis HTTP çağrılarından sorumlu ve onun
    // adresleri HttpClient'ın tabanına göre çözülüyor — ikisi farklı kurallara tabi.
}

// ── Randevu ve gecikme (Adım 4) ──────────────────────────────────────────────
// Sebep, sorumlu ve randevu tipi sunucudaki enum adlarıyla string olarak taşınır.
public sealed record WaypointDelayDto(
    Guid Id, string PublicId, Guid WaypointId, Guid? OrderId, string? OrderPublicId,
    int Sequence, string? PlaceName, DateTime PlannedAt, DateTime ActualAt, int MinutesLate,
    string Reason, string FaultParty, bool IsFaultConfirmed, bool IsDisputed,
    string? Description, DateTime DeterminedAt);

public sealed record DelayStatisticsDto(
    int TotalStops, int OnTimeStops, int LateStops, int TotalMinutesLate,
    double OnTimePercent, Dictionary<string, int> ByFault);

public sealed record DelayEvaluationDto(int Created, int Updated, int Cleared, int TotalMinutesLate);

public sealed class DelayService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<WaypointDelayDto>?> GetOpenAsync(int limit = 50, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<WaypointDelayDto>>($"/int/v1/delays/open?limit={limit}", ct);

    public async Task<List<WaypointDelayDto>?> GetForOrderAsync(Guid orderId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<WaypointDelayDto>>($"/int/v1/orders/{orderId}/delays", ct);

    public async Task<DelayStatisticsDto?> GetStatisticsAsync(
        DateTime from, DateTime to, Guid? vendorId = null, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<DelayStatisticsDto>(
            $"/int/v1/delays/statistics?from={from:O}&to={to:O}"
            + (vendorId is null ? "" : $"&vendorId={vendorId}"), ct);

    public async Task<DelayEvaluationDto?> EvaluateAsync(Guid orderId, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/orders/{orderId}/delays/evaluate", null, ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<DelayEvaluationDto>(ct)
            : null;
    }

    public async Task<bool> AssignFaultAsync(
        Guid id, string? faultParty, string? reason = null, string? description = null,
        CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/delays/{id}/fault",
            new { faultParty, reason, description }, ct)).IsSuccessStatusCode;

    public async Task<bool> SetDisputedAsync(Guid id, bool disputed, CancellationToken ct = default) =>
        (await Http.PutAsync($"/int/v1/delays/{id}/disputed?disputed={(disputed ? "true" : "false")}", null, ct))
            .IsSuccessStatusCode;

    // ── Durak randevusu ve zaman damgaları ───────────────────────────────────
    public async Task<bool> SetAppointmentAsync(
        Guid waypointId, string type, DateTime? from, DateTime? to, int flexMinutes,
        string? dockCode = null, string? reference = null, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/waypoints/{waypointId}/appointment",
            new { type, from, to, flexMinutes, dockCode, reference }, ct)).IsSuccessStatusCode;

    public async Task<bool> MarkArrivedAsync(Guid waypointId, DateTime? at = null, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/waypoints/{waypointId}/arrived"
            + (at is null ? "" : $"?at={at:O}"), null, ct)).IsSuccessStatusCode;

    public async Task<bool> MarkDepartedAsync(Guid waypointId, DateTime? at = null, CancellationToken ct = default) =>
        (await Http.PostAsync($"/int/v1/waypoints/{waypointId}/departed"
            + (at is null ? "" : $"?at={at:O}"), null, ct)).IsSuccessStatusCode;
}

// ── Ekipman ve soğuk zincir (Adım 7) ─────────────────────────────────────────
// Ekipman ve rejim sunucudaki enum adlarıyla string olarak taşınır.
public sealed record EquipmentMatchDto(
    Guid VehicleId, string? PlateNumber, string? Name, string? Equipment,
    decimal? MinTemperatureC, decimal? MaxTemperatureC,
    bool IsCompatible, IReadOnlyList<string> Issues);

public sealed class EquipmentService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<(bool Ok, string? Error)> SetVehicleEquipmentAsync(
        Guid vehicleId, string? equipment, decimal? minTemperatureC, decimal? maxTemperatureC,
        bool hasMultiTemperature = false, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync($"/int/v1/vehicles/{vehicleId}/equipment",
            new { equipment, minTemperatureC, maxTemperatureC, hasMultiTemperature }, ct);

        if (response.IsSuccessStatusCode) return (true, null);
        var error = await response.Content.ReadFromJsonAsync<ErrorPayload>(ct);
        return (false, error?.Error ?? "Kaydedilemedi.");
    }

    public async Task<(bool Ok, string? Error)> SetOrderRequirementsAsync(
        Guid orderId, string? requiredEquipment, string regime,
        decimal? minTemperatureC = null, decimal? maxTemperatureC = null, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync($"/int/v1/orders/{orderId}/requirements",
            new { requiredEquipment, regime, minTemperatureC, maxTemperatureC }, ct);

        if (response.IsSuccessStatusCode) return (true, null);
        var error = await response.Content.ReadFromJsonAsync<ErrorPayload>(ct);
        return (false, error?.Error ?? "Kaydedilemedi.");
    }

    public async Task<List<EquipmentMatchDto>?> FindSuitableVehiclesAsync(
        Guid orderId, bool compatibleOnly = false, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<EquipmentMatchDto>>(
            $"/int/v1/orders/{orderId}/suitable-vehicles?compatibleOnly={(compatibleOnly ? "true" : "false")}", ct);

    private sealed record ErrorPayload(string? Error);
}
