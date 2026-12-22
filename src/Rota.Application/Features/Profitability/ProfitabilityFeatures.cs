using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Application.Features.Profitability;

public sealed record TripExpenseDto(
    Guid Id, string PublicId, Guid ManifestId, TripExpenseType Type, string Description,
    long Amount, string Currency, DateTime IncurredAt, Guid? DriverId,
    bool IsReimbursable, bool IsReimbursed, Guid? ReceiptFileId, string? Notes);

public sealed record StandardCostDto(
    Guid Id, string PublicId, string OriginCity, string DestinationCity, CargoBodyType? BodyType,
    double StandardDistanceKm, double StandardFuelLitres, long StandardFuelCost,
    long StandardTollCost, long StandardDriverCost, long StandardOtherCost,
    long StandardRevenue, long StandardTotalCost, long StandardProfit,
    bool IsActive, string? Notes);

// ── Sefer giderleri ──────────────────────────────────────────────────────────
public sealed record GetTripExpensesQuery(Guid ManifestId) : IRequest<IReadOnlyList<TripExpenseDto>>;

internal sealed class GetTripExpensesHandler(IApplicationDbContext db)
    : IRequestHandler<GetTripExpensesQuery, IReadOnlyList<TripExpenseDto>>
{
    public async ValueTask<IReadOnlyList<TripExpenseDto>> Handle(
        GetTripExpensesQuery request, CancellationToken cancellationToken) =>
        await db.TripExpenses.AsNoTracking()
            .Where(e => e.ManifestId == request.ManifestId)
            .OrderBy(e => e.IncurredAt)
            .Select(e => new TripExpenseDto(
                e.Id, e.PublicId, e.ManifestId, e.Type, e.Description, e.Amount, e.Currency,
                e.IncurredAt, e.DriverId, e.IsReimbursable, e.IsReimbursed, e.ReceiptFileId, e.Notes))
            .ToListAsync(cancellationToken);
}

public sealed record AddTripExpenseCommand(
    Guid ManifestId, TripExpenseType Type, long Amount, DateTime? IncurredAt = null,
    string? Description = null, Guid? DriverId = null, bool IsReimbursable = false,
    string? Notes = null) : IRequest<Guid?>;

internal sealed class AddTripExpenseHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<AddTripExpenseCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(AddTripExpenseCommand request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.AsNoTracking()
            .Where(m => m.Id == request.ManifestId)
            .Select(m => new { m.Id, m.CompanyId, m.DriverId, m.VehicleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (manifest is null) return null;

        var expense = TripExpense.Create(
            request.ManifestId, request.Type, request.Amount,
            request.IncurredAt ?? dateTime.Now, request.Description,
            request.DriverId ?? manifest.DriverId, manifest.VehicleId,
            request.IsReimbursable, notes: request.Notes);

        expense.CompanyId = manifest.CompanyId;
        db.TripExpenses.Add(expense);
        await db.SaveChangesAsync(cancellationToken);

        return expense.Id;
    }
}

public sealed record DeleteTripExpenseCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteTripExpenseHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteTripExpenseCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteTripExpenseCommand request, CancellationToken cancellationToken)
    {
        var expense = await db.TripExpenses.FirstOrDefaultAsync(e => e.Id == request.Id, cancellationToken);
        if (expense is null) return false;
        if (expense.IsReimbursed)
            throw new InvalidOperationException("Geri ödemesi yapılmış gider silinemez.");

        db.TripExpenses.Remove(expense);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Standart maliyet ─────────────────────────────────────────────────────────
public sealed record GetStandardCostsQuery : IRequest<IReadOnlyList<StandardCostDto>>;

internal sealed class GetStandardCostsHandler(IApplicationDbContext db)
    : IRequestHandler<GetStandardCostsQuery, IReadOnlyList<StandardCostDto>>
{
    public async ValueTask<IReadOnlyList<StandardCostDto>> Handle(
        GetStandardCostsQuery request, CancellationToken cancellationToken)
    {
        var costs = await db.StandardCosts.AsNoTracking()
            .OrderBy(c => c.OriginCity).ThenBy(c => c.DestinationCity)
            .ToListAsync(cancellationToken);

        return costs.Select(c => new StandardCostDto(
            c.Id, c.PublicId, c.OriginCity, c.DestinationCity, c.BodyType,
            c.StandardDistanceKm, c.StandardFuelLitres, c.StandardFuelCost, c.StandardTollCost,
            c.StandardDriverCost, c.StandardOtherCost, c.StandardRevenue,
            c.StandardTotalCost, c.StandardProfit, c.IsActive, c.Notes)).ToList();
    }
}

public sealed record CreateStandardCostCommand(
    string OriginCity, string DestinationCity, double StandardDistanceKm,
    CargoBodyType? BodyType = null, double StandardFuelLitres = 0, long StandardFuelCost = 0,
    long StandardTollCost = 0, long StandardDriverCost = 0, long StandardOtherCost = 0,
    long StandardRevenue = 0, string? Notes = null) : IRequest<Guid>;

internal sealed class CreateStandardCostHandler(IApplicationDbContext db)
    : IRequestHandler<CreateStandardCostCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateStandardCostCommand request, CancellationToken cancellationToken)
    {
        var cost = StandardCost.Create(
            request.OriginCity, request.DestinationCity, request.StandardDistanceKm,
            request.BodyType, request.StandardFuelLitres, request.StandardFuelCost,
            request.StandardTollCost, request.StandardDriverCost, request.StandardOtherCost,
            request.StandardRevenue, request.Notes);

        db.StandardCosts.Add(cost);
        await db.SaveChangesAsync(cancellationToken);
        return cost.Id;
    }
}

public sealed record DeleteStandardCostCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteStandardCostHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteStandardCostCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteStandardCostCommand request, CancellationToken cancellationToken)
    {
        var cost = await db.StandardCosts.FirstOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (cost is null) return false;

        db.StandardCosts.Remove(cost);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Kârlılık ─────────────────────────────────────────────────────────────────
public sealed record GetTripProfitabilityQuery(Guid ManifestId) : IRequest<TripProfitability?>;

internal sealed class GetTripProfitabilityHandler(IProfitabilityService profitability)
    : IRequestHandler<GetTripProfitabilityQuery, TripProfitability?>
{
    public async ValueTask<TripProfitability?> Handle(
        GetTripProfitabilityQuery request, CancellationToken cancellationToken) =>
        await profitability.GetTripAsync(request.ManifestId, cancellationToken);
}

public sealed record GetProfitabilitySummaryQuery(DateTime From, DateTime To)
    : IRequest<ProfitabilitySummary>;

internal sealed class GetProfitabilitySummaryHandler(IProfitabilityService profitability)
    : IRequestHandler<GetProfitabilitySummaryQuery, ProfitabilitySummary>
{
    public async ValueTask<ProfitabilitySummary> Handle(
        GetProfitabilitySummaryQuery request, CancellationToken cancellationToken) =>
        await profitability.GetSummaryAsync(request.From, request.To, cancellationToken);
}
