using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.Orders.GetOrder;

/// <summary>Sipariş detayı: sipariş + yük + koliler + duraklar + takip kodu ve geçmişi.</summary>
public sealed record GetOrderQuery(Guid Id) : IRequest<OrderDetailDto?>;

internal sealed class GetOrderHandler(IApplicationDbContext db) : IRequestHandler<GetOrderQuery, OrderDetailDto?>
{
    public async ValueTask<OrderDetailDto?> Handle(GetOrderQuery request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == request.Id, cancellationToken);
        if (order is null)
            return null;

        var payload = await db.Payloads.AsNoTracking()
            .Where(p => p.Id == order.PayloadId)
            .Select(p => new PayloadDto(p.Id, p.PublicId, p.PickupId, p.DropoffId, p.ReturnId,
                p.Type, p.CodAmount, p.CodCurrency, p.PaymentMethod))
            .FirstOrDefaultAsync(cancellationToken);

        var parcels = await db.Parcels.AsNoTracking()
            .Where(x => x.PayloadId == order.PayloadId)
            .Select(x => new ParcelDto(x.Id, x.PublicId, x.Name, x.Type, x.Weight, x.WeightUnit,
                x.DeclaredValue, x.Currency, x.Sku, x.Barcode, x.DestinationId))
            .ToListAsync(cancellationToken);

        var waypoints = await db.Waypoints.AsNoTracking()
            .Where(x => x.PayloadId == order.PayloadId)
            .OrderBy(x => x.Sequence)
            .Select(x => new OrderWaypointDto(x.Id, x.PublicId, x.PlaceId, x.Sequence, x.Type,
                x.TimeWindowStart, x.TimeWindowEnd, x.ServiceTime, x.PodRequired, x.Status))
            .ToListAsync(cancellationToken);

        string? trackingCode = null;
        IReadOnlyList<OrderTrackingStatusDto> history = [];
        if (order.TrackingNumberId is { } tnId)
        {
            trackingCode = await db.TrackingNumbers.AsNoTracking()
                .Where(t => t.Id == tnId).Select(t => t.Code).FirstOrDefaultAsync(cancellationToken);

            history = await db.TrackingStatuses.AsNoTracking()
                .Where(s => s.TrackingNumberId == tnId)
                .OrderBy(s => s.Created)
                .Select(s => new OrderTrackingStatusDto(s.Status, s.Code, s.Details, s.Complete, s.Created))
                .ToListAsync(cancellationToken);
        }

        return new OrderDetailDto(
            order.Id, order.PublicId, order.Type, order.Status,
            order.CustomerId, order.CustomerType, order.FacilitatorId, order.FacilitatorType,
            order.OrderConfigId, order.DriverAssignedId, order.VehicleAssignedId,
            order.Dispatched, order.DispatchedAt, order.Started, order.StartedAt,
            order.ScheduledAt, order.PodRequired, order.PodMethod, order.Notes, order.Created,
            trackingCode, payload, parcels, waypoints, history);
    }
}
