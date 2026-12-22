using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;

namespace Rota.Application.Features.Places.GetPlaces;

/// <summary>Aktif şirketin adreslerini sayfalı döner (opsiyonel ad/şehir araması).</summary>
public sealed record GetPlacesQuery(int Page = 1, int PageSize = 20, string? Search = null)
    : IRequest<PaginatedResult<PlaceDto>>;

internal sealed class GetPlacesHandler(IApplicationDbContext db)
    : IRequestHandler<GetPlacesQuery, PaginatedResult<PlaceDto>>
{
    public async ValueTask<PaginatedResult<PlaceDto>> Handle(GetPlacesQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Places.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            // Provider-agnostik büyük/küçük-harf duyarsız arama (LOWER(col) LIKE '%s%').
            var s = request.Search.Trim().ToLower();
            query = query.Where(p =>
                p.Name.ToLower().Contains(s) ||
                (p.City != null && p.City.ToLower().Contains(s)));
        }

        var ordered = query.OrderByDescending(p => p.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered
            .Skip((page - 1) * size)
            .Take(size)
            .Select(PlaceProjections.ToDto)
            .ToListAsync(cancellationToken);

        return new PaginatedResult<PlaceDto>(items, total, page, size);
    }
}
