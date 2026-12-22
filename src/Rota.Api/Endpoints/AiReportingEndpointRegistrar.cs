using System.Text.Json;
using Mediator;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;
using Rota.Application.Features.Reporting;
using Rota.Application.Features.Reports;

namespace Rota.Api.Endpoints;

/// <summary>
/// Yapay zekâ destekli raporlama uçları.
///
/// <para>Erişim <c>ai:use:reporting</c> iznine bağlı; ancak bu izin <b>hangi veriyi</b>
/// görebileceğinizi genişletmez. Her veri kümesinin kendi izni var ve motor sorguyu
/// kurmadan önce onu ayrıca arıyor — fatura kümesi <c>ledger:list:invoice</c>, sipariş
/// kümesi <c>fleet-ops:list:order</c> ister.</para>
///
/// <para><b>Tarif gövdede nesne olarak taşınır</b>, dize olarak değil: istemci /ask'ten
/// dönen tarifi olduğu gibi geri gönderiyor ve iki kez kaçış karakteri uygulanan bir JSON
/// dizesi hem okunmaz hem de kolayca bozulur.</para>
/// </summary>
public sealed class AiReportingEndpointRegistrar : IEndpointRegistrar
{
    /// <summary>Rapor tarifini taşıyan istek gövdesi.</summary>
    /// <param name="Spec">Rapor tarifi — <c>/ask</c> yanıtındaki nesnenin aynısı.</param>
    public sealed record SpecRequest(JsonElement Spec);

    public sealed record AskRequest(string Question, bool Narrate = true);

    public sealed record ExportRequest(JsonElement Spec, string? Format = null);

    public sealed record SaveRequest(
        string Title, JsonElement Spec, string? Question = null, string? Chart = null, bool IsShared = false);

    public sealed record UpdateRequest(string? Title = null, string? Chart = null, bool? IsShared = null);

    public sealed record PinRequest(bool Pinned = true);

    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/ai-reports").WithTags("ai-reporting").RequireAuthorization();

        group.MapGet("/datasets", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetReportDatasetsQuery())))
            .RequireAuthorization(Permissions.AiUseReporting)
            .Produces<IReadOnlyList<ReportDatasetInfo>>()
            .WithSummary("Sorulabilecek veri kümeleri")
            .WithDescription("Kullanıcının izinlerine göre süzülmüş katalog: boyutlar, ölçüler ve tarih alanları.");

        group.MapPost("/ask", async (AskRequest request, ISender sender) =>
            {
                var answer = await sender.Send(new AskReportQuery(request.Question, request.Narrate));
                return answer.Success ? Results.Ok(answer) : Results.UnprocessableEntity(answer);
            })
            .RequireAuthorization(Permissions.AiUseReporting)
            .Produces<AiReportAnswer>()
            .WithSummary("Doğal dille rapor sor")
            .WithDescription("Soruyu tarife çevirir, çalıştırır ve sonucu yorumuyla birlikte döndürür.");

        group.MapPost("/run", async (SpecRequest request, ISender sender) =>
            {
                var result = await sender.Send(new RunReportSpecQuery(request.Spec.GetRawText()));
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .RequireAuthorization(Permissions.AiUseReporting)
            .Produces<ReportResult>()
            .WithSummary("Hazır tarifi çalıştır")
            .WithDescription("Model çağrılmaz — süzgeç değiştirmek ya da raporu tazelemek için.");

        group.MapPost("/export", async (ExportRequest request, ISender sender) =>
            {
                if (!Enum.TryParse<ReportFormat>(
                        request.Format ?? nameof(ReportFormat.Excel), ignoreCase: true, out var format))
                    return Results.BadRequest(new { error = $"Bilinmeyen biçim: {request.Format}" });

                return await sender.Send(new ExportAiReportQuery(request.Spec.GetRawText(), format)) is { } file
                    ? Results.File(file.Content, file.ContentType, file.FileName)
                    : Results.UnprocessableEntity(new { error = "Rapor üretilemedi." });
            })
            .RequireAuthorization(Permissions.AiUseReporting)
            .WithSummary("Raporu Excel ya da PDF indir");

        // ── Kaydedilen raporlar ──────────────────────────────────────────────

        group.MapGet("/saved", async (ISender sender, bool pinnedOnly = false) =>
                TypedResults.Ok(await sender.Send(new GetSavedReportsQuery(pinnedOnly))))
            .RequireAuthorization(Permissions.AiUseReporting)
            .Produces<IReadOnlyList<SavedReportDto>>()
            .WithSummary("Kaydedilen raporlar");

        group.MapPost("/saved", async (SaveRequest request, ISender sender) =>
                await sender.Send(new SaveReportCommand(
                    request.Title, request.Spec.GetRawText(), request.Question, request.Chart, request.IsShared))
                    is { } dto
                    ? Results.Ok(dto)
                    : Results.UnprocessableEntity(new { error = "Rapor kaydedilemedi — tarif geçersiz ya da yetkiniz yok." }))
            .RequireAuthorization(Permissions.AiUseReporting)
            .Produces<SavedReportDto>()
            .WithSummary("Raporu kaydet");

        group.MapPost("/saved/{id:guid}/run", async (Guid id, ISender sender) =>
            {
                var result = await sender.Send(new RunSavedReportQuery(id));
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .RequireAuthorization(Permissions.AiUseReporting)
            .Produces<ReportResult>()
            .WithSummary("Kaydedilen raporu çalıştır");

        group.MapPatch("/saved/{id:guid}", async (Guid id, UpdateRequest request, ISender sender) =>
                await sender.Send(new UpdateSavedReportCommand(id, request.Title, request.Chart, request.IsShared))
                    ? Results.NoContent()
                    : Results.NotFound())
            .RequireAuthorization(Permissions.AiUseReporting)
            .WithSummary("Rapor adını, grafiğini ya da paylaşımını güncelle");

        group.MapPost("/saved/{id:guid}/pin", async (Guid id, PinRequest request, ISender sender) =>
                await sender.Send(new PinSavedReportCommand(id, request.Pinned))
                    ? Results.NoContent()
                    : Results.NotFound())
            .RequireAuthorization(Permissions.AiUseReporting)
            .WithSummary("Raporu kontrol paneline sabitle ya da kaldır");

        group.MapDelete("/saved/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteSavedReportCommand(id))
                    ? Results.NoContent()
                    : Results.NotFound())
            .RequireAuthorization(Permissions.AiUseReporting)
            .WithSummary("Kaydedilen raporu sil");
    }
}
