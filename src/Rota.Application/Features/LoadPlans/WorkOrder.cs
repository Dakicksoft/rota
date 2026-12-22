using FluentValidation;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Application.Features.LoadPlans;

/// <summary>Planın iş emri; kaydedilmemişse araç ve seferden doldurulmuş öneri.</summary>
/// <param name="IsSaved">Alanlar planda kayıtlı mı, yoksa yalnız öneri mi.</param>
public sealed record WorkOrderDto(LoadPlanWorkOrder WorkOrder, bool IsSaved);

public sealed record GetWorkOrderQuery(Guid PlanId) : IRequest<WorkOrderDto?>;

internal sealed class GetWorkOrderHandler(IApplicationDbContext db) : IRequestHandler<GetWorkOrderQuery, WorkOrderDto?>
{
    private sealed record Stop(string? Name, string? City, string? Country);

    public async ValueTask<WorkOrderDto?> Handle(GetWorkOrderQuery request, CancellationToken cancellationToken)
    {
        var plan = await db.LoadPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.PlanId, cancellationToken);
        if (plan is null) return null;
        if (plan.WorkOrder is { } saved) return new(saved, true);

        var truckId = plan.VehicleId;
        Guid? driverId = null, trailerId = null, loadingId = null, deliveryId = null;
        if (plan is { Source: LoadPlanSource.Manifest, SourceId: { } manifestId })
        {
            var manifest = await db.Manifests.AsNoTracking().Where(m => m.Id == manifestId)
                .Select(m => new { m.DriverId, m.TrailerId, m.VehicleId }).FirstOrDefaultAsync(cancellationToken);
            // Plan çekiciye de dorseye de yapılmış olabilir; ikisi de değilse seferin sürücüsü ve
            // dorsesi bu araca ait değildir.
            if (manifest is not null && (manifest.VehicleId == plan.VehicleId || manifest.TrailerId == plan.VehicleId))
                (driverId, truckId, trailerId) = (manifest.DriverId, manifest.VehicleId ?? truckId, manifest.TrailerId);

            var stops = await db.ManifestStops.AsNoTracking()
                .Where(s => s.ManifestId == manifestId && s.PlaceId != null)
                .OrderBy(s => s.Sequence).Select(s => new { s.PlaceId, s.StopType })
                .ToListAsync(cancellationToken);
            loadingId = stops.FirstOrDefault(s => s.StopType == "pickup")?.PlaceId;
            deliveryId = stops.LastOrDefault(s => s.StopType == "dropoff")?.PlaceId;
        }
        else if (plan is { Source: LoadPlanSource.Order, SourceId: { } orderId })
        {
            var order = await db.Orders.AsNoTracking().Where(o => o.Id == orderId)
                .Select(o => new { o.PayloadId, o.DriverAssignedId, o.VehicleAssignedId })
                .FirstOrDefaultAsync(cancellationToken);
            if (order is not null)
            {
                if (order.VehicleAssignedId == plan.VehicleId) driverId = order.DriverAssignedId;
                var payload = await db.Payloads.AsNoTracking().Where(p => p.Id == order.PayloadId)
                    .Select(p => new { p.PickupId, p.DropoffId }).FirstOrDefaultAsync(cancellationToken);
                (loadingId, deliveryId) = (payload?.PickupId, payload?.DropoffId);
            }
        }

        var vehicles = await db.Vehicles.AsNoTracking()
            .Where(v => v.Id == truckId || v.Id == trailerId)
            .ToDictionaryAsync(v => v.Id, v => v.PlateNumber, cancellationToken);
        var places = await db.Places.AsNoTracking()
            .Where(p => p.Id == loadingId || p.Id == deliveryId)
            .ToDictionaryAsync(p => p.Id, p => new Stop(p.Name, p.City, p.Country), cancellationToken);
        var driver = driverId is null
            ? null
            : await db.Drivers.AsNoTracking().Where(d => d.Id == driverId)
                .Select(d => d.Name).FirstOrDefaultAsync(cancellationToken);

        var loading = loadingId is { } l ? places.GetValueOrDefault(l) : null;
        var delivery = deliveryId is { } d2 ? places.GetValueOrDefault(d2) : null;

        return new(new LoadPlanWorkOrder(
            Plate: vehicles.GetValueOrDefault(truckId),
            TrailerPlate: trailerId is { } t && t != truckId ? vehicles.GetValueOrDefault(t) : null,
            DriverName: driver,
            LoadingPlace: Describe(loading), DeliveryPlace: Describe(delivery),
            LoadingCountry: loading?.Country, DeliveryCountry: delivery?.Country).Normalized(), false);
    }

    private static string? Describe(Stop? place) => place is null
        ? null
        : string.Join(", ", new[] { place.Name, place.City }.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct());
}

/// <summary>İş emri alanlarını planla saklar; hepsi boşsa kayıt silinir ve öneriye dönülür.</summary>
public sealed record SaveWorkOrderCommand(Guid PlanId, LoadPlanWorkOrder WorkOrder)
    : IRequest<bool>, IRequiresValidation;

public sealed class SaveWorkOrderValidator : AbstractValidator<SaveWorkOrderCommand>
{
    public SaveWorkOrderValidator() =>
        RuleFor(x => x.WorkOrder).Cascade(CascadeMode.Stop).NotNull().Must(w => w.FitsLimits())
            .WithMessage("İş emri alanlarından biri çok uzun.");
}

internal sealed class SaveWorkOrderHandler(IApplicationDbContext db) : IRequestHandler<SaveWorkOrderCommand, bool>
{
    public async ValueTask<bool> Handle(SaveWorkOrderCommand request, CancellationToken cancellationToken)
    {
        // Yerleşimden bağımsız bir alan: eşzamanlılık belirteci artmaz. Araya bir kutu taşıması
        // girip yazmayı düşürürse plan yeniden okunup bir kez daha denenir.
        for (var attempt = 1; ; attempt++)
        {
            var plan = await db.LoadPlans.FirstOrDefaultAsync(p => p.Id == request.PlanId, cancellationToken);
            if (plan is null) return false;

            plan.SetWorkOrder(request.WorkOrder);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return true;
            }
            catch (DbUpdateConcurrencyException ex) when (attempt < 3)
            {
                foreach (var entry in ex.Entries) await entry.ReloadAsync(cancellationToken);
            }
        }
    }
}
