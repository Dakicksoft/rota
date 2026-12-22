using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;

namespace Rota.Application.Features.Storefront.Stores;

/// <summary>Aktif şirketin mağazaları (ada göre arama), sayfalı.</summary>
public sealed record GetStoresQuery(int Page = 1, int PageSize = 20, string? Search = null, bool? Online = null)
    : IRequest<PaginatedResult<StoreDto>>;

internal sealed class GetStoresHandler(IApplicationDbContext db)
    : IRequestHandler<GetStoresQuery, PaginatedResult<StoreDto>>
{
    public async ValueTask<PaginatedResult<StoreDto>> Handle(GetStoresQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Stores.AsNoTracking();
        if (request.Online is { } online) query = query.Where(s => s.Online == online);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim().ToLower();
            query = query.Where(x => x.Name.ToLower().Contains(s) || x.Slug.Contains(s));
        }

        var ordered = query.OrderByDescending(s => s.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered
            .Skip((page - 1) * size).Take(size)
            .Select(StoreProjections.ToDto)
            .ToListAsync(cancellationToken);

        return new PaginatedResult<StoreDto>(items, total, page, size);
    }
}

/// <summary>Mağaza detayı: şubeler (adres adı/konumuyla) + çalışma saatleri.</summary>
public sealed record GetStoreQuery(Guid Id) : IRequest<StoreDetailDto?>;

internal sealed class GetStoreHandler(IApplicationDbContext db) : IRequestHandler<GetStoreQuery, StoreDetailDto?>
{
    public async ValueTask<StoreDetailDto?> Handle(GetStoreQuery request, CancellationToken cancellationToken)
    {
        var store = await db.Stores.AsNoTracking()
            .Where(s => s.Id == request.Id)
            .Select(StoreProjections.ToDto)
            .FirstOrDefaultAsync(cancellationToken);

        if (store is null) return null;

        // Şube adresleri Fleet-Ops Place'inde durur (gevşek Guid referansı) — konum/ad için join.
        var locations = await (
            from l in db.StoreLocations.AsNoTracking().Where(l => l.StoreId == request.Id)
            join p in db.Places.AsNoTracking() on l.PlaceId equals p.Id into places
            from p in places.DefaultIfEmpty()
            select new StoreLocationDto(
                l.Id, l.PublicId, l.StoreId, l.PlaceId, l.Name,
                p != null ? p.Name : null,
                p != null && p.Location != null ? p.Location.X : null,
                p != null && p.Location != null ? p.Location.Y : null))
            .ToListAsync(cancellationToken);

        var locationIds = locations.Select(l => l.Id).ToList();
        var hours = await db.StoreHours.AsNoTracking()
            .Where(h => locationIds.Contains(h.StoreLocationId))
            .OrderBy(h => h.DayOfWeek).ThenBy(h => h.Start)
            .Select(StoreProjections.HourToDto)
            .ToListAsync(cancellationToken);

        return new StoreDetailDto(store, locations, hours);
    }
}
