using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Fleets.GetFleet;

public sealed record GetFleetQuery(Guid Id) : IRequest<FleetDto?>;

internal sealed class GetFleetHandler(IApplicationDbContext db) : IRequestHandler<GetFleetQuery, FleetDto?>
{
    public async ValueTask<FleetDto?> Handle(GetFleetQuery request, CancellationToken cancellationToken) =>
        await db.Fleets.AsNoTracking()
            .Where(f => f.Id == request.Id)
            .Select(FleetProjections.ToDto)
            .FirstOrDefaultAsync(cancellationToken);
}
