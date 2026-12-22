using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;

namespace Rota.Application.Features.Drivers.GetDrivers;

/// <summary>Aktif şirketin sürücüleri (opsiyonel durum + ad araması), sayfalı.</summary>
public sealed record GetDriversQuery(int Page = 1, int PageSize = 20, string? Status = null, string? Search = null)
    : IRequest<PaginatedResult<DriverDto>>;

internal sealed class GetDriversHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<GetDriversQuery, PaginatedResult<DriverDto>>
{
    public async ValueTask<PaginatedResult<DriverDto>> Handle(GetDriversQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Drivers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var status = request.Status.Trim().ToLower();
            query = query.Where(d => d.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim().ToLower();
            query = query.Where(d => d.Name.ToLower().Contains(s));
        }

        var ordered = query.OrderByDescending(d => d.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered
            .Skip((page - 1) * size).Take(size)
            .Select(DriverProjections.ToDtoAt(dateTime.Now - Domain.Entities.Driver.OnlineWindow))
            .ToListAsync(cancellationToken);

        return new PaginatedResult<DriverDto>(items, total, page, size);
    }
}
