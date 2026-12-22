using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Orders.GetOrderTracking;

public sealed record TrackingStatusDto(
    string Status, string Code, string? Details, bool Complete, double? Longitude, double? Latitude, DateTime? At);

public sealed record OrderTrackingDto(string TrackingNumber, Guid OwnerId, string OwnerType, IReadOnlyList<TrackingStatusDto> History);

/// <summary>Takip kodundan sipariş takip geçmişini (zaman çizelgesi) döner.</summary>
public sealed record GetOrderTrackingQuery(string TrackingCode) : IRequest<OrderTrackingDto?>;

internal sealed class GetOrderTrackingHandler(IApplicationDbContext db) : IRequestHandler<GetOrderTrackingQuery, OrderTrackingDto?>
{
    public async ValueTask<OrderTrackingDto?> Handle(GetOrderTrackingQuery request, CancellationToken cancellationToken)
    {
        var code = request.TrackingCode.Trim();
        var trackingNumber = await db.TrackingNumbers.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Code == code, cancellationToken);
        if (trackingNumber is null)
            return null;

        var history = await db.TrackingStatuses.AsNoTracking()
            .Where(s => s.TrackingNumberId == trackingNumber.Id)
            .OrderBy(s => s.Created)
            .Select(s => new TrackingStatusDto(
                s.Status, s.Code, s.Details, s.Complete,
                s.Location != null ? s.Location.X : (double?)null,
                s.Location != null ? s.Location.Y : (double?)null,
                s.Created))
            .ToListAsync(cancellationToken);

        return new OrderTrackingDto(trackingNumber.Code, trackingNumber.OwnerId, trackingNumber.OwnerType, history);
    }
}
