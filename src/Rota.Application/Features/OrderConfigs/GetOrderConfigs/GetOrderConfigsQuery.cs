using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.OrderConfigs.GetOrderConfigs;

/// <summary>Aktif şirketin sipariş yapılandırmaları (az sayıda olduğundan sayfasız).</summary>
public sealed record GetOrderConfigsQuery : IRequest<IReadOnlyList<OrderConfigDto>>;

internal sealed class GetOrderConfigsHandler(IApplicationDbContext db)
    : IRequestHandler<GetOrderConfigsQuery, IReadOnlyList<OrderConfigDto>>
{
    public async ValueTask<IReadOnlyList<OrderConfigDto>> Handle(GetOrderConfigsQuery request, CancellationToken cancellationToken) =>
        await db.OrderConfigs.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(OrderConfigProjections.ToDto)
            .ToListAsync(cancellationToken);
}
