using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Manifests;

public sealed record ManifestOrderDto(
    Guid Id, Guid ManifestId, Guid OrderId, string OrderPublicId, string OrderStatus,
    int Sequence, double WeightKg, double VolumeM3, double Desi, double ChargeableWeightKg,
    int StopCount, long CostShare, decimal SharePercent, Guid? InvoiceId, string? Notes);

public sealed record ManifestLoadDto(
    Guid ManifestId, TransportMode Mode, CostAllocationBasis AllocationBasis,
    long LinehaulCost, double TotalWeightKg, double TotalVolumeM3,
    double TotalChargeableWeightKg, int OrderCount,
    double? VehicleMaxPayloadKg, double CapacityUsedPercent,
    IReadOnlyList<ManifestOrderDto> Orders);

// ── Seferdeki siparişler ─────────────────────────────────────────────────────
public sealed record GetManifestLoadQuery(Guid ManifestId) : IRequest<ManifestLoadDto?>;

internal sealed class GetManifestLoadHandler(IApplicationDbContext db)
    : IRequestHandler<GetManifestLoadQuery, ManifestLoadDto?>
{
    public async ValueTask<ManifestLoadDto?> Handle(
        GetManifestLoadQuery request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == request.ManifestId, cancellationToken);

        if (manifest is null) return null;

        var links = await db.ManifestOrders.AsNoTracking()
            .Where(mo => mo.ManifestId == request.ManifestId)
            .OrderBy(mo => mo.Sequence)
            .ToListAsync(cancellationToken);

        var orderIds = links.Select(l => l.OrderId).ToList();
        var orders = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.PublicId, o.Status })
            .ToDictionaryAsync(o => o.Id, cancellationToken);

        double? maxPayload = null;
        if (manifest.VehicleId is { } vehicleId)
            maxPayload = await db.Vehicles.AsNoTracking()
                .Where(v => v.Id == vehicleId)
                .Select(v => v.MaxPayloadKg)
                .FirstOrDefaultAsync(cancellationToken);

        var capacity = maxPayload is > 0
            ? Math.Round(manifest.TotalWeightKg * 100 / maxPayload.Value, 1)
            : 0;

        var lines = links.Select(l => new ManifestOrderDto(
            l.Id, l.ManifestId, l.OrderId,
            orders.GetValueOrDefault(l.OrderId)?.PublicId ?? "—",
            orders.GetValueOrDefault(l.OrderId)?.Status ?? "—",
            l.Sequence, l.WeightKg, l.VolumeM3, l.Desi, l.ChargeableWeightKg, l.StopCount,
            l.CostShare, l.SharePercent, l.InvoiceId, l.Notes)).ToList();

        return new ManifestLoadDto(
            manifest.Id, manifest.Mode, manifest.AllocationBasis, manifest.LinehaulCost,
            manifest.TotalWeightKg, manifest.TotalVolumeM3, manifest.TotalChargeableWeightKg,
            manifest.OrderCount, maxPayload, capacity, lines);
    }
}

// ── Sefere sipariş ekle / çıkar ──────────────────────────────────────────────
public sealed record AddOrderToManifestCommand(Guid ManifestId, Guid OrderId)
    : IRequest<ConsolidationResult>;

internal sealed class AddOrderToManifestHandler(IConsolidationService consolidation)
    : IRequestHandler<AddOrderToManifestCommand, ConsolidationResult>
{
    public async ValueTask<ConsolidationResult> Handle(
        AddOrderToManifestCommand request, CancellationToken cancellationToken) =>
        await consolidation.AddOrderAsync(request.ManifestId, request.OrderId, createStops: true, cancellationToken);
}

public sealed record RemoveOrderFromManifestCommand(Guid ManifestId, Guid OrderId) : IRequest<bool>;

internal sealed class RemoveOrderFromManifestHandler(IConsolidationService consolidation)
    : IRequestHandler<RemoveOrderFromManifestCommand, bool>
{
    public async ValueTask<bool> Handle(
        RemoveOrderFromManifestCommand request, CancellationToken cancellationToken) =>
        await consolidation.RemoveOrderAsync(request.ManifestId, request.OrderId, cancellationToken);
}

// ── Maliyet ve paylaştırma ───────────────────────────────────────────────────
public sealed record SetManifestCostingCommand(
    Guid ManifestId, long LinehaulCost, CostAllocationBasis Basis, TransportMode? Mode = null)
    : IRequest<bool>;

internal sealed class SetManifestCostingHandler(IApplicationDbContext db)
    : IRequestHandler<SetManifestCostingCommand, bool>
{
    public async ValueTask<bool> Handle(SetManifestCostingCommand request, CancellationToken cancellationToken)
    {
        var manifest = await db.Manifests.FirstOrDefaultAsync(m => m.Id == request.ManifestId, cancellationToken);
        if (manifest is null) return false;

        manifest.SetCosting(request.LinehaulCost, request.Basis);
        if (request.Mode is { } mode) manifest.SetMode(mode);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record AllocateManifestCostCommand(Guid ManifestId) : IRequest<AllocationSummary?>;

internal sealed class AllocateManifestCostHandler(IConsolidationService consolidation)
    : IRequestHandler<AllocateManifestCostCommand, AllocationSummary?>
{
    public async ValueTask<AllocationSummary?> Handle(
        AllocateManifestCostCommand request, CancellationToken cancellationToken) =>
        await consolidation.AllocateCostAsync(request.ManifestId, cancellationToken);
}

public sealed record PreviewManifestAllocationQuery(
    Guid ManifestId, long? Cost = null, CostAllocationBasis? Basis = null)
    : IRequest<AllocationSummary?>;

internal sealed class PreviewManifestAllocationHandler(IConsolidationService consolidation)
    : IRequestHandler<PreviewManifestAllocationQuery, AllocationSummary?>
{
    public async ValueTask<AllocationSummary?> Handle(
        PreviewManifestAllocationQuery request, CancellationToken cancellationToken) =>
        await consolidation.PreviewAllocationAsync(
            request.ManifestId, request.Cost, request.Basis, cancellationToken);
}
