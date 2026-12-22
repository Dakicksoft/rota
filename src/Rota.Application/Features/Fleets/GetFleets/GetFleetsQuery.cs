using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;

namespace Rota.Application.Features.Fleets.GetFleets;

/// <summary>Aktif şirketin filoları (opsiyonel ad araması), sayfalı.</summary>
public sealed record GetFleetsQuery(int Page = 1, int PageSize = 20, string? Search = null)
    : IRequest<PaginatedResult<FleetDto>>;

internal sealed class GetFleetsHandler(IApplicationDbContext db) : IRequestHandler<GetFleetsQuery, PaginatedResult<FleetDto>>
{
    public async ValueTask<PaginatedResult<FleetDto>> Handle(GetFleetsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Fleets.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim().ToLower();
            query = query.Where(f => f.Name.ToLower().Contains(s));
        }

        var ordered = query.OrderByDescending(f => f.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered
            .Skip((page - 1) * size).Take(size)
            .Select(FleetProjections.ToDto)
            .ToListAsync(cancellationToken);

        return new PaginatedResult<FleetDto>(items, total, page, size);
    }
}
