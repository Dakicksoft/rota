using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Charges;

// ── DTO'lar ──────────────────────────────────────────────────────────────────
public sealed record AccessorialTariffDto(
    Guid Id, string PublicId, AccessorialType Type, string Name, long UnitPrice, string Unit,
    decimal FreeUnits, long? MinimumCharge, long? MaximumCharge, Guid? CustomerId,
    bool IsActive, string? Notes, DateTime? Created);

public sealed record OrderChargeDto(
    Guid Id, string PublicId, Guid OrderId, Guid? WaypointId, AccessorialType Type,
    ChargeParty Party, string Description, decimal Quantity, string Unit,
    long UnitPrice, long Amount, bool IsAutomatic, bool IsBillable, Guid? InvoiceId,
    string? Notes, DateTime? Created);

public sealed record FuelSurchargeBracketDto(Guid Id, long MinPrice, long? MaxPrice, decimal Percent);

public sealed record FuelSurchargeScheduleDto(
    Guid Id, string PublicId, string Name, long CurrentDieselPrice, DateTime? PriceUpdatedAt,
    Guid? CustomerId, bool IsActive, string? Notes,
    IReadOnlyList<FuelSurchargeBracketDto> Brackets, decimal CurrentPercent);

// ── Ek hizmet tarifeleri ─────────────────────────────────────────────────────
public sealed record GetAccessorialTariffsQuery(bool ActiveOnly = false)
    : IRequest<IReadOnlyList<AccessorialTariffDto>>;

internal sealed class GetAccessorialTariffsHandler(IApplicationDbContext db)
    : IRequestHandler<GetAccessorialTariffsQuery, IReadOnlyList<AccessorialTariffDto>>
{
    public async ValueTask<IReadOnlyList<AccessorialTariffDto>> Handle(
        GetAccessorialTariffsQuery request, CancellationToken cancellationToken)
    {
        var query = db.AccessorialTariffs.AsNoTracking();
        if (request.ActiveOnly) query = query.Where(t => t.IsActive);

        return await query
            .OrderBy(t => t.Type)
            .Select(t => new AccessorialTariffDto(
                t.Id, t.PublicId, t.Type, t.Name, t.UnitPrice, t.Unit, t.FreeUnits,
                t.MinimumCharge, t.MaximumCharge, t.CustomerId, t.IsActive, t.Notes, t.Created))
            .ToListAsync(cancellationToken);
    }
}

public sealed record CreateAccessorialTariffCommand(
    AccessorialType Type, long UnitPrice, string? Unit = null, string? Name = null,
    decimal FreeUnits = 0, long? MinimumCharge = null, long? MaximumCharge = null,
    Guid? CustomerId = null, string? Notes = null) : IRequest<Guid>;

internal sealed class CreateAccessorialTariffHandler(IApplicationDbContext db)
    : IRequestHandler<CreateAccessorialTariffCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateAccessorialTariffCommand request, CancellationToken cancellationToken)
    {
        var tariff = AccessorialTariff.Create(
            request.Type, request.UnitPrice, request.Unit, request.Name, request.FreeUnits,
            request.MinimumCharge, request.MaximumCharge, request.CustomerId, request.Notes);

        db.AccessorialTariffs.Add(tariff);
        await db.SaveChangesAsync(cancellationToken);
        return tariff.Id;
    }
}

public sealed record UpdateAccessorialTariffCommand(
    Guid Id, long UnitPrice, string? Unit, string? Name, decimal FreeUnits,
    long? MinimumCharge, long? MaximumCharge, string? Notes) : IRequest<bool>;

internal sealed class UpdateAccessorialTariffHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateAccessorialTariffCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateAccessorialTariffCommand request, CancellationToken cancellationToken)
    {
        var tariff = await db.AccessorialTariffs.FirstOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (tariff is null) return false;

        tariff.Update(request.UnitPrice, request.Unit, request.Name, request.FreeUnits,
            request.MinimumCharge, request.MaximumCharge, request.Notes);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteAccessorialTariffCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteAccessorialTariffHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteAccessorialTariffCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteAccessorialTariffCommand request, CancellationToken cancellationToken)
    {
        var tariff = await db.AccessorialTariffs.FirstOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (tariff is null) return false;

        db.AccessorialTariffs.Remove(tariff);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Sipariş ücretleri ────────────────────────────────────────────────────────
public sealed record GetOrderChargesQuery(Guid OrderId) : IRequest<IReadOnlyList<OrderChargeDto>>;

internal sealed class GetOrderChargesHandler(IApplicationDbContext db)
    : IRequestHandler<GetOrderChargesQuery, IReadOnlyList<OrderChargeDto>>
{
    public async ValueTask<IReadOnlyList<OrderChargeDto>> Handle(
        GetOrderChargesQuery request, CancellationToken cancellationToken) =>
        await db.OrderCharges.AsNoTracking()
            .Where(c => c.OrderId == request.OrderId)
            .OrderBy(c => c.Type).ThenBy(c => c.Created)
            .Select(c => new OrderChargeDto(
                c.Id, c.PublicId, c.OrderId, c.WaypointId, c.Type, c.Party, c.Description,
                c.Quantity, c.Unit, c.UnitPrice, c.Amount, c.IsAutomatic, c.IsBillable,
                c.InvoiceId, c.Notes, c.Created))
            .ToListAsync(cancellationToken);
}

public sealed record AddOrderChargeCommand(
    Guid OrderId, AccessorialType Type, decimal Quantity, long? UnitPrice = null,
    string? Description = null, ChargeParty Party = ChargeParty.Customer,
    Guid? WaypointId = null, string? Notes = null) : IRequest<Guid?>;

internal sealed class AddOrderChargeHandler(IChargeService charges)
    : IRequestHandler<AddOrderChargeCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(AddOrderChargeCommand request, CancellationToken cancellationToken) =>
        await charges.AddChargeAsync(
            request.OrderId, request.Type, request.Quantity, request.UnitPrice,
            request.Description, request.Party, request.WaypointId, request.Notes, cancellationToken);
}

public sealed record SetChargeBillableCommand(Guid Id, bool IsBillable) : IRequest<bool>;

internal sealed class SetChargeBillableHandler(IApplicationDbContext db)
    : IRequestHandler<SetChargeBillableCommand, bool>
{
    public async ValueTask<bool> Handle(SetChargeBillableCommand request, CancellationToken cancellationToken)
    {
        var charge = await db.OrderCharges.FirstOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (charge is null) return false;

        charge.SetBillable(request.IsBillable);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteOrderChargeCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteOrderChargeHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteOrderChargeCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteOrderChargeCommand request, CancellationToken cancellationToken)
    {
        var charge = await db.OrderCharges.FirstOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (charge is null) return false;
        if (charge.InvoiceId is not null)
            throw new InvalidOperationException("Faturalanmış ücret kalemi silinemez.");

        db.OrderCharges.Remove(charge);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record RecalculateDetentionCommand(Guid OrderId) : IRequest<ChargeCalculationResult>;

internal sealed class RecalculateDetentionHandler(IChargeService charges)
    : IRequestHandler<RecalculateDetentionCommand, ChargeCalculationResult>
{
    public async ValueTask<ChargeCalculationResult> Handle(
        RecalculateDetentionCommand request, CancellationToken cancellationToken) =>
        await charges.RecalculateDetentionAsync(request.OrderId, cancellationToken);
}

// ── Yakıt farkı ──────────────────────────────────────────────────────────────
public sealed record GetFuelSurchargesQuery : IRequest<IReadOnlyList<FuelSurchargeScheduleDto>>;

internal sealed class GetFuelSurchargesHandler(IApplicationDbContext db)
    : IRequestHandler<GetFuelSurchargesQuery, IReadOnlyList<FuelSurchargeScheduleDto>>
{
    public async ValueTask<IReadOnlyList<FuelSurchargeScheduleDto>> Handle(
        GetFuelSurchargesQuery request, CancellationToken cancellationToken)
    {
        var schedules = await db.FuelSurchargeSchedules.AsNoTracking()
            .OrderBy(s => s.Name)
            .ToListAsync(cancellationToken);

        var ids = schedules.Select(s => s.Id).ToList();
        var brackets = await db.FuelSurchargeBrackets.AsNoTracking()
            .Where(b => ids.Contains(b.ScheduleId))
            .OrderBy(b => b.MinPrice)
            .ToListAsync(cancellationToken);

        return schedules.Select(s =>
        {
            var own = brackets.Where(b => b.ScheduleId == s.Id).ToList();
            return new FuelSurchargeScheduleDto(
                s.Id, s.PublicId, s.Name, s.CurrentDieselPrice, s.PriceUpdatedAt, s.CustomerId,
                s.IsActive, s.Notes,
                own.Select(b => new FuelSurchargeBracketDto(b.Id, b.MinPrice, b.MaxPrice, b.Percent)).ToList(),
                FuelSurchargeBracket.ResolvePercent(own, s.CurrentDieselPrice));
        }).ToList();
    }
}

public sealed record CreateFuelSurchargeCommand(
    string Name, long CurrentDieselPrice, IReadOnlyList<FuelBracketInput> Brackets,
    Guid? CustomerId = null, string? Notes = null) : IRequest<Guid>;

public sealed record FuelBracketInput(long MinPrice, long? MaxPrice, decimal Percent);

internal sealed class CreateFuelSurchargeHandler(IApplicationDbContext db)
    : IRequestHandler<CreateFuelSurchargeCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateFuelSurchargeCommand request, CancellationToken cancellationToken)
    {
        var schedule = FuelSurchargeSchedule.Create(
            request.Name, request.CurrentDieselPrice, request.CustomerId, request.Notes);

        db.FuelSurchargeSchedules.Add(schedule);

        foreach (var input in request.Brackets.OrderBy(b => b.MinPrice))
            db.FuelSurchargeBrackets.Add(
                FuelSurchargeBracket.Create(schedule.Id, input.MinPrice, input.MaxPrice, input.Percent));

        await db.SaveChangesAsync(cancellationToken);
        return schedule.Id;
    }
}

public sealed record UpdateDieselPriceCommand(Guid Id, long DieselPrice) : IRequest<bool>;

internal sealed class UpdateDieselPriceHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<UpdateDieselPriceCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateDieselPriceCommand request, CancellationToken cancellationToken)
    {
        var schedule = await db.FuelSurchargeSchedules.FirstOrDefaultAsync(s => s.Id == request.Id, cancellationToken);
        if (schedule is null) return false;

        schedule.UpdatePrice(request.DieselPrice, dateTime.Now);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record DeleteFuelSurchargeCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteFuelSurchargeHandler(IApplicationDbContext db)
    : IRequestHandler<DeleteFuelSurchargeCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFuelSurchargeCommand request, CancellationToken cancellationToken)
    {
        var schedule = await db.FuelSurchargeSchedules.FirstOrDefaultAsync(s => s.Id == request.Id, cancellationToken);
        if (schedule is null) return false;

        var brackets = await db.FuelSurchargeBrackets
            .Where(b => b.ScheduleId == request.Id)
            .ToListAsync(cancellationToken);

        db.FuelSurchargeBrackets.RemoveRange(brackets);
        db.FuelSurchargeSchedules.Remove(schedule);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
