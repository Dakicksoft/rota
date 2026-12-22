using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Fleets.Membership;

// ── Sürücü üyeliği ───────────────────────────────────────────────────────────

public sealed record AddFleetDriverCommand(Guid FleetId, Guid DriverId) : IRequest<bool>;
public sealed record RemoveFleetDriverCommand(Guid FleetId, Guid DriverId) : IRequest<bool>;

internal sealed class AddFleetDriverHandler(IApplicationDbContext db) : IRequestHandler<AddFleetDriverCommand, bool>
{
    public async ValueTask<bool> Handle(AddFleetDriverCommand request, CancellationToken cancellationToken)
    {
        if (!await db.Fleets.AnyAsync(f => f.Id == request.FleetId, cancellationToken) ||
            !await db.Drivers.AnyAsync(d => d.Id == request.DriverId, cancellationToken))
            return false;

        var exists = await db.FleetDrivers.AnyAsync(
            x => x.FleetId == request.FleetId && x.DriverId == request.DriverId, cancellationToken);
        if (!exists)
        {
            db.FleetDrivers.Add(FleetDriver.Create(request.FleetId, request.DriverId));
            await db.SaveChangesAsync(cancellationToken);
        }
        return true;
    }
}

internal sealed class RemoveFleetDriverHandler(IApplicationDbContext db) : IRequestHandler<RemoveFleetDriverCommand, bool>
{
    public async ValueTask<bool> Handle(RemoveFleetDriverCommand request, CancellationToken cancellationToken)
    {
        var link = await db.FleetDrivers.FirstOrDefaultAsync(
            x => x.FleetId == request.FleetId && x.DriverId == request.DriverId, cancellationToken);
        if (link is null)
            return false;

        db.FleetDrivers.Remove(link);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Araç üyeliği ─────────────────────────────────────────────────────────────

public sealed record AddFleetVehicleCommand(Guid FleetId, Guid VehicleId) : IRequest<bool>;
public sealed record RemoveFleetVehicleCommand(Guid FleetId, Guid VehicleId) : IRequest<bool>;

internal sealed class AddFleetVehicleHandler(IApplicationDbContext db) : IRequestHandler<AddFleetVehicleCommand, bool>
{
    public async ValueTask<bool> Handle(AddFleetVehicleCommand request, CancellationToken cancellationToken)
    {
        if (!await db.Fleets.AnyAsync(f => f.Id == request.FleetId, cancellationToken) ||
            !await db.Vehicles.AnyAsync(v => v.Id == request.VehicleId, cancellationToken))
            return false;

        var exists = await db.FleetVehicles.AnyAsync(
            x => x.FleetId == request.FleetId && x.VehicleId == request.VehicleId, cancellationToken);
        if (!exists)
        {
            db.FleetVehicles.Add(FleetVehicle.Create(request.FleetId, request.VehicleId));
            await db.SaveChangesAsync(cancellationToken);
        }
        return true;
    }
}

internal sealed class RemoveFleetVehicleHandler(IApplicationDbContext db) : IRequestHandler<RemoveFleetVehicleCommand, bool>
{
    public async ValueTask<bool> Handle(RemoveFleetVehicleCommand request, CancellationToken cancellationToken)
    {
        var link = await db.FleetVehicles.FirstOrDefaultAsync(
            x => x.FleetId == request.FleetId && x.VehicleId == request.VehicleId, cancellationToken);
        if (link is null)
            return false;

        db.FleetVehicles.Remove(link);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
