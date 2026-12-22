using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.Alerts;

public sealed record AlertRuleDto(
    Guid Id, string PublicId, AlertType Type, string Name, AlertSeverity Severity,
    bool IsActive, int ThresholdMinutes, int CooldownMinutes,
    bool NotifyEnabled, bool WebhookEnabled, DateTime? LastEvaluatedAt, int OpenIncidents);

public sealed record AlertIncidentDto(
    Guid Id, string PublicId, Guid RuleId, AlertType Type, AlertSeverity Severity,
    AlertIncidentStatus Status, Guid? SubjectId, string? SubjectType, string? SubjectLabel,
    string Message, int? OverdueMinutes, DateTime TriggeredAt,
    DateTime? AcknowledgedAt, DateTime? ResolvedAt);

// ── Kurallar ─────────────────────────────────────────────────────────────────
public sealed record GetAlertRulesQuery : IRequest<IReadOnlyList<AlertRuleDto>>;

internal sealed class GetAlertRulesHandler(IApplicationDbContext db)
    : IRequestHandler<GetAlertRulesQuery, IReadOnlyList<AlertRuleDto>>
{
    public async ValueTask<IReadOnlyList<AlertRuleDto>> Handle(
        GetAlertRulesQuery request, CancellationToken cancellationToken)
    {
        var rules = await db.AlertRules.AsNoTracking().OrderBy(r => r.Type).ToListAsync(cancellationToken);

        var openCounts = await db.AlertIncidents.AsNoTracking()
            .Where(i => i.Status != AlertIncidentStatus.Resolved)
            .GroupBy(i => i.RuleId)
            .Select(g => new { RuleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RuleId, x => x.Count, cancellationToken);

        return rules.Select(r => new AlertRuleDto(
            r.Id, r.PublicId, r.Type, r.Name, r.Severity, r.IsActive, r.ThresholdMinutes,
            r.CooldownMinutes, r.NotifyEnabled, r.WebhookEnabled, r.LastEvaluatedAt,
            openCounts.GetValueOrDefault(r.Id))).ToList();
    }
}

public sealed record UpsertAlertRuleCommand(
    AlertType Type, string Name, int ThresholdMinutes, AlertSeverity Severity,
    int CooldownMinutes, bool NotifyEnabled, bool WebhookEnabled, bool IsActive)
    : IRequest<Guid>;

internal sealed class UpsertAlertRuleHandler(IApplicationDbContext db)
    : IRequestHandler<UpsertAlertRuleCommand, Guid>
{
    public async ValueTask<Guid> Handle(UpsertAlertRuleCommand request, CancellationToken cancellationToken)
    {
        // Tip başına tek kural: aynı koşulu iki kez uyarmak listeyi anlamsızlaştırır.
        var rule = await db.AlertRules.FirstOrDefaultAsync(r => r.Type == request.Type, cancellationToken);

        if (rule is null)
        {
            rule = AlertRule.Create(
                request.Type, request.Name, request.ThresholdMinutes, request.Severity,
                request.CooldownMinutes, request.NotifyEnabled, request.WebhookEnabled);

            db.AlertRules.Add(rule);
        }
        else
        {
            rule.Update(
                request.Name, request.ThresholdMinutes, request.Severity,
                request.CooldownMinutes, request.NotifyEnabled, request.WebhookEnabled);
        }

        rule.SetActive(request.IsActive);
        await db.SaveChangesAsync(cancellationToken);
        return rule.Id;
    }
}

public sealed record EnsureDefaultAlertRulesCommand : IRequest<int>;

internal sealed class EnsureDefaultAlertRulesHandler(IAlertEngine engine, ICurrentUserAccessor currentUser)
    : IRequestHandler<EnsureDefaultAlertRulesCommand, int>
{
    public async ValueTask<int> Handle(
        EnsureDefaultAlertRulesCommand request, CancellationToken cancellationToken) =>
        currentUser.CompanyId is { } companyId
            ? await engine.EnsureDefaultRulesAsync(companyId, cancellationToken)
            : 0;
}

public sealed record EvaluateAlertsCommand : IRequest<AlertEvaluationResult>;

internal sealed class EvaluateAlertsHandler(IAlertEngine engine, ICurrentUserAccessor currentUser)
    : IRequestHandler<EvaluateAlertsCommand, AlertEvaluationResult>
{
    public async ValueTask<AlertEvaluationResult> Handle(
        EvaluateAlertsCommand request, CancellationToken cancellationToken) =>
        currentUser.CompanyId is { } companyId
            ? await engine.EvaluateCompanyAsync(companyId, cancellationToken)
            : AlertEvaluationResult.None;
}

// ── Olaylar ──────────────────────────────────────────────────────────────────
public sealed record GetAlertIncidentsQuery(
    AlertIncidentStatus? Status = null, AlertType? Type = null, AlertSeverity? Severity = null,
    int Page = 1, int PageSize = 25)
    : IRequest<PaginatedResult<AlertIncidentDto>>;

internal sealed class GetAlertIncidentsHandler(IApplicationDbContext db)
    : IRequestHandler<GetAlertIncidentsQuery, PaginatedResult<AlertIncidentDto>>
{
    public async ValueTask<PaginatedResult<AlertIncidentDto>> Handle(
        GetAlertIncidentsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.AlertIncidents.AsNoTracking();
        if (request.Status is { } status) query = query.Where(i => i.Status == status);
        if (request.Type is { } type) query = query.Where(i => i.Type == type);
        if (request.Severity is { } severity) query = query.Where(i => i.Severity == severity);

        // Kritik olan üstte: liste öncelik sırasına göre okunsun.
        var ordered = query
            .OrderByDescending(i => i.Severity)
            .ThenByDescending(i => i.TriggeredAt);

        var total = await ordered.CountAsync(cancellationToken);

        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(i => new AlertIncidentDto(
                i.Id, i.PublicId, i.RuleId, i.Type, i.Severity, i.Status, i.SubjectId,
                i.SubjectType, i.SubjectLabel, i.Message, i.OverdueMinutes, i.TriggeredAt,
                i.AcknowledgedAt, i.ResolvedAt))
            .ToListAsync(cancellationToken);

        return new PaginatedResult<AlertIncidentDto>(items, total, page, size);
    }
}

/// <summary>Panel başlığı: açık uyarıların aciliyet dağılımı.</summary>
public sealed record AlertSummaryDto(int Open, int Acknowledged, int Critical, int Warning, int Info);

public sealed record GetAlertSummaryQuery : IRequest<AlertSummaryDto>;

internal sealed class GetAlertSummaryHandler(IApplicationDbContext db)
    : IRequestHandler<GetAlertSummaryQuery, AlertSummaryDto>
{
    public async ValueTask<AlertSummaryDto> Handle(
        GetAlertSummaryQuery request, CancellationToken cancellationToken)
    {
        var rows = await db.AlertIncidents.AsNoTracking()
            .Where(i => i.Status != AlertIncidentStatus.Resolved)
            .Select(i => new { i.Status, i.Severity })
            .ToListAsync(cancellationToken);

        return new AlertSummaryDto(
            rows.Count(r => r.Status == AlertIncidentStatus.Open),
            rows.Count(r => r.Status == AlertIncidentStatus.Acknowledged),
            rows.Count(r => r.Severity == AlertSeverity.Critical),
            rows.Count(r => r.Severity == AlertSeverity.Warning),
            rows.Count(r => r.Severity == AlertSeverity.Info));
    }
}

public sealed record AcknowledgeAlertCommand(Guid Id) : IRequest<bool>;

internal sealed class AcknowledgeAlertHandler(
    IApplicationDbContext db, IDateTime dateTime, ICurrentUserAccessor currentUser)
    : IRequestHandler<AcknowledgeAlertCommand, bool>
{
    public async ValueTask<bool> Handle(AcknowledgeAlertCommand request, CancellationToken cancellationToken)
    {
        var incident = await db.AlertIncidents.FirstOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (incident is null) return false;

        incident.Acknowledge(dateTime.Now, currentUser.UserId);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record ResolveAlertCommand(Guid Id, string? Note) : IRequest<bool>;

internal sealed class ResolveAlertHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<ResolveAlertCommand, bool>
{
    public async ValueTask<bool> Handle(ResolveAlertCommand request, CancellationToken cancellationToken)
    {
        var incident = await db.AlertIncidents.FirstOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (incident is null) return false;

        incident.Resolve(dateTime.Now, request.Note);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
