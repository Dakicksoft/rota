using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Reports;

namespace Rota.Api.Endpoints;

/// <summary>
/// Rapor dışa aktarma uçları. Rapor içeriği ciro, marj ve tahsilat bilgisi taşıdığı için
/// görüntüleme izniyle korunur.
/// </summary>
public sealed class ReportEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/reports").WithTags("reports").RequireAuthorization();

        group.MapGet("/", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetReportCatalogQuery())))
            .RequireAuthorization(Permissions.ReportsExportReport)
            .Produces<IReadOnlyList<ReportDefinitionDto>>()
            .WithSummary("Dışa aktarılabilir raporlar");

        // Rapor ve biçim string olarak alınıp burada çözülür: enum'un route'tan
        // bağlanmasına güvenmek yerine bilinmeyen ada net bir 400 döndürülür.
        group.MapGet("/{report}/export", async (
                string report, ISender sender, string? format = null,
                DateTime? from = null, DateTime? to = null) =>
            {
                if (!Enum.TryParse<LogisticsReport>(report, ignoreCase: true, out var parsed))
                    return Results.BadRequest(new { error = $"Bilinmeyen rapor: {report}" });

                if (!Enum.TryParse<ReportFormat>(format ?? nameof(ReportFormat.Excel),
                        ignoreCase: true, out var parsedFormat))
                    return Results.BadRequest(new { error = $"Bilinmeyen biçim: {format}" });

                return await sender.Send(new ExportReportQuery(parsed, parsedFormat, from, to)) is { } file
                    ? Results.File(file.Content, file.ContentType, file.FileName)
                    : Results.NotFound();
            })
            .RequireAuthorization(Permissions.ReportsExportReport)
            .WithSummary("Raporu Excel ya da PDF olarak indir");
    }
}
