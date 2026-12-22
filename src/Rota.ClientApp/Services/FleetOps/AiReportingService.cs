using System.Net.Http.Json;
using System.Text.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Katalog ──────────────────────────────────────────────────────────────────

public sealed record ReportFieldDto(string Key, string Label, string Kind, string? Hint, List<string>? Values);

public sealed record ReportDatasetDto(
    string Key, string Label, string Description, string RequiredPermission,
    List<ReportFieldDto> Dimensions, List<ReportFieldDto> Measures, List<ReportFieldDto> DateFields,
    string? DefaultDateField, string? DefaultMeasure);

// ── Sonuç ────────────────────────────────────────────────────────────────────

public sealed record ReportColumnDto(string Key, string Label, string Kind, bool IsMeasure);

/// <summary>
/// Rapor sonucu.
///
/// <para>Satırlar <see cref="JsonElement"/> taşır: sütunun anlamı <see cref="ReportColumnDto.Kind"/>
/// alanında duruyor ve dönüşüm biçimlendirme anında yapılıyor. Sunucudaki <c>object?</c>
/// dizisini tiplenmiş bir modele bağlamanın karşılığı bu.</para>
/// </summary>
public sealed record ReportResultDto(
    bool Success,
    string Dataset = "",
    string Title = "",
    List<ReportColumnDto>? Columns = null,
    List<List<JsonElement>>? Rows = null,
    string Chart = "table",
    string? Summary = null,
    string? RangeLabel = null,
    bool Truncated = false,
    string? ErrorMessage = null)
{
    public List<ReportColumnDto> SafeColumns => Columns ?? [];
    public List<List<JsonElement>> SafeRows => Rows ?? [];
    public bool HasRows => SafeRows.Count > 0;
}

public sealed record AiReportAnswerDto(
    bool Success,
    ReportResultDto? Result = null,
    /// <summary>Tarif — JSON nesnesi olarak gelir ve kaydetme/dışa aktarmada aynen geri gönderilir.</summary>
    JsonElement? Spec = null,
    string? Explanation = null,
    string? Narrative = null,
    string? Clarification = null,
    string? ErrorMessage = null);

public sealed record SavedReportDto(
    Guid Id, string PublicId, string Title, string? Question, string Dataset, string Chart,
    bool IsPinned, bool IsShared, bool IsOwner, int SortOrder, DateTime? LastRunAt, DateTime? Created,
    JsonElement Spec = default);

/// <summary>
/// Yapay zekâ raporlama istemcisi.
///
/// <para><b>Tarif nesne olarak taşınır:</b> sunucudan dönen tarif <see cref="JsonElement"/>
/// olarak saklanıp aynı biçimde geri gönderiliyor. İstemci tarifin içeriğini bilmiyor —
/// bilmesi de gerekmiyor; doğrulamayı ve çalıştırmayı sunucu yapıyor.</para>
/// </summary>
public sealed class AiReportingService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<ReportDatasetDto>?> GetDatasetsAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<ReportDatasetDto>>("/int/v1/ai-reports/datasets", ct);

    /// <summary>
    /// Doğal dille sorar. Sunucu 422 dönse bile gövdede yapılandırılmış yanıt gelir —
    /// kullanıcıya ham HTTP hatası yerine nedenini gösterebilelim diye her durumda okunur.
    /// </summary>
    public async Task<AiReportAnswerDto?> AskAsync(string question, bool narrate = true, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/ai-reports/ask", new { question, narrate }, ct);
        return await response.Content.ReadFromJsonAsync<AiReportAnswerDto>(ct);
    }

    public async Task<ReportResultDto?> RunAsync(JsonElement spec, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/ai-reports/run", new { spec }, ct);
        return await response.Content.ReadFromJsonAsync<ReportResultDto>(ct);
    }

    public async Task<DownloadedReport?> ExportAsync(
        JsonElement spec, string format, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync("/int/v1/ai-reports/export", new { spec, format }, ct);
        if (!response.IsSuccessStatusCode) return null;

        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
                       ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                       ?? $"rapor.{(format.Equals("pdf", StringComparison.OrdinalIgnoreCase) ? "pdf" : "xlsx")}";

        return new DownloadedReport(await response.Content.ReadAsStreamAsync(ct), fileName);
    }

    // ── Kaydedilen raporlar ──────────────────────────────────────────────────

    public async Task<List<SavedReportDto>?> GetSavedAsync(bool pinnedOnly = false, CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<SavedReportDto>>(
            $"/int/v1/ai-reports/saved?pinnedOnly={pinnedOnly.ToString().ToLowerInvariant()}", ct);

    public async Task<SavedReportDto?> SaveAsync(
        string title, JsonElement spec, string? question, string? chart, bool isShared, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync(
            "/int/v1/ai-reports/saved", new { title, spec, question, chart, isShared }, ct);

        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<SavedReportDto>(ct)
            : null;
    }

    public async Task<ReportResultDto?> RunSavedAsync(Guid id, CancellationToken ct = default)
    {
        var response = await Http.PostAsync($"/int/v1/ai-reports/saved/{id}/run", null, ct);
        return await response.Content.ReadFromJsonAsync<ReportResultDto>(ct);
    }

    public async Task<bool> UpdateAsync(
        Guid id, string? title = null, string? chart = null, bool? isShared = null, CancellationToken ct = default)
    {
        var response = await Http.PatchAsJsonAsync(
            $"/int/v1/ai-reports/saved/{id}", new { title, chart, isShared }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> PinAsync(Guid id, bool pinned, CancellationToken ct = default)
    {
        var response = await Http.PostAsJsonAsync($"/int/v1/ai-reports/saved/{id}/pin", new { pinned }, ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default) =>
        (await Http.DeleteAsync($"/int/v1/ai-reports/saved/{id}", ct)).IsSuccessStatusCode;
}
