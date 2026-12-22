using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Ledger.Expenses;

public sealed record ExpenseLineDto(
    Guid Id, string Category, string CategoryLabel, string Description, DateOnly IncurredOn,
    long NetAmount, decimal VatRate, long VatAmount, long GrossAmount,
    string DocumentKind, string DocumentKindLabel, string? DocumentNo,
    string? SupplierName, bool IsVatDeductible, string LedgerAccountCode, Guid? ReceiptFileId);

public sealed record ExpenseClaimDto(
    Guid Id, string PublicId, string Number, string Title, DateOnly ClaimDate,
    string Status, string StatusLabel, string PaymentMethod, string PaymentMethodLabel,
    long Subtotal, long DeductibleVat, long NonDeductibleVat, long Total, string Currency,
    Guid? DriverId, string? DriverName, Guid? VehicleId, Guid? CashAdvanceId,
    string? AdvanceNumber, string? RejectionReason, bool Posted, bool RequiresPayout,
    List<ExpenseLineDto> Lines);

public sealed record CashAdvanceDto(
    Guid Id, string PublicId, string Number, string HolderName, Guid? DriverId,
    DateOnly IssuedOn, long Amount, long SettledAmount, long RefundedAmount, long Outstanding,
    string Currency, string Status, string StatusLabel, string SourceAccountCode, string? Notes);

public sealed record ExpenseSummaryDto(
    long PendingTotal, int PendingCount, long ApprovedUnpaid, long MonthTotal,
    long OpenAdvances, int OpenAdvanceCount, List<CategoryTotalDto> ByCategory);

public sealed record CategoryTotalDto(string Category, string Label, long Amount);

// ── Fişler ───────────────────────────────────────────────────────────────────
public sealed record GetExpenseClaimsQuery(
    ExpenseClaimStatus? Status = null, Guid? DriverId = null, int Page = 1, int PageSize = 25)
    : IRequest<PaginatedResult<ExpenseClaimDto>>;

internal sealed class GetExpenseClaimsHandler(IApplicationDbContext db)
    : IRequestHandler<GetExpenseClaimsQuery, PaginatedResult<ExpenseClaimDto>>
{
    public async ValueTask<PaginatedResult<ExpenseClaimDto>> Handle(
        GetExpenseClaimsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 100);

        var query = db.ExpenseClaims.AsNoTracking();
        if (request.Status is { } status) query = query.Where(c => c.Status == status);
        if (request.DriverId is { } driverId) query = query.Where(c => c.DriverId == driverId);

        var ordered = query.OrderByDescending(c => c.ClaimDate).ThenByDescending(c => c.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var claims = await ordered.Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);

        var items = await MapAsync(db, claims, cancellationToken);
        return new PaginatedResult<ExpenseClaimDto>(items, total, page, size);
    }

    internal static async Task<List<ExpenseClaimDto>> MapAsync(
        IApplicationDbContext db, IReadOnlyList<ExpenseClaim> claims, CancellationToken ct)
    {
        if (claims.Count == 0) return [];

        var ids = claims.Select(c => c.Id).ToList();

        var lines = await db.ExpenseClaimLines.AsNoTracking()
            .Where(l => ids.Contains(l.ClaimId))
            .OrderBy(l => l.Sequence)
            .ToListAsync(ct);

        var driverIds = claims.Where(c => c.DriverId is not null).Select(c => c.DriverId!.Value).ToList();
        var drivers = await db.Drivers.AsNoTracking()
            .Where(d => driverIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.Name, ct);

        var advanceIds = claims.Where(c => c.CashAdvanceId is not null)
            .Select(c => c.CashAdvanceId!.Value).ToList();

        var advances = await db.CashAdvances.AsNoTracking()
            .Where(a => advanceIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Number, ct);

        return claims.Select(c => new ExpenseClaimDto(
            c.Id, c.PublicId, c.Number, c.Title, c.ClaimDate,
            c.Status.ToString(), ExpenseClaim.Label(c.Status),
            c.PaymentMethod.ToString(), ExpenseClaim.Label(c.PaymentMethod),
            c.Subtotal, c.DeductibleVat, c.NonDeductibleVat, c.Total, c.Currency,
            c.DriverId, c.DriverId is { } id ? drivers.GetValueOrDefault(id) : null,
            c.VehicleId, c.CashAdvanceId,
            c.CashAdvanceId is { } advanceId ? advances.GetValueOrDefault(advanceId) : null,
            c.RejectionReason, c.Posted, c.RequiresPayout,
            lines.Where(l => l.ClaimId == c.Id).Select(l => new ExpenseLineDto(
                l.Id, l.Category.ToString(), ExpenseClaim.Label(l.Category), l.Description,
                l.IncurredOn, l.NetAmount, l.VatRate, l.VatAmount, l.GrossAmount,
                l.DocumentKind.ToString(), ExpenseClaim.Label(l.DocumentKind), l.DocumentNo,
                l.SupplierName, l.IsVatDeductible, l.LedgerAccountCode,
                l.ReceiptFileId)).ToList())).ToList();
    }
}

public sealed record CreateExpenseClaimCommand(
    string Title, DateOnly ClaimDate, List<ExpenseLineInput> Lines,
    ExpensePaymentMethod PaymentMethod = ExpensePaymentMethod.Reimbursable,
    Guid? DriverId = null, Guid? VehicleId = null, Guid? CashAdvanceId = null,
    string? Notes = null) : IRequest<Guid>;

internal sealed class CreateExpenseClaimHandler(IExpenseService expenses)
    : IRequestHandler<CreateExpenseClaimCommand, Guid>
{
    public async ValueTask<Guid> Handle(
        CreateExpenseClaimCommand request, CancellationToken cancellationToken)
    {
        var claim = await expenses.CreateClaimAsync(
            request.Title, request.ClaimDate, request.Lines, request.PaymentMethod,
            request.DriverId, request.VehicleId, request.CashAdvanceId, request.Notes,
            cancellationToken);

        return claim.Id;
    }
}

public sealed record ExpenseActionCommand(Guid ClaimId, string Action, string? Reason = null,
    string? CashAccountCode = null) : IRequest<ExpenseResult>;

internal sealed class ExpenseActionHandler(IExpenseService expenses)
    : IRequestHandler<ExpenseActionCommand, ExpenseResult>
{
    public async ValueTask<ExpenseResult> Handle(
        ExpenseActionCommand request, CancellationToken cancellationToken) =>
        request.Action.ToLowerInvariant() switch
        {
            "submit" => await expenses.SubmitAsync(request.ClaimId, cancellationToken),
            "approve" => await expenses.ApproveAsync(request.ClaimId, cancellationToken),
            "reject" => await expenses.RejectAsync(
                request.ClaimId, request.Reason ?? "", cancellationToken),
            "pay" => await expenses.PayAsync(
                request.ClaimId,
                string.IsNullOrWhiteSpace(request.CashAccountCode)
                    ? ChartOfAccounts.Bank
                    : request.CashAccountCode,
                cancellationToken),
            _ => ExpenseResult.Fail($"Bilinmeyen işlem: {request.Action}"),
        };
}

// ── Avanslar ─────────────────────────────────────────────────────────────────
public sealed record GetCashAdvancesQuery(bool OpenOnly = false, Guid? DriverId = null)
    : IRequest<IReadOnlyList<CashAdvanceDto>>;

internal sealed class GetCashAdvancesHandler(IApplicationDbContext db)
    : IRequestHandler<GetCashAdvancesQuery, IReadOnlyList<CashAdvanceDto>>
{
    public async ValueTask<IReadOnlyList<CashAdvanceDto>> Handle(
        GetCashAdvancesQuery request, CancellationToken cancellationToken)
    {
        var query = db.CashAdvances.AsNoTracking();

        if (request.OpenOnly) query = query.Where(a => a.Status != CashAdvanceStatus.Closed);
        if (request.DriverId is { } driverId) query = query.Where(a => a.DriverId == driverId);

        var advances = await query
            .OrderByDescending(a => a.IssuedOn).ThenByDescending(a => a.Created)
            .ToListAsync(cancellationToken);

        return advances.Select(a => new CashAdvanceDto(
            a.Id, a.PublicId, a.Number, a.HolderName, a.DriverId, a.IssuedOn,
            a.Amount, a.SettledAmount, a.RefundedAmount, a.Outstanding, a.Currency,
            a.Status.ToString(), CashAdvance.Label(a.Status), a.SourceAccountCode, a.Notes)).ToList();
    }
}

public sealed record IssueAdvanceCommand(
    string HolderName, long Amount, DateOnly IssuedOn, Guid? DriverId = null,
    Guid? ManifestId = null, string? SourceAccountCode = null, string? Notes = null)
    : IRequest<Guid>;

internal sealed class IssueAdvanceHandler(IExpenseService expenses)
    : IRequestHandler<IssueAdvanceCommand, Guid>
{
    public async ValueTask<Guid> Handle(IssueAdvanceCommand request, CancellationToken cancellationToken)
    {
        var advance = await expenses.IssueAdvanceAsync(
            request.HolderName, request.Amount, request.IssuedOn, request.DriverId,
            request.ManifestId, request.SourceAccountCode, request.Notes, cancellationToken);

        return advance.Id;
    }
}

public sealed record RefundAdvanceCommand(Guid AdvanceId, long Amount, string? CashAccountCode = null)
    : IRequest<ExpenseResult>;

internal sealed class RefundAdvanceHandler(IExpenseService expenses)
    : IRequestHandler<RefundAdvanceCommand, ExpenseResult>
{
    public async ValueTask<ExpenseResult> Handle(
        RefundAdvanceCommand request, CancellationToken cancellationToken) =>
        await expenses.RefundAdvanceAsync(
            request.AdvanceId, request.Amount,
            string.IsNullOrWhiteSpace(request.CashAccountCode)
                ? ChartOfAccounts.Cash
                : request.CashAccountCode,
            cancellationToken);
}

// ── Özet ─────────────────────────────────────────────────────────────────────
public sealed record GetExpenseSummaryQuery : IRequest<ExpenseSummaryDto>;

internal sealed class GetExpenseSummaryHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetExpenseSummaryQuery, ExpenseSummaryDto>
{
    public async ValueTask<ExpenseSummaryDto> Handle(
        GetExpenseSummaryQuery request, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(dateTime.Now);
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        var claims = await db.ExpenseClaims.AsNoTracking()
            .Where(c => c.Status != ExpenseClaimStatus.Rejected)
            .Select(c => new { c.Status, c.Total, c.ClaimDate, c.PaymentMethod })
            .ToListAsync(cancellationToken);

        var pending = claims.Where(c => c.Status == ExpenseClaimStatus.Submitted).ToList();

        var approvedUnpaid = claims
            .Where(c => c.Status == ExpenseClaimStatus.Approved
                        && c.PaymentMethod == ExpensePaymentMethod.Reimbursable)
            .Sum(c => c.Total);

        var advances = await db.CashAdvances.AsNoTracking()
            .Where(a => a.Status != CashAdvanceStatus.Closed)
            .Select(a => new { a.Amount, a.SettledAmount, a.RefundedAmount })
            .ToListAsync(cancellationToken);

        // Kategori dağılımı yalnızca deftere girmiş fişlerden: onaysız fiş gider değildir.
        var postedIds = await db.ExpenseClaims.AsNoTracking()
            .Where(c => c.Posted && c.ClaimDate >= monthStart)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);

        var byCategory = await db.ExpenseClaimLines.AsNoTracking()
            .Where(l => postedIds.Contains(l.ClaimId))
            .GroupBy(l => l.Category)
            .Select(g => new { Category = g.Key, Amount = g.Sum(l => l.NetAmount + l.VatAmount) })
            .ToListAsync(cancellationToken);

        return new ExpenseSummaryDto(
            pending.Sum(c => c.Total), pending.Count, approvedUnpaid,
            claims.Where(c => c.ClaimDate >= monthStart && c.Status != ExpenseClaimStatus.Draft)
                .Sum(c => c.Total),
            advances.Sum(a => a.Amount - a.SettledAmount - a.RefundedAmount), advances.Count,
            byCategory
                .OrderByDescending(x => x.Amount)
                .Select(x => new CategoryTotalDto(
                    x.Category.ToString(), ExpenseClaim.Label(x.Category), x.Amount))
                .ToList());
    }
}
