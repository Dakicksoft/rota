using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Orders.Lifecycle;

/// <summary>Bir yardımcı: siparişin takip numarasına yeni bir durum satırı ekler.</summary>
internal static class TrackingAppend
{
    public static void Append(IApplicationDbContext db, Order order, string status, string code, string? details = null)
    {
        if (order.TrackingNumberId is { } tnId)
            db.TrackingStatuses.Add(TrackingStatus.Create(tnId, status, code, details));
    }
}

// ── Durum güncelle ───────────────────────────────────────────────────────────

/// <summary>Sipariş durumunu değiştirir ve takip geçmişine bir satır ekler.</summary>
public sealed record UpdateOrderStatusCommand(Guid Id, string Status, string? Code, string? Details) : IRequest<bool>;

internal sealed class UpdateOrderStatusHandler(
    IApplicationDbContext db, ICurrentUserAccessor currentUser, IRealtimeNotifier realtime, IDateTime dateTime)
    : IRequestHandler<UpdateOrderStatusCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateOrderStatusCommand request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == request.Id, cancellationToken);
        if (order is null)
            return false;

        order.SetStatus(request.Status);
        TrackingAppend.Append(db, order, request.Status, request.Code ?? request.Status.ToUpperInvariant(), request.Details);
        await db.SaveChangesAsync(cancellationToken);

        if (currentUser.CompanyId is { } companyId)
            await realtime.OrderActivityChangedAsync(companyId,
                new OrderActivityEvent(order.Id, order.Status, request.Code, order.DriverAssignedId, dateTime.Now), cancellationToken);

        return true;
    }
}

// ── Atama ────────────────────────────────────────────────────────────────────

/// <summary>Siparişe sürücü/araç atar (temel; adhoc closest-driver + Flow doğrulaması Faz 2d).</summary>
public sealed record AssignOrderCommand(Guid Id, Guid? DriverId, Guid? VehicleId) : IRequest<bool>;

internal sealed class AssignOrderHandler(
    IApplicationDbContext db, ICurrentUserAccessor currentUser, IRealtimeNotifier realtime, IDateTime dateTime)
    : IRequestHandler<AssignOrderCommand, bool>
{
    public async ValueTask<bool> Handle(AssignOrderCommand request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == request.Id, cancellationToken);
        if (order is null)
            return false;

        order.Assign(request.DriverId, request.VehicleId);

        // Sürücünün güncel işini de senkronla.
        if (request.DriverId is { } driverId)
        {
            var driver = await db.Drivers.FirstOrDefaultAsync(d => d.Id == driverId, cancellationToken);
            driver?.AssignToJob(order.Id);
        }

        TrackingAppend.Append(db, order, "Atandı", "ASSIGNED");
        await db.SaveChangesAsync(cancellationToken);

        if (currentUser.CompanyId is { } companyId)
            await realtime.OrderAssignedAsync(companyId,
                new OrderActivityEvent(order.Id, order.Status, "ASSIGNED", order.DriverAssignedId, dateTime.Now), cancellationToken);

        return true;
    }
}

// ── İptal ────────────────────────────────────────────────────────────────────

public sealed record CancelOrderCommand(Guid Id) : IRequest<bool>;

internal sealed class CancelOrderHandler(
    IApplicationDbContext db, ICurrentUserAccessor currentUser, IRealtimeNotifier realtime, IDateTime dateTime)
    : IRequestHandler<CancelOrderCommand, bool>
{
    public async ValueTask<bool> Handle(CancelOrderCommand request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == request.Id, cancellationToken);
        if (order is null)
            return false;

        order.Cancel();
        TrackingAppend.Append(db, order, "İptal edildi", "CANCELED");
        await db.SaveChangesAsync(cancellationToken);

        if (currentUser.CompanyId is { } companyId)
            await realtime.OrderActivityChangedAsync(companyId,
                new OrderActivityEvent(order.Id, order.Status, "CANCELED", order.DriverAssignedId, dateTime.Now), cancellationToken);

        return true;
    }
}
