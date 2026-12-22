using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Sevkiyat istisnası ───────────────────────────────────────────────────────
// Tip, durum ve sorumlu sunucudaki enum adlarıyla string olarak taşınır.
public sealed record ShipmentExceptionDto(
    Guid Id, string PublicId, Guid OrderId, string? OrderPublicId, Guid? WaypointId, Guid? ParcelId,
    string Type, string TypeLabel, string Status, string FaultParty, bool IsFaultConfirmed,
    string Description, int? AffectedQuantity, long? ClaimAmount, long? SettledAmount,
    long UnrecoveredAmount, Guid? EvidenceFileId, string? EdiReasonCode, DateTime OccurredAt,
    string? ResolutionNote, DateTime? ResolvedAt, DateTime? Created);

public sealed record ShipmentExceptionSummaryDto(
    int Open, int UnderReview, int ResolvedThisMonth,
    long ClaimedTotal, long SettledTotal, long UnrecoveredTotal,
    Dictionary<string, int> ByType, Dictionary<string, int> ByFault);

public sealed class ShipmentExceptionService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<ShipmentExceptionDto>?> GetAsync(
        string? status = null, string? type = null, string? faultParty = null,
        bool openOnly = false, int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        var url = $"/int/v1/shipment-exceptions?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(status) ? "" : $"&status={status}")
                  + (string.IsNullOrWhiteSpace(type) ? "" : $"&type={type}")
                  + (string.IsNullOrWhiteSpace(faultParty) ? "" : $"&faultParty={faultParty}")
                  + (openOnly ? "&openOnly=true" : "");

        return await Http.GetFromJsonAsync<PagedResult<ShipmentExceptionDto>>(url, ct);
    }

    public async Task<ShipmentExceptionSummaryDto?> GetSummaryAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<ShipmentExceptionSummaryDto>(
            "/int/v1/shipment-exceptions/summary", ct);

    public async Task<bool> ReportAsync(
        Guid orderId, string type, string description, int? affectedQuantity, long? claimAmount,
        string? ediReasonCode = null, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync("/int/v1/shipment-exceptions", new
        {
            orderId, type, description, occurredAt = (DateTime?)null,
            waypointId = (Guid?)null, parcelId = (Guid?)null,
            affectedQuantity, claimAmount, evidenceFileId = (Guid?)null, ediReasonCode,
        }, ct)).IsSuccessStatusCode;

    public async Task<bool> AssignFaultAsync(Guid id, string faultParty, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/shipment-exceptions/{id}/fault",
            new { faultParty }, ct)).IsSuccessStatusCode;

    public async Task<bool> UpdateClaimAsync(
        Guid id, long? claimAmount, string? ediReasonCode, CancellationToken ct = default) =>
        (await Http.PutAsJsonAsync($"/int/v1/shipment-exceptions/{id}/claim",
            new { claimAmount, evidenceFileId = (Guid?)null, ediReasonCode }, ct)).IsSuccessStatusCode;

    public async Task<bool> ResolveAsync(
        Guid id, long settledAmount, string? note, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"/int/v1/shipment-exceptions/{id}/resolve",
            new { settledAmount, note }, ct)).IsSuccessStatusCode;

    public async Task<bool> RejectAsync(Guid id, string reason, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"/int/v1/shipment-exceptions/{id}/reject",
            new { reason }, ct)).IsSuccessStatusCode;
}
