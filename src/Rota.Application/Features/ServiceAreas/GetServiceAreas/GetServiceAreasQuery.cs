using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Geo;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.ServiceAreas.GetServiceAreas;

/// <summary>Aktif şirketin hizmet alanları (sınırlarıyla). Harita UI'ı tümünü yükler.</summary>
public sealed record GetServiceAreasQuery : IRequest<IReadOnlyList<ServiceAreaDto>>;

internal sealed class GetServiceAreasHandler(IApplicationDbContext db)
    : IRequestHandler<GetServiceAreasQuery, IReadOnlyList<ServiceAreaDto>>
{
    public async ValueTask<IReadOnlyList<ServiceAreaDto>> Handle(GetServiceAreasQuery request, CancellationToken cancellationToken)
    {
        // Border geometrisini bellek-içi koordinata çevirdiğimiz için entity'leri çekiyoruz.
        var entities = await db.ServiceAreas
            .AsNoTracking()
            .OrderBy(s => s.Name)
            .ToListAsync(cancellationToken);

        return entities
            .Select(s => new ServiceAreaDto(
                s.Id, s.PublicId, s.Name, s.Type, s.Country, s.ParentId,
                s.Color, s.StrokeColor, s.Status, GeoCoordinates.Rings(s.Border), s.Created))
            .ToList();
    }
}
