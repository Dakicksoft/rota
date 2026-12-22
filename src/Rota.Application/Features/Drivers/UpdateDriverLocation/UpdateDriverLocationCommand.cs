using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Drivers.UpdateDriverLocation;

/// <summary>
/// Sürücü konumunu günceller ve bir <c>Position</c> kırıntısı yazar (gerçek-zamanlı takibin temeli,
/// Faz 2f). Mobil sürücü uygulaması periyodik çağırır.
/// </summary>
public sealed record UpdateDriverLocationCommand(
    Guid DriverId, double Longitude, double Latitude, double? Heading, double? Speed, double? Altitude)
    : IRequest<bool>;

internal sealed class UpdateDriverLocationHandler(
    IApplicationDbContext db, IDateTime dateTime, ICurrentUserAccessor currentUser, IRealtimeNotifier realtime)
    : IRequestHandler<UpdateDriverLocationCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateDriverLocationCommand request, CancellationToken cancellationToken)
    {
        var driver = await db.Drivers.FirstOrDefaultAsync(d => d.Id == request.DriverId, cancellationToken);
        if (driver is null)
            return false;

        var now = dateTime.Now;
        driver.UpdateLocation(request.Longitude, request.Latitude, now, request.Heading, request.Speed, request.Altitude);

        db.Positions.Add(Position.Record(
            "driver", driver.Id, request.Longitude, request.Latitude, now,
            heading: request.Heading, speed: request.Speed, altitude: request.Altitude, orderId: driver.CurrentJobId));

        await db.SaveChangesAsync(cancellationToken);

        // Canlı harita yayını (company + driver + varsa order grubuna).
        if (currentUser.CompanyId is { } companyId)
            await realtime.DriverLocationChangedAsync(companyId, new DriverLocationEvent(
                driver.Id, request.Longitude, request.Latitude, request.Heading, request.Speed, now, driver.CurrentJobId,
                driver.Name),
                cancellationToken);

        return true;
    }
}
