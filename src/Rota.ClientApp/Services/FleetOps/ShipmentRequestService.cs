using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

public sealed record ShipmentRequestDto(
    Guid Id, string PublicId, string Status, string StatusLabel,
    Guid CustomerId, string CustomerName,
    string PickupAddress, string DropoffAddress, string CargoDescription,
    string? PickupContact, string? DropoffContact,
    DateTime? RequestedPickupAt, double? WeightKg, int? PieceCount,
    string? Notes, string? RejectionReason, Guid? OrderId,
    DateTime? Created, DateTime? ReviewedAt);

public sealed record PagedRequests(
    List<ShipmentRequestDto> Items, int CurrentPage, int TotalItems, int TotalPages);

/// <summary>Portaldan gelen müşteri taleplerinin konsol tarafı.</summary>
public sealed class ShipmentRequestService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    /// <summary>Müşteri taleplerini sayfa sayfa getirir.</summary>
    /// <param name="status">Boş bırakılırsa tüm durumlar döner.</param>
    public async Task<PagedRequests?> GetAsync(string? status = "Pending", int page = 1, CancellationToken ct = default)
    {
        var query = $"?page={page}&pageSize=20" + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={status}");
        return await Http.GetFromJsonAsync<PagedRequests>($"/int/v1/shipment-requests{query}", ct);
    }

    /// <summary>Tek talep — sipariş oluşturma ekranı formu bununla dolduruyor. Yoksa null.</summary>
    public async Task<ShipmentRequestDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        try
        {
            var response = await Http.GetAsync($"/int/v1/shipment-requests/{id}", ct);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<ShipmentRequestDto>(ct)
                : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    public async Task<int> GetPendingCountAsync(CancellationToken ct = default)
    {
        var payload = await Http.GetFromJsonAsync<CountPayload>("/int/v1/shipment-requests/pending-count", ct);
        return payload?.Count ?? 0;
    }

    public async Task<string?> LinkToOrderAsync(Guid id, Guid orderId, CancellationToken ct = default) =>
        await PostAsync($"/int/v1/shipment-requests/{id}/link-order", new { orderId }, ct);

    public async Task<string?> RejectAsync(Guid id, string reason, CancellationToken ct = default) =>
        await PostAsync($"/int/v1/shipment-requests/{id}/reject", new { reason }, ct);

    /// <summary>Başarılıysa null; değilse sunucunun gerekçesi.</summary>
    private async Task<string?> PostAsync(string path, object body, CancellationToken ct)
    {
        var response = await Http.PostAsJsonAsync(path, body, ct);

        if (response.IsSuccessStatusCode) return null;

        try
        {
            var payload = await response.Content.ReadFromJsonAsync<ErrorPayload>(ct);
            return payload?.Error ?? "İşlem tamamlanamadı.";
        }
        catch
        {
            return "İşlem tamamlanamadı.";
        }
    }

    private sealed record CountPayload(int Count);

    private sealed record ErrorPayload(string? Error);
}
