using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Places.GetPlace;

/// <summary>Tek bir adresi döner (şirket kapsamı query filter ile). Yoksa null.</summary>
public sealed record GetPlaceQuery(Guid Id) : IRequest<PlaceDto?>;

internal sealed class GetPlaceHandler(IApplicationDbContext db) : IRequestHandler<GetPlaceQuery, PlaceDto?>
{
    public async ValueTask<PlaceDto?> Handle(GetPlaceQuery request, CancellationToken cancellationToken)
    {
        return await db.Places
            .AsNoTracking()
            .Where(p => p.Id == request.Id)
            .Select(PlaceProjections.ToDto)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
