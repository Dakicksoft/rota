using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;

namespace Rota.Application.Features.Vendors.GetVendors;

/// <summary>Aktif şirketin tedarikçileri (opsiyonel ad araması), sayfalı.</summary>
public sealed record GetVendorsQuery(int Page = 1, int PageSize = 20, string? Search = null)
    : IRequest<PaginatedResult<VendorDto>>;

internal sealed class GetVendorsHandler(IApplicationDbContext db)
    : IRequestHandler<GetVendorsQuery, PaginatedResult<VendorDto>>
{
    public async ValueTask<PaginatedResult<VendorDto>> Handle(GetVendorsQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Vendors.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim().ToLower();
            query = query.Where(v => v.Name.ToLower().Contains(s));
        }

        var ordered = query.OrderByDescending(v => v.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered
            .Skip((page - 1) * size).Take(size)
            .Select(VendorProjections.ToDto)
            .ToListAsync(cancellationToken);

        return new PaginatedResult<VendorDto>(items, total, page, size);
    }
}
