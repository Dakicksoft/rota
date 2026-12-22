using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;

namespace Rota.Application.Features.ServiceRates.GetServiceRates;

/// <summary>Aktif şirketin tarifeleri, sayfalı.</summary>
public sealed record GetServiceRatesQuery(int Page = 1, int PageSize = 20) : IRequest<PaginatedResult<ServiceRateDto>>;

internal sealed class GetServiceRatesHandler(IApplicationDbContext db)
    : IRequestHandler<GetServiceRatesQuery, PaginatedResult<ServiceRateDto>>
{
    public async ValueTask<PaginatedResult<ServiceRateDto>> Handle(GetServiceRatesQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.ServiceRates.AsNoTracking().OrderByDescending(r => r.Created);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((page - 1) * size).Take(size)
            .Select(ServiceRateProjections.ToDto)
            .ToListAsync(cancellationToken);

        return new PaginatedResult<ServiceRateDto>(items, total, page, size);
    }
}
