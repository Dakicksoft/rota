using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.ShipmentExceptions;

public sealed record ShipmentExceptionDto(
    Guid Id, string PublicId, Guid OrderId, string? OrderPublicId, Guid? WaypointId, Guid? ParcelId,
    ShipmentExceptionType Type, string TypeLabel, ShipmentExceptionStatus Status,
    DelayFaultParty FaultParty, bool IsFaultConfirmed, string Description,
    int? AffectedQuantity, long? ClaimAmount, long? SettledAmount, long UnrecoveredAmount,
    Guid? EvidenceFileId, string? EdiReasonCode, DateTime OccurredAt,
    string? ResolutionNote, DateTime? ResolvedAt, DateTime? Created);

/// <summary>Panel başlığı: açık istisnalar ve tazminat tablosu.</summary>
public sealed record ShipmentExceptionSummaryDto(
    int Open, int UnderReview, int ResolvedThisMonth,
    long ClaimedTotal, long SettledTotal, long UnrecoveredTotal,
    Dictionary<string, int> ByType, Dictionary<string, int> ByFault);

// ── Listeleme ────────────────────────────────────────────────────────────────
public sealed record GetShipmentExceptionsQuery(
    ShipmentExceptionStatus? Status = null, ShipmentExceptionType? Type = null,
    DelayFaultParty? FaultParty = null, Guid? OrderId = null, bool OpenOnly = false,
    int Page = 1, int PageSize = 25) : IRequest<PaginatedResult<ShipmentExceptionDto>>;

internal sealed class GetShipmentExceptionsHandler(IApplicationDbContext db)
    : IRequestHandler<GetShipmentExceptionsQuery, PaginatedResult<ShipmentExceptionDto>>
{
    public async ValueTask<PaginatedResult<ShipmentExceptionDto>> Handle(
        GetShipmentExceptionsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.ShipmentExceptions.AsNoTracking();

        if (request.Status is { } status) query = query.Where(e => e.Status == status);
        if (request.Type is { } type) query = query.Where(e => e.Type == type);
        if (request.FaultParty is { } fault) query = query.Where(e => e.FaultParty == fault);
        if (request.OrderId is { } orderId) query = query.Where(e => e.OrderId == orderId);

        if (request.OpenOnly)
            query = query.Where(e => e.Status == ShipmentExceptionStatus.Open
                                     || e.Status == ShipmentExceptionStatus.UnderReview);

        var ordered = query.OrderByDescending(e => e.OccurredAt);
        var total = await ordered.CountAsync(cancellationToken);

        var items = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);

        // Sipariş kodu ayrı sorguyla: gevşek referans olduğu için join kurulmuyor.
        var orderIds = items.Select(e => e.OrderId).Distinct().ToList();
        var orderCodes = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.PublicId })
            .ToDictionaryAsync(o => o.Id, o => o.PublicId, cancellationToken);

        return new PaginatedResult<ShipmentExceptionDto>(
            items.Select(e => Map(e, orderCodes.GetValueOrDefault(e.OrderId))).ToList(),
            total, page, size);
    }

    internal static ShipmentExceptionDto Map(ShipmentException e, string? orderPublicId) => new(
        e.Id, e.PublicId, e.OrderId, orderPublicId, e.WaypointId, e.ParcelId, e.Type,
        ShipmentException.Label(e.Type), e.Status, e.FaultParty, e.IsFaultConfirmed,
        e.Description, e.AffectedQuantity, e.ClaimAmount, e.SettledAmount, e.UnrecoveredAmount,
        e.EvidenceFileId, e.EdiReasonCode, e.OccurredAt, e.ResolutionNote, e.ResolvedAt, e.Created);
}

public sealed record GetShipmentExceptionSummaryQuery : IRequest<ShipmentExceptionSummaryDto>;

internal sealed class GetShipmentExceptionSummaryHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetShipmentExceptionSummaryQuery, ShipmentExceptionSummaryDto>
{
    public async ValueTask<ShipmentExceptionSummaryDto> Handle(
        GetShipmentExceptionSummaryQuery request, CancellationToken cancellationToken)
    {
        var now = dateTime.Now;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        var rows = await db.ShipmentExceptions.AsNoTracking()
            .Select(e => new
            {
                e.Status, e.Type, e.FaultParty, e.ClaimAmount, e.SettledAmount, e.ResolvedAt,
            })
            .ToListAsync(cancellationToken);

        var claimed = rows.Sum(r => r.ClaimAmount ?? 0);
        var settled = rows.Sum(r => r.SettledAmount ?? 0);

        return new ShipmentExceptionSummaryDto(
            rows.Count(r => r.Status == ShipmentExceptionStatus.Open),
            rows.Count(r => r.Status == ShipmentExceptionStatus.UnderReview),
            rows.Count(r => r.Status == ShipmentExceptionStatus.Resolved && r.ResolvedAt >= monthStart),
            claimed, settled,
            // Talep edilip alınamayan: zarar olarak kalan kısım.
            Math.Max(0, claimed - settled),
            rows.GroupBy(r => ShipmentException.Label(r.Type))
                .ToDictionary(g => g.Key, g => g.Count()),
            rows.GroupBy(r => r.FaultParty.ToString())
                .ToDictionary(g => g.Key, g => g.Count()));
    }
}

// ── Kayıt ────────────────────────────────────────────────────────────────────
public sealed record ReportShipmentExceptionCommand(
    Guid OrderId, ShipmentExceptionType Type, string Description, DateTime? OccurredAt,
    Guid? WaypointId, Guid? ParcelId, int? AffectedQuantity, long? ClaimAmount,
    Guid? EvidenceFileId, string? EdiReasonCode) : IRequest<Guid?>;

internal sealed class ReportShipmentExceptionHandler(
    IApplicationDbContext db, IDateTime dateTime, ICurrentUserAccessor currentUser,
    IWebhookPublisher webhooks, ILogger<ReportShipmentExceptionHandler> logger)
    : IRequestHandler<ReportShipmentExceptionCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(
        ReportShipmentExceptionCommand request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == request.OrderId)
            .Select(o => new { o.Id, o.PublicId })
            .FirstOrDefaultAsync(cancellationToken);

        if (order is null) return null;

        var exception = ShipmentException.Create(
            request.OrderId, request.Type, request.Description, request.OccurredAt ?? dateTime.Now,
            request.WaypointId, request.ParcelId, request.AffectedQuantity, request.ClaimAmount,
            request.EvidenceFileId, currentUser.UserId, request.EdiReasonCode);

        db.ShipmentExceptions.Add(exception);
        await db.SaveChangesAsync(cancellationToken);

        // Kurumsal müşteri istisnayı kendi sisteminde görmek ister; yayın hatası kaydı
        // düşürmez.
        if (currentUser.CompanyId is { } companyId)
        {
            try
            {
                await webhooks.PublishAsync(companyId, WebhookEvents.ShipmentException, new
                {
                    exception_id = exception.PublicId,
                    order_id = exception.OrderId,
                    order = order.PublicId,
                    type = exception.Type.ToString(),
                    fault_party = exception.FaultParty.ToString(),
                    description = exception.Description,
                    claim_amount = exception.ClaimAmount,
                    occurred_at = exception.OccurredAt,
                }, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "İstisna webhook'u yayınlanamadı ({Exception})", exception.PublicId);
            }
        }

        return exception.Id;
    }
}

public sealed record AssignExceptionFaultCommand(Guid Id, DelayFaultParty FaultParty) : IRequest<bool>;

internal sealed class AssignExceptionFaultHandler(IApplicationDbContext db)
    : IRequestHandler<AssignExceptionFaultCommand, bool>
{
    public async ValueTask<bool> Handle(
        AssignExceptionFaultCommand request, CancellationToken cancellationToken)
    {
        var exception = await db.ShipmentExceptions
            .FirstOrDefaultAsync(e => e.Id == request.Id, cancellationToken);

        if (exception is null) return false;

        exception.AssignFault(request.FaultParty);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record UpdateExceptionClaimCommand(
    Guid Id, long? ClaimAmount, Guid? EvidenceFileId, string? EdiReasonCode) : IRequest<bool>;

internal sealed class UpdateExceptionClaimHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateExceptionClaimCommand, bool>
{
    public async ValueTask<bool> Handle(
        UpdateExceptionClaimCommand request, CancellationToken cancellationToken)
    {
        var exception = await db.ShipmentExceptions
            .FirstOrDefaultAsync(e => e.Id == request.Id, cancellationToken);

        if (exception is null) return false;

        exception.UpdateClaim(request.ClaimAmount, request.EvidenceFileId, request.EdiReasonCode);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record ResolveShipmentExceptionCommand(Guid Id, long SettledAmount, string? Note)
    : IRequest<bool>;

internal sealed class ResolveShipmentExceptionHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<ResolveShipmentExceptionCommand, bool>
{
    public async ValueTask<bool> Handle(
        ResolveShipmentExceptionCommand request, CancellationToken cancellationToken)
    {
        var exception = await db.ShipmentExceptions
            .FirstOrDefaultAsync(e => e.Id == request.Id, cancellationToken);

        if (exception is null) return false;

        exception.Resolve(dateTime.Now, request.SettledAmount, request.Note);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record RejectShipmentExceptionCommand(Guid Id, string Reason) : IRequest<bool>;

internal sealed class RejectShipmentExceptionHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<RejectShipmentExceptionCommand, bool>
{
    public async ValueTask<bool> Handle(
        RejectShipmentExceptionCommand request, CancellationToken cancellationToken)
    {
        var exception = await db.ShipmentExceptions
            .FirstOrDefaultAsync(e => e.Id == request.Id, cancellationToken);

        if (exception is null) return false;

        exception.Reject(dateTime.Now, request.Reason);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
