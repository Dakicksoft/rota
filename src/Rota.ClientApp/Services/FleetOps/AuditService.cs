using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Denetim izi ──────────────────────────────────────────────────────────────
// İşlem tipi sunucudaki enum adıyla string olarak taşınır.
public sealed record AuditFieldChangeDto(string Field, string? OldValue, string? NewValue);

public sealed record AuditTrailDto(
    Guid Id, string AuditType, string AuditTypeLabel, string? TableName,
    Guid? UserId, string? UserName, DateTime DateTime,
    string? RecordId, int ChangedFieldCount, List<string> AffectedColumns);

public sealed record AuditTrailDetailDto(
    AuditTrailDto Summary, List<AuditFieldChangeDto> Changes, string? ErrorMessage);

public sealed class AuditService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<PagedResult<AuditTrailDto>?> GetAsync(
        string? tableName = null, string? auditType = null, DateTime? from = null,
        DateTime? to = null, int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        var url = $"/int/v1/audit?page={page}&pageSize={pageSize}"
                  + (string.IsNullOrWhiteSpace(tableName) ? "" : $"&tableName={Uri.EscapeDataString(tableName)}")
                  + (string.IsNullOrWhiteSpace(auditType) ? "" : $"&auditType={auditType}")
                  + (from is null ? "" : $"&from={from:O}")
                  + (to is null ? "" : $"&to={to:O}");

        return await Http.GetFromJsonAsync<PagedResult<AuditTrailDto>>(url, ct);
    }

    public async Task<List<string>?> GetTablesAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<string>>("/int/v1/audit/tables", ct);

    public async Task<AuditTrailDetailDto?> GetDetailAsync(Guid id, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<AuditTrailDetailDto>($"/int/v1/audit/{id}", ct);
}
