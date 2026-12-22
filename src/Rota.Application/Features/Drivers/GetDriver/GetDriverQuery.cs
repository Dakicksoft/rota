using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Drivers.GetDriver;

public sealed record GetDriverQuery(Guid Id) : IRequest<DriverDto?>;

internal sealed class GetDriverHandler(IApplicationDbContext db, IDateTime dateTime) : IRequestHandler<GetDriverQuery, DriverDto?>
{
    public async ValueTask<DriverDto?> Handle(GetDriverQuery request, CancellationToken cancellationToken) =>
        await db.Drivers.AsNoTracking()
            .Where(d => d.Id == request.Id)
            .Select(DriverProjections.ToDtoAt(dateTime.Now - Domain.Entities.Driver.OnlineWindow))
            .FirstOrDefaultAsync(cancellationToken);
}
