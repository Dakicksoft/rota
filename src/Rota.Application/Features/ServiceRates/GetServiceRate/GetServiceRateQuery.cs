using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.ServiceRates.GetServiceRate;

public sealed record ServiceRateFeeDto(Guid Id, long Fee, double? Min, double? Max, Guid? ZoneId, Guid? ServiceAreaId, int Priority, bool IsFallback, string? Label);
public sealed record ServiceRateParcelFeeDto(Guid Id, long Fee, string? Size, double? MaxWeight, string? WeightUnit);
public sealed record ServiceRateDetailDto(ServiceRateDto Rate, IReadOnlyList<ServiceRateFeeDto> Fees, IReadOnlyList<ServiceRateParcelFeeDto> ParcelFees);

public sealed record GetServiceRateQuery(Guid Id) : IRequest<ServiceRateDetailDto?>;

internal sealed class GetServiceRateHandler(IApplicationDbContext db) : IRequestHandler<GetServiceRateQuery, ServiceRateDetailDto?>
{
    public async ValueTask<ServiceRateDetailDto?> Handle(GetServiceRateQuery request, CancellationToken cancellationToken)
    {
        var rate = await db.ServiceRates.AsNoTracking()
            .Where(r => r.Id == request.Id)
            .Select(ServiceRateProjections.ToDto)
            .FirstOrDefaultAsync(cancellationToken);
        if (rate is null)
            return null;

        var fees = await db.ServiceRateFees.AsNoTracking()
            .Where(f => f.ServiceRateId == request.Id)
            .Select(f => new ServiceRateFeeDto(f.Id, f.Fee, f.Min, f.Max, f.ZoneId, f.ServiceAreaId, f.Priority, f.IsFallback, f.Label))
            .ToListAsync(cancellationToken);

        var parcelFees = await db.ServiceRateParcelFees.AsNoTracking()
            .Where(p => p.ServiceRateId == request.Id)
            .Select(p => new ServiceRateParcelFeeDto(p.Id, p.Fee, p.Size, p.MaxWeight, p.WeightUnit))
            .ToListAsync(cancellationToken);

        return new ServiceRateDetailDto(rate, fees, parcelFees);
    }
}
