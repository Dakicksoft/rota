using System.Net.Http.Json;

namespace Rota.ClientApp.Services.FleetOps;

// ── Rapor dışa aktarma ───────────────────────────────────────────────────────
public sealed record ReportDefinitionDto(string Report, string Name, string Description);

/// <summary>İndirilen dosya — akış ve sunucunun verdiği ad.</summary>
public sealed record DownloadedReport(Stream Content, string FileName);

public sealed class ReportService(IHttpClientFactory httpClientFactory)
{
    private HttpClient Http => httpClientFactory.CreateClient("apiservice");

    public async Task<List<ReportDefinitionDto>?> GetCatalogAsync(CancellationToken ct = default) =>
        await Http.GetFromJsonAsync<List<ReportDefinitionDto>>("/int/v1/reports", ct);

    /// <summary>
    /// Raporu indirir. Dosya adı sunucudan gelir (Content-Disposition); tarih aralığı ve
    /// uzantı orada üretildiği için istemcide yeniden kurulmaz.
    /// </summary>
    public async Task<DownloadedReport?> ExportAsync(
        string report, string format, DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var url = $"/int/v1/reports/{report}/export?format={format}"
                  + (from is null ? "" : $"&from={from:O}")
                  + (to is null ? "" : $"&to={to:O}");

        var response = await Http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode) return null;

        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
                       ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                       ?? $"{report}.{(format == "Pdf" ? "pdf" : "xlsx")}";

        return new DownloadedReport(await response.Content.ReadAsStreamAsync(ct), fileName);
    }
}
