using System.Net.Http.Json;
using System.Text.Json;

namespace Rota.ClientApp.Services.FleetOps;

public sealed record AiSessionDto(
    Guid Id, string PublicId, string Title, bool IsArchived, DateTime? LastActivityAt, DateTime? Created);

public sealed record AiTaskDto(
    Guid Id, string PublicId, Guid SessionId, string Prompt, string? Answer, string Status,
    string? ProposedAction, string? ProposedArguments, string? ActionSummary, string? ActionResult,
    string? Model, int InputTokens, int OutputTokens, DateTime? Created);

/// <summary>Asistanın bir tura verdiği yanıt.</summary>
/// <param name="Report">Tur sırasında bir rapor çalıştıysa sonucu — panel tabloyu ve grafiği bundan çizer.</param>
public sealed record CopilotAnswer(
    bool Success, Guid? TaskId, string? Answer, string? ProposedAction, string? ProposedArguments,
    string? ActionSummary, bool AwaitingApproval, IReadOnlyList<string>? UsedCapabilities, string? ErrorMessage,
    ReportResultDto? Report = null, JsonElement? ReportSpec = null);

public sealed record CopilotActionResult(bool Success, string? Summary, string? ErrorMessage);

public sealed record AiCapabilityDto(string Name, string Kind, string Description, string RequiredPermission);

/// <summary>
/// Copilot istemcisi. Sunucu tarafı zaten izin kapsamını uyguladığı için burada ek bir yetki
/// kontrolü yapılmaz; UI yalnızca dönen veriyi gösterir.
/// </summary>
public sealed class CopilotClientService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<AiSessionDto>?> GetSessionsAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<AiSessionDto>>("/int/v1/ai/sessions", ct);

    public async Task<AiSessionDto?> CreateSessionAsync(string? title = null, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/ai/sessions", new { title }, ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<AiSessionDto>(ct) : null;
    }

    public async Task<List<AiTaskDto>?> GetTasksAsync(Guid sessionId, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<AiTaskDto>>($"/int/v1/ai/sessions/{sessionId}/tasks", ct);

    /// <summary>
    /// Asistana sorar. Sunucu 422 dönse bile gövdede yapılandırılmış hata gelir — kullanıcıya
    /// ham HTTP hatası yerine anlamlı mesaj gösterilebilsin diye yanıt her durumda okunur.
    /// </summary>
    public async Task<CopilotAnswer?> AskAsync(Guid sessionId, string prompt, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/ai/ask", new { sessionId, prompt }, ct);
        return await response.Content.ReadFromJsonAsync<CopilotAnswer>(ct);
    }

    public async Task<CopilotActionResult?> ApproveAsync(Guid taskId, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/ai/tasks/{taskId}/approve", null, ct);
        return await response.Content.ReadFromJsonAsync<CopilotActionResult>(ct);
    }

    public async Task<CopilotActionResult?> RejectAsync(Guid taskId, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/ai/tasks/{taskId}/reject", null, ct);
        return await response.Content.ReadFromJsonAsync<CopilotActionResult>(ct);
    }

    public async Task<List<AiCapabilityDto>?> GetCapabilitiesAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<AiCapabilityDto>>("/int/v1/ai/capabilities", ct);
}
