using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Zones.DeleteZone;

/// <summary>Bölgeyi siler (soft-delete). Şirket kapsamı query filter ile güvence altında.</summary>
public sealed record DeleteZoneCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteZoneHandler(IApplicationDbContext db) : IRequestHandler<DeleteZoneCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteZoneCommand request, CancellationToken cancellationToken)
    {
        var zone = await db.Zones.FirstOrDefaultAsync(z => z.Id == request.Id, cancellationToken);
        if (zone is null)
            return false;

        db.Zones.Remove(zone);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
