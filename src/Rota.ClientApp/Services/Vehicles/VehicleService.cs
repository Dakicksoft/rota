using System.Net;
using System.Net.Http.Json;

namespace Rota.ClientApp.Services.Vehicles;

public sealed record VehicleDto(
    Guid Id,
    string Name,
    string? PlateNumber,
    string Status,
    string? Make,
    string? Model,
    int? Year,
    string? Vin,
    double? Longitude,
    double? Latitude,
    DateTime? LocationUpdatedAt,
    // Ekipman ve soğuk zincir (Adım 7) — enum adlarıyla string olarak taşınır.
    string? Equipment = null,
    decimal? MinTemperatureC = null,
    decimal? MaxTemperatureC = null)
{
    /// <summary>Sunucudan gelen Türkçe karşılık.</summary>
    public string StatusLabel { get; init; } = "";
}

public sealed class PagedVehicles
{
    public List<VehicleDto> Items { get; set; } = new();
    public int TotalItems { get; set; }
    public int CurrentPage { get; set; }
    public int TotalPages { get; set; }
}

/// <summary>
/// Araç API'sinin ClientApp tarafı — projenin "manuel typed servis" desenine uygun
/// (adlandırılmış "apiservice" HttpClient + cookie auth handler + System.Net.Http.Json).
/// </summary>
public sealed class VehicleService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedVehicles?> GetVehiclesAsync(int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<PagedVehicles>($"/int/v1/vehicles?page={page}&pageSize={pageSize}", ct);

    public async Task<bool> CreateVehicleAsync(
        string name, string? plateNumber, string? make = null, string? model = null,
        int? year = null, string? vin = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            "/int/v1/vehicles", new { name, plateNumber, make, model, year, vin }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> UpdateVehicleAsync(
        Guid id, string name, string? plateNumber, string? make, string? model,
        int? year, string? vin, Guid? vendorId = null, CancellationToken ct = default)
    {
        var response = await Http.PutAsJsonAsync(
            $"/int/v1/vehicles/{id}",
            new { name, plateNumber, make, model, year, vin, vendorId }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>Durum enum adıyla gönderilir: <c>Available</c>, <c>Retired</c>…</summary>
    public async Task<bool> SetStatusAsync(Guid id, string status, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/vehicles/{id}/status", new { status }, ct);
        return response.IsSuccessStatusCode;
    }

    /// <summary>
    /// Siler. Geçmişi olan araçta sunucu 409 ve hangi kayıtların engellediğini söyleyen bir
    /// mesaj döndürüyor; mesaj olduğu gibi taşınıyor çünkü bunu yalnızca sunucu biliyor.
    /// </summary>
    public async Task<(bool Ok, string? Error)> DeleteVehicleAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.DeleteAsync($"/int/v1/vehicles/{id}", ct);

        if (response.IsSuccessStatusCode) return (true, null);

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            var problem = await response.Content.ReadFromJsonAsync<ErrorBody>(ct);
            return (false, problem?.Error ?? "Araç silinemedi.");
        }

        return (false, response.StatusCode == HttpStatusCode.NotFound
            ? "Araç bulunamadı."
            : "Araç silinemedi.");
    }

    private sealed record ErrorBody(string? Error);
}
