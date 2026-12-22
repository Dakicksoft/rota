using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── API anahtarları ──────────────────────────────────────────────────────────
public sealed record ApiKeyDto(
    Guid Id, string Name, string Prefix, string Environment, string Role,
    DateTime? LastUsedAt, DateTime? ExpiresAt, bool IsActive, DateTime? Created);

public sealed record CreateApiKeyResult(Guid Id, string Name, string Prefix, string Key, string Role, string Environment);

public sealed class ApiKeyClientService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<ApiKeyDto>?> GetApiKeysAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<ApiKeyDto>>("/int/v1/api-keys", ct);

    public async Task<CreateApiKeyResult?> CreateApiKeyAsync(string name, string environment, string role, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/api-keys", new { name, environment, role }, ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<CreateApiKeyResult>(ct) : null;
    }

    public async Task<bool> RevokeAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.DeleteAsync($"/int/v1/api-keys/{id}", ct);
        return response.IsSuccessStatusCode;
    }
}

// ── IAM (roller & izinler) ───────────────────────────────────────────────────
public sealed record RoleDto(Guid Id, string Name, string? DisplayName, string? Description, bool IsSystem, List<string> Permissions);
public sealed record PermissionCatalogDto(string Name, string Service, string Action, string Resource, string? Description);

public sealed class IamClientService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<RoleDto>?> GetRolesAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<RoleDto>>("/int/v1/iam/roles", ct);

    public async Task<List<PermissionCatalogDto>?> GetPermissionsAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<PermissionCatalogDto>>("/int/v1/iam/permissions", ct);

    public async Task<List<string>?> GetMyPermissionsAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<string>>("/int/v1/iam/permissions/mine", ct);

    // ── Rol yönetimi ────────────────────────────────────────────────────────

    public Task<string?> CreateRoleAsync(
        string name, string displayName, string? description, IEnumerable<string> permissions,
        CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/int/v1/iam/roles",
            new { name, displayName, description, permissions }, ct);

    public Task<string?> UpdateRoleAsync(
        Guid id, string displayName, string? description, IEnumerable<string> permissions,
        CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, $"/int/v1/iam/roles/{id}",
            new { name = "", displayName, description, permissions }, ct);

    public Task<string?> DeleteRoleAsync(Guid id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"/int/v1/iam/roles/{id}", null, ct);

    // ── Kullanıcı yönetimi ──────────────────────────────────────────────────

    public async Task<List<CompanyUserDto>?> GetUsersAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<CompanyUserDto>>("/int/v1/iam/users", ct);

    public async Task<List<InviteDto>?> GetInvitesAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<InviteDto>>("/int/v1/iam/invites", ct);

    public Task<string?> InviteAsync(string email, string role, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/int/v1/iam/invites", new { email, role }, ct);

    public Task<string?> RevokeInviteAsync(Guid id, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"/int/v1/iam/invites/{id}", null, ct);

    public Task<string?> ChangeRoleAsync(Guid userId, string role, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, $"/int/v1/iam/users/{userId}/role", new { role }, ct);

    public Task<string?> SetActiveAsync(Guid userId, bool isActive, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, $"/int/v1/iam/users/{userId}/active", new { isActive }, ct);

    public Task<string?> RemoveUserAsync(Guid userId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"/int/v1/iam/users/{userId}", null, ct);

    /// <summary>Başarıda null, hatada sunucunun gerekçesi döner.</summary>
    private async Task<string?> SendAsync(
        HttpMethod method, string url, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);

        var response = await Http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return null;

        var problem = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(ct);
        return problem?.GetValueOrDefault("error") ?? "İşlem tamamlanamadı.";
    }
}

public sealed record CompanyUserDto(
    Guid UserId, string Email, string FullName, string Role, string RoleLabel,
    bool IsActive, bool IsDefault, DateTime? Created);

public sealed record InviteDto(
    Guid Id, string Email, string Role, string RoleLabel, string Status,
    DateTime ExpiresAt, bool IsExpired);

// ── Orkestrasyon (dispatch) ──────────────────────────────────────────────────
public sealed record ManifestSummary(Guid ManifestId, Guid DriverId, int StopCount, double TotalDistanceMeters);
public sealed record OptimizeResult(
    List<ManifestSummary> Manifests, List<Guid> Unassigned, string Optimizer,
    List<string>? Warnings = null);

public sealed class OrchestratorService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<OptimizeResult?> OptimizeAsync(IEnumerable<Guid> orderIds, IEnumerable<Guid> driverIds, bool assignAndCommit, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/orchestrator/optimize",
            new { orderIds, driverIds, assignAndCommit }, ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<OptimizeResult>(ct) : null;
    }
}
