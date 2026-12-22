using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Ai;

// ── DTO'lar ──────────────────────────────────────────────────────────────────

public sealed record AiSessionDto(
    Guid Id, string PublicId, string Title, bool IsArchived, DateTime? LastActivityAt, DateTime? Created);

public sealed record AiTaskDto(
    Guid Id, string PublicId, Guid SessionId, string Prompt, string? Answer, AiTaskStatus Status,
    string? ProposedAction, string? ProposedArguments, string? ActionSummary, string? ActionResult,
    string? Model, int InputTokens, int OutputTokens, DateTime? Created);

public sealed record AiTaskStepDto(
    int Sequence, AiStepKind Kind, string Name, string? Output, bool Success, string? Message, int DurationMs);

public sealed record AiTaskDetailDto(AiTaskDto Task, IReadOnlyList<AiTaskStepDto> Steps);

/// <summary>Kullanıcının erişebildiği yetenekler — UI'da "copilot neyi görebiliyor" listesi.</summary>
public sealed record AiCapabilityDto(string Name, string Kind, string Description, string RequiredPermission);

// ── Sohbet oturumları ────────────────────────────────────────────────────────

public sealed record GetAiSessionsQuery(bool IncludeArchived = false) : IRequest<IReadOnlyList<AiSessionDto>>;

internal sealed class GetAiSessionsHandler(IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<GetAiSessionsQuery, IReadOnlyList<AiSessionDto>>
{
    public async ValueTask<IReadOnlyList<AiSessionDto>> Handle(GetAiSessionsQuery request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return [];

        // Sohbetler kişiseldir — kullanıcı yalnızca kendi oturumlarını görür.
        var query = db.AiSessions.AsNoTracking().Where(s => s.UserId == userId);
        if (!request.IncludeArchived) query = query.Where(s => !s.IsArchived);

        return await query
            .OrderByDescending(s => s.LastActivityAt ?? s.Created)
            .Select(s => new AiSessionDto(s.Id, s.PublicId, s.Title, s.IsArchived, s.LastActivityAt, s.Created))
            .ToListAsync(cancellationToken);
    }
}

public sealed record CreateAiSessionCommand(string? Title = null) : IRequest<AiSessionDto?>;

internal sealed class CreateAiSessionHandler(IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<CreateAiSessionCommand, AiSessionDto?>
{
    public async ValueTask<AiSessionDto?> Handle(CreateAiSessionCommand request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return null;

        var session = AiSession.Create(userId, request.Title);
        db.AiSessions.Add(session);
        await db.SaveChangesAsync(cancellationToken);

        return new AiSessionDto(
            session.Id, session.PublicId, session.Title, session.IsArchived,
            session.LastActivityAt, session.Created);
    }
}

public sealed record GetAiTasksQuery(Guid SessionId) : IRequest<IReadOnlyList<AiTaskDto>>;

internal sealed class GetAiTasksHandler(IApplicationDbContext db, ICurrentUserAccessor currentUser)
    : IRequestHandler<GetAiTasksQuery, IReadOnlyList<AiTaskDto>>
{
    public async ValueTask<IReadOnlyList<AiTaskDto>> Handle(GetAiTasksQuery request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return [];

        var owns = await db.AiSessions.AsNoTracking()
            .AnyAsync(s => s.Id == request.SessionId && s.UserId == userId, cancellationToken);
        if (!owns) return [];

        return await db.AiTasks.AsNoTracking()
            .Where(t => t.SessionId == request.SessionId)
            .OrderBy(t => t.Created)
            .Select(t => new AiTaskDto(
                t.Id, t.PublicId, t.SessionId, t.Prompt, t.Answer, t.Status,
                t.ProposedAction, t.ProposedArguments, t.ActionSummary, t.ActionResult,
                t.Model, t.InputTokens, t.OutputTokens, t.Created))
            .ToListAsync(cancellationToken);
    }
}

/// <summary>Görevin denetim izi — hangi yetenek çalıştı, ne döndü, ne engellendi.</summary>
public sealed record GetAiTaskQuery(Guid TaskId) : IRequest<AiTaskDetailDto?>;

internal sealed class GetAiTaskHandler(IApplicationDbContext db) : IRequestHandler<GetAiTaskQuery, AiTaskDetailDto?>
{
    public async ValueTask<AiTaskDetailDto?> Handle(GetAiTaskQuery request, CancellationToken cancellationToken)
    {
        var task = await db.AiTasks.AsNoTracking()
            .Where(t => t.Id == request.TaskId)
            .Select(t => new AiTaskDto(
                t.Id, t.PublicId, t.SessionId, t.Prompt, t.Answer, t.Status,
                t.ProposedAction, t.ProposedArguments, t.ActionSummary, t.ActionResult,
                t.Model, t.InputTokens, t.OutputTokens, t.Created))
            .FirstOrDefaultAsync(cancellationToken);

        if (task is null) return null;

        var steps = await db.AiTaskSteps.AsNoTracking()
            .Where(s => s.TaskId == request.TaskId)
            .OrderBy(s => s.Sequence)
            .Select(s => new AiTaskStepDto(s.Sequence, s.Kind, s.Name, s.Output, s.Success, s.Message, s.DurationMs))
            .ToListAsync(cancellationToken);

        return new AiTaskDetailDto(task, steps);
    }
}

// ── Copilot turu ─────────────────────────────────────────────────────────────

public sealed record AskCopilotCommand(Guid SessionId, string Prompt) : IRequest<CopilotAnswer>;

public sealed class AskCopilotValidator : AbstractValidator<AskCopilotCommand>
{
    public AskCopilotValidator()
    {
        RuleFor(x => x.SessionId).NotEmpty().WithMessage("Sohbet zorunludur.");
        RuleFor(x => x.Prompt).NotEmpty().WithMessage("Soru boş olamaz.").MaximumLength(4000);
    }
}

internal sealed class AskCopilotHandler(ICopilotService copilot) : IRequestHandler<AskCopilotCommand, CopilotAnswer>
{
    public async ValueTask<CopilotAnswer> Handle(AskCopilotCommand request, CancellationToken cancellationToken) =>
        await copilot.AskAsync(request.SessionId, request.Prompt, cancellationToken);
}

public sealed record ApproveCopilotActionCommand(Guid TaskId) : IRequest<CopilotActionResult>;

internal sealed class ApproveCopilotActionHandler(ICopilotService copilot)
    : IRequestHandler<ApproveCopilotActionCommand, CopilotActionResult>
{
    public async ValueTask<CopilotActionResult> Handle(ApproveCopilotActionCommand request, CancellationToken cancellationToken) =>
        await copilot.ApproveAsync(request.TaskId, cancellationToken);
}

public sealed record RejectCopilotActionCommand(Guid TaskId) : IRequest<CopilotActionResult>;

internal sealed class RejectCopilotActionHandler(ICopilotService copilot)
    : IRequestHandler<RejectCopilotActionCommand, CopilotActionResult>
{
    public async ValueTask<CopilotActionResult> Handle(RejectCopilotActionCommand request, CancellationToken cancellationToken) =>
        await copilot.RejectAsync(request.TaskId, cancellationToken);
}

/// <summary>Aktif kullanıcının izinlerine göre copilot'un kullanabileceği yetenekler.</summary>
public sealed record GetAiCapabilitiesQuery : IRequest<IReadOnlyList<AiCapabilityDto>>;

internal sealed class GetAiCapabilitiesHandler(
    IAiCapabilityRegistry registry, ICurrentUserAccessor currentUser)
    : IRequestHandler<GetAiCapabilitiesQuery, IReadOnlyList<AiCapabilityDto>>
{
    public ValueTask<IReadOnlyList<AiCapabilityDto>> Handle(GetAiCapabilitiesQuery request, CancellationToken cancellationToken)
    {
        var permissions = currentUser.User?.FindAll(Permissions.ClaimType).Select(c => c.Value).ToList() ?? [];

        IReadOnlyList<AiCapabilityDto> result = registry.AvailableFor(permissions)
            .Select(c => new AiCapabilityDto(c.Name, c.Kind.ToString(), c.Description, c.RequiredPermission))
            .ToList();

        return ValueTask.FromResult(result);
    }
}
