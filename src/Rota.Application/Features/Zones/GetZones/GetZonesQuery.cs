using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Geo;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Zones.GetZones;

/// <summary>Aktif şirketin bölgeleri (opsiyonel hizmet alanına göre filtreli), sınırlarıyla.</summary>
public sealed record GetZonesQuery(Guid? ServiceAreaId = null) : IRequest<IReadOnlyList<ZoneDto>>;

internal sealed class GetZonesHandler(IApplicationDbContext db) : IRequestHandler<GetZonesQuery, IReadOnlyList<ZoneDto>>
{
    public async ValueTask<IReadOnlyList<ZoneDto>> Handle(GetZonesQuery request, CancellationToken cancellationToken)
    {
        var query = db.Zones.AsNoTracking();
        if (request.ServiceAreaId is { } serviceAreaId)
            query = query.Where(z => z.ServiceAreaId == serviceAreaId);

        var entities = await query.OrderBy(z => z.Name).ToListAsync(cancellationToken);

        return entities
            .Select(z => new ZoneDto(
                z.Id, z.PublicId, z.ServiceAreaId, z.Name, z.Description,
                z.Color, z.StrokeColor, z.Status, GeoCoordinates.Ring(z.Border), z.Created))
            .ToList();
    }
}
