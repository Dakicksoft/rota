using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Settlements;

public sealed record SettlementLineDto(
    Guid Id, int Sequence, SettlementLineType Type, string Description,
    decimal Quantity, long UnitPrice, long Amount, bool IsDeduction,
    Guid? ManifestId, Guid? OrderId, string? Notes);

public sealed record SettlementDto(
    Guid Id, string PublicId, string Number, Guid VendorId, string VendorName,
    DateOnly PeriodStart, DateOnly PeriodEnd, SettlementStatus Status,
    DateOnly IssueDate, DateOnly? DueDate,
    long Subtotal, long DeductionTotal, long Total, long AmountPaid, long Outstanding,
    string Currency, DateTime? ApprovedAt, DateTime? PaidAt, string? PaymentReference,
    int LineCount, string? Notes, DateTime? Created);

public sealed record SettlementDetailDto(SettlementDto Settlement, IReadOnlyList<SettlementLineDto> Lines);

// ── Listele ──────────────────────────────────────────────────────────────────
public sealed record GetSettlementsQuery(
    int Page = 1, int PageSize = 20, SettlementStatus? Status = null, Guid? VendorId = null)
    : IRequest<PaginatedResult<SettlementDto>>;

internal sealed class GetSettlementsHandler(IApplicationDbContext db)
    : IRequestHandler<GetSettlementsQuery, PaginatedResult<SettlementDto>>
{
    public async ValueTask<PaginatedResult<SettlementDto>> Handle(
        GetSettlementsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.CarrierSettlements.AsNoTracking();
        if (request.Status is { } status) query = query.Where(s => s.Status == status);
        if (request.VendorId is { } vendorId) query = query.Where(s => s.VendorId == vendorId);

        var ordered = query.OrderByDescending(s => s.IssueDate).ThenByDescending(s => s.Number);
        var total = await ordered.CountAsync(cancellationToken);

        var rows = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
        var items = await ProjectAsync(db, rows, cancellationToken);

        return new PaginatedResult<SettlementDto>(items, total, page, size);
    }

    /// <summary>Hakedişlere taşıyıcı adını ve satır sayısını ekler.</summary>
    internal static async Task<List<SettlementDto>> ProjectAsync(
        IApplicationDbContext db, List<CarrierSettlement> settlements, CancellationToken ct)
    {
        if (settlements.Count == 0) return [];

        var vendorIds = settlements.Select(s => s.VendorId).Distinct().ToList();
        var vendors = await db.Vendors.AsNoTracking()
            .Where(v => vendorIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.Name, ct);

        var ids = settlements.Select(s => s.Id).ToList();
        var counts = await db.CarrierSettlementLines.AsNoTracking()
            .Where(l => ids.Contains(l.SettlementId))
            .GroupBy(l => l.SettlementId)
            .Select(g => new { SettlementId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.SettlementId, x => x.Count, ct);

        return settlements.Select(s => new SettlementDto(
            s.Id, s.PublicId, s.Number, s.VendorId, vendors.GetValueOrDefault(s.VendorId, "—"),
            s.PeriodStart, s.PeriodEnd, s.Status, s.IssueDate, s.DueDate,
            s.Subtotal, s.DeductionTotal, s.Total, s.AmountPaid, s.OutstandingAmount,
            s.Currency, s.ApprovedAt, s.PaidAt, s.PaymentReference,
            counts.GetValueOrDefault(s.Id), s.Notes, s.Created)).ToList();
    }
}

// ── Detay ────────────────────────────────────────────────────────────────────
public sealed record GetSettlementQuery(Guid Id) : IRequest<SettlementDetailDto?>;

internal sealed class GetSettlementHandler(IApplicationDbContext db)
    : IRequestHandler<GetSettlementQuery, SettlementDetailDto?>
{
    public async ValueTask<SettlementDetailDto?> Handle(
        GetSettlementQuery request, CancellationToken cancellationToken)
    {
        var settlement = await db.CarrierSettlements.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == request.Id, cancellationToken);

        if (settlement is null) return null;

        var dto = (await GetSettlementsHandler.ProjectAsync(db, [settlement], cancellationToken))[0];

        var lines = await db.CarrierSettlementLines.AsNoTracking()
            .Where(l => l.SettlementId == request.Id)
            .OrderBy(l => l.Sequence)
            .Select(l => new SettlementLineDto(
                l.Id, l.Sequence, l.Type, l.Description, l.Quantity, l.UnitPrice, l.Amount,
                l.Type == SettlementLineType.Deduction || l.Type == SettlementLineType.AdvanceOffset,
                l.ManifestId, l.OrderId, l.Notes))
            .ToListAsync(cancellationToken);

        return new SettlementDetailDto(dto, lines);
    }
}

// ── Taslak üret ──────────────────────────────────────────────────────────────
public sealed record BuildSettlementDraftCommand(Guid VendorId, DateOnly PeriodStart, DateOnly PeriodEnd)
    : IRequest<SettlementResult>;

internal sealed class BuildSettlementDraftHandler(ICarrierSettlementService settlements)
    : IRequestHandler<BuildSettlementDraftCommand, SettlementResult>
{
    public async ValueTask<SettlementResult> Handle(
        BuildSettlementDraftCommand request, CancellationToken cancellationToken) =>
        await settlements.BuildDraftAsync(
            request.VendorId, request.PeriodStart, request.PeriodEnd, cancellationToken);
}

// ── Satır işlemleri ──────────────────────────────────────────────────────────
public sealed record AddSettlementLineCommand(
    Guid SettlementId, SettlementLineType Type, string Description, long Amount,
    decimal Quantity = 1, string? Notes = null) : IRequest<Guid?>;

internal sealed class AddSettlementLineHandler(ICarrierSettlementService settlements)
    : IRequestHandler<AddSettlementLineCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(AddSettlementLineCommand request, CancellationToken cancellationToken) =>
        await settlements.AddLineAsync(
            request.SettlementId, request.Type, request.Description, request.Amount,
            request.Quantity, request.Notes, cancellationToken);
}

public sealed record RemoveSettlementLineCommand(Guid LineId) : IRequest<bool>;

internal sealed class RemoveSettlementLineHandler(ICarrierSettlementService settlements)
    : IRequestHandler<RemoveSettlementLineCommand, bool>
{
    public async ValueTask<bool> Handle(RemoveSettlementLineCommand request, CancellationToken cancellationToken) =>
        await settlements.RemoveLineAsync(request.LineId, cancellationToken);
}

// ── Onay, ödeme, iptal ───────────────────────────────────────────────────────
public sealed record ApproveSettlementCommand(Guid Id) : IRequest<SettlementResult>;

internal sealed class ApproveSettlementHandler(ICarrierSettlementService settlements)
    : IRequestHandler<ApproveSettlementCommand, SettlementResult>
{
    public async ValueTask<SettlementResult> Handle(
        ApproveSettlementCommand request, CancellationToken cancellationToken) =>
        await settlements.ApproveAsync(request.Id, cancellationToken);
}

public sealed record PaySettlementCommand(
    Guid Id, long Amount, bool FromBank = true, string? Reference = null) : IRequest<SettlementResult>;

internal sealed class PaySettlementHandler(ICarrierSettlementService settlements)
    : IRequestHandler<PaySettlementCommand, SettlementResult>
{
    public async ValueTask<SettlementResult> Handle(
        PaySettlementCommand request, CancellationToken cancellationToken) =>
        await settlements.RecordPaymentAsync(
            request.Id, request.Amount, request.FromBank, request.Reference, cancellationToken);
}

public sealed record CancelSettlementCommand(Guid Id) : IRequest<SettlementResult>;

internal sealed class CancelSettlementHandler(ICarrierSettlementService settlements)
    : IRequestHandler<CancelSettlementCommand, SettlementResult>
{
    public async ValueTask<SettlementResult> Handle(
        CancelSettlementCommand request, CancellationToken cancellationToken) =>
        await settlements.CancelAsync(request.Id, cancellationToken);
}
