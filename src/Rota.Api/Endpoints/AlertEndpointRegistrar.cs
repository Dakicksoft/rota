using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Alerts;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Api.Endpoints;

/// <summary>
/// Uyarı motoru uçları. Kural tanımı ayrı bir izne bağlı: eşiği değiştiren kişi neyin
/// sorun sayılacağına karar verir — uyarıyı kapatmakla aynı sorumluluk değildir.
/// </summary>
public sealed class AlertEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/alerts").WithTags("alerts").RequireAuthorization();

        group.MapGet("/", async (
                ISender sender, AlertIncidentStatus? status = null, AlertType? type = null,
                AlertSeverity? severity = null, int page = 1, int pageSize = 25) =>
                TypedResults.Ok(await sender.Send(
                    new GetAlertIncidentsQuery(status, type, severity, page, pageSize))))
            .RequireAuthorization(Permissions.AlertsListAlert)
            .Produces<PaginatedResult<AlertIncidentDto>>()
            .WithSummary("Uyarılar (kritik olan üstte)");

        group.MapGet("/summary", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetAlertSummaryQuery())))
            .RequireAuthorization(Permissions.AlertsListAlert)
            .Produces<AlertSummaryDto>()
            .WithSummary("Açık uyarıların aciliyet dağılımı");

        group.MapPost("/{id:guid}/acknowledge", async (Guid id, ISender sender) =>
                await sender.Send(new AcknowledgeAlertCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.AlertsManageAlert)
            .WithSummary("Uyarıyı üstlen");

        group.MapPost("/{id:guid}/resolve", async (Guid id, ResolveBody? body, ISender sender) =>
                await sender.Send(new ResolveAlertCommand(id, body?.Note))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.AlertsManageAlert)
            .WithSummary("Uyarıyı kapat");

        group.MapPost("/evaluate", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new EvaluateAlertsCommand())))
            .RequireAuthorization(Permissions.AlertsManageAlert)
            .Produces<AlertEvaluationResult>()
            .WithSummary("Kuralları hemen değerlendir (arka plan turunu beklemeden)");

        // ── Kurallar ────────────────────────────────────────────────────────────
        group.MapGet("/rules", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetAlertRulesQuery())))
            .RequireAuthorization(Permissions.AlertsListAlert)
            .Produces<IReadOnlyList<AlertRuleDto>>()
            .WithSummary("Uyarı kuralları ve eşikleri");

        group.MapPut("/rules", async (RuleBody body, ISender sender) =>
                TypedResults.Ok(await sender.Send(new UpsertAlertRuleCommand(
                    body.Type, body.Name, body.ThresholdMinutes, body.Severity,
                    body.CooldownMinutes, body.NotifyEnabled, body.WebhookEnabled, body.IsActive))))
            .RequireAuthorization(Permissions.AlertsManageRule)
            .WithSummary("Kural tanımla veya güncelle");

        group.MapPost("/rules/defaults", async (ISender sender) =>
                TypedResults.Ok(new { added = await sender.Send(new EnsureDefaultAlertRulesCommand()) }))
            .RequireAuthorization(Permissions.AlertsManageRule)
            .WithSummary("Eksik kuralları varsayılan eşiklerle kur");
    }

    public sealed record ResolveBody(string? Note);

    public sealed record RuleBody(
        AlertType Type, string Name, int ThresholdMinutes, AlertSeverity Severity,
        int CooldownMinutes, bool NotifyEnabled, bool WebhookEnabled, bool IsActive);
}
