using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Services;
using Rota.Domain.Enums;

namespace Rota.Application.Features.Feedback;

public sealed record FeedbackDto(
    Guid Id, string PublicId, FeedbackType Type, FeedbackStatus Status,
    string Subject, string Message, string? PageUrl, string? Response,
    DateTime? ResolvedAt, DateTime? Created, Guid? CreatedBy);

// ── Gönder ───────────────────────────────────────────────────────────────────
public sealed record CreateFeedbackCommand(
    FeedbackType Type, string Subject, string Message, string? PageUrl = null) : IRequest<Guid>;

internal sealed class CreateFeedbackHandler(IApplicationDbContext db)
    : IRequestHandler<CreateFeedbackCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateFeedbackCommand request, CancellationToken cancellationToken)
    {
        var feedback = Domain.Entities.Feedback.Create(
            request.Type, request.Subject, request.Message, request.PageUrl);

        db.Feedbacks.Add(feedback);
        await db.SaveChangesAsync(cancellationToken);
        return feedback.Id;
    }
}

// ── Listele ──────────────────────────────────────────────────────────────────
public sealed record GetFeedbacksQuery(
    int Page = 1, int PageSize = 20, FeedbackStatus? Status = null, FeedbackType? Type = null)
    : IRequest<PaginatedResult<FeedbackDto>>;

internal sealed class GetFeedbacksHandler(IApplicationDbContext db)
    : IRequestHandler<GetFeedbacksQuery, PaginatedResult<FeedbackDto>>
{
    public async ValueTask<PaginatedResult<FeedbackDto>> Handle(
        GetFeedbacksQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Feedbacks.AsNoTracking();
        if (request.Status is { } status) query = query.Where(f => f.Status == status);
        if (request.Type is { } type) query = query.Where(f => f.Type == type);

        var ordered = query.OrderByDescending(f => f.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(f => new FeedbackDto(
                f.Id, f.PublicId, f.Type, f.Status, f.Subject, f.Message,
                f.PageUrl, f.Response, f.ResolvedAt, f.Created, f.CreatedBy))
            .ToListAsync(cancellationToken);

        return new PaginatedResult<FeedbackDto>(items, total, page, size);
    }
}

// ── Durum güncelle / yanıtla ─────────────────────────────────────────────────
public sealed record UpdateFeedbackStatusCommand(Guid Id, FeedbackStatus Status, string? Response = null)
    : IRequest<bool>;

internal sealed class UpdateFeedbackStatusHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<UpdateFeedbackStatusCommand, bool>
{
    public async ValueTask<bool> Handle(
        UpdateFeedbackStatusCommand request, CancellationToken cancellationToken)
    {
        var feedback = await db.Feedbacks.FirstOrDefaultAsync(f => f.Id == request.Id, cancellationToken);
        if (feedback is null) return false;

        feedback.SetStatus(request.Status, request.Response, dateTime.Now);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
