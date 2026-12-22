using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Fleets.GetFleetMembers;

public sealed record FleetMemberDto(Guid Id, string PublicId, string Name);
public sealed record FleetMembersDto(IReadOnlyList<FleetMemberDto> Drivers, IReadOnlyList<FleetMemberDto> Vehicles);

/// <summary>Bir filonun sürücü ve araç üyeleri.</summary>
public sealed record GetFleetMembersQuery(Guid FleetId) : IRequest<FleetMembersDto>;

internal sealed class GetFleetMembersHandler(IApplicationDbContext db)
    : IRequestHandler<GetFleetMembersQuery, FleetMembersDto>
{
    public async ValueTask<FleetMembersDto> Handle(GetFleetMembersQuery request, CancellationToken cancellationToken)
    {
        var drivers = await (
            from fd in db.FleetDrivers.AsNoTracking()
            where fd.FleetId == request.FleetId
            join d in db.Drivers on fd.DriverId equals d.Id
            orderby d.Name
            select new FleetMemberDto(d.Id, d.PublicId, d.Name)).ToListAsync(cancellationToken);

        var vehicles = await (
            from fv in db.FleetVehicles.AsNoTracking()
            where fv.FleetId == request.FleetId
            join v in db.Vehicles on fv.VehicleId equals v.Id
            orderby v.Name
            select new FleetMemberDto(v.Id, v.PublicId, v.Name)).ToListAsync(cancellationToken);

        return new FleetMembersDto(drivers, vehicles);
    }
}
