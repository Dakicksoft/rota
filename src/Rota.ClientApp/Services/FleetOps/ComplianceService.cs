using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Araç ve sürücü belgeleri ─────────────────────────────────────────────────
public sealed record ComplianceDocumentDto(
    Guid Id, string PublicId, string HolderType, Guid HolderId, string HolderName,
    string Type, string TypeLabel, bool IsBlocking, string? DocumentNumber,
    string? IssuingAuthority, DateOnly IssuedOn, DateOnly? ExpiresOn, int? DaysToExpiry,
    string State, string StateLabel, Guid? FileId, string? Notes);

public sealed record DocumentStatusDto(
    string Type, string TypeLabel, string State, string StateLabel, bool IsBlocking,
    bool Blocks, DateOnly? ExpiresOn, int? DaysToExpiry, string? DocumentNumber);

public sealed record ReadinessDto(
    string HolderType, Guid HolderId, string HolderName, bool IsReady,
    string? Reason, List<DocumentStatusDto> Documents);

public sealed record DispatchCheckDto(
    bool IsReady, ReadinessDto? Vehicle, ReadinessDto? Driver, List<string> Reasons);

public sealed record ExpiringDocumentDto(
    Guid DocumentId, string HolderType, Guid HolderId, string HolderName,
    string Type, string TypeLabel, DateOnly? ExpiresOn, int? DaysToExpiry,
    bool IsBlocking, bool IsExpired);

public sealed record FleetComplianceDto(
    int ReadyVehicles, int BlockedVehicles, int ReadyDrivers, int BlockedDrivers,
    int ExpiredCount, int ExpiringCount, List<ExpiringDocumentDto> Expiring);

public sealed class ComplianceClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/compliance";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<FleetComplianceDto?> GetFleetAsync(
        int withinDays = 30, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<FleetComplianceDto>($"{Root}/fleet?withinDays={withinDays}", ct);

    public async Task<List<ComplianceDocumentDto>?> GetDocumentsAsync(
        string holderType, Guid holderId, bool includeArchived = false,
        CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<ComplianceDocumentDto>>(
            $"{Root}/documents?holderType={holderType}&holderId={holderId}"
            + $"&includeArchived={includeArchived.ToString().ToLowerInvariant()}", ct);

    public async Task<DispatchCheckDto?> CheckDispatchAsync(
        Guid? vehicleId, Guid? driverId, CancellationToken ct = default)
    {
        var url = $"{Root}/dispatch-check?"
                  + (vehicleId is { } v ? $"vehicleId={v}&" : "")
                  + (driverId is { } d ? $"driverId={d}" : "");

        return await Http.GetFromJsonAsync<DispatchCheckDto>(url, ct);
    }

    public async Task<bool> UpsertDocumentAsync(
        string holderType, Guid holderId, string type, DateOnly issuedOn, DateOnly? expiresOn,
        string? documentNumber, string? issuingAuthority, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/documents", new
        {
            holderType, holderId, type, issuedOn, expiresOn, documentNumber,
            issuingAuthority, fileId = (Guid?)null, notes = (string?)null,
        }, ct)).IsSuccessStatusCode;

    public async Task<bool> ArchiveDocumentAsync(Guid documentId, CancellationToken ct = default) =>
        (await Http.PostAsync($"{Root}/documents/{documentId}/archive", null, ct)).IsSuccessStatusCode;
}

// ── Çalışma-dinlenme süresi (AETR) ───────────────────────────────────────────
public sealed record ViolationDto(string Code, string Description, DateTime At);

public sealed record DrivingHoursDto(
    Guid DriverId, int ContinuousDrivingMinutes, int ShiftDrivingMinutes, int DailyLimitMinutes,
    int WeeklyDrivingMinutes, int FortnightDrivingMinutes, int ExtendedDaysThisWeek,
    int DutyWindowMinutes, int MinutesSinceWeeklyRest,
    bool BreakDue, bool DailyRestDue, bool CanDrive, DateTime? AvailableUntil,
    int MinutesUntilBreak, int MinutesUntilDailyLimit, int MinutesUntilWeeklyLimit,
    int MinutesUntilWeeklyRest, int MinutesRemaining,
    string? BlockReason, List<ViolationDto> Violations);

public sealed record DriverHoursDto(
    Guid DriverId, string DriverName, bool HasOpenRecord, bool OnDuty,
    string? CurrentActivity, string? CurrentActivityLabel, DrivingHoursDto Status);

public sealed record DutyRecordDto(
    Guid Id, Guid DriverId, string Activity, string ActivityLabel, DateTime StartedAt,
    DateTime? EndedAt, int Minutes, string Source, string SourceLabel, string? Notes);

public sealed class DrivingHoursClientService(IHttpClientFactory httpClientFactory)
{
    private const string Root = "/int/v1/driving-hours";

    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<DriverHoursDto>?> GetFleetAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<DriverHoursDto>>($"{Root}/fleet", ct);

    public async Task<List<DutyRecordDto>?> GetRecordsAsync(
        Guid driverId, DateTime from, DateTime to, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<DutyRecordDto>>(
            $"{Root}/{driverId}/records?from={from:O}&to={to:O}", ct);

    public async Task<bool> StartActivityAsync(
        Guid driverId, string activity, CancellationToken ct = default) =>
        (await Http.PostAsJsonAsync($"{Root}/{driverId}/start", new
        {
            activity, at = (DateTime?)null, vehicleId = (Guid?)null, manifestId = (Guid?)null,
        }, ct)).IsSuccessStatusCode;

    public async Task<bool> CloseActivityAsync(Guid driverId, CancellationToken ct = default) =>
        (await Http.PostAsync($"{Root}/{driverId}/close", null, ct)).IsSuccessStatusCode;
}
