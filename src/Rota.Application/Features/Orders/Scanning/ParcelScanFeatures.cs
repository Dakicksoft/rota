using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Domain.Scanning;

namespace Rota.Application.Features.Orders.Scanning;

public sealed record ParcelScanDto(
    Guid Id, Guid OrderId, Guid? ParcelId, string? ParcelName, Guid? WaypointId,
    string Barcode, ParcelScanType ScanType, string ScanTypeLabel,
    ParcelScanResult Result, string ResultLabel, DateTime ScannedAt, string? Note);

/// <summary>Okutmanın anlık cevabı — sürücünün ekranında görünen şey.</summary>
public sealed record ScanResultDto(
    ParcelScanResult Result, string ResultLabel, string Message,
    Guid? ParcelId, string? ParcelName, int ScannedCount, int ExpectedCount);

public sealed record ScanReconciliationDto(
    int ExpectedCount, int ScannedCount, bool IsComplete,
    IReadOnlyList<string> MissingParcels, IReadOnlyList<string> ExtraBarcodes);

// ── Okutma ───────────────────────────────────────────────────────────────────
public sealed record ScanParcelCommand(
    Guid OrderId, string Barcode, ParcelScanType ScanType, Guid? WaypointId,
    double? Latitude, double? Longitude) : IRequest<ScanResultDto?>;

internal sealed class ScanParcelHandler(
    IApplicationDbContext db, IDateTime dateTime, ICurrentUserAccessor currentUser)
    : IRequestHandler<ScanParcelCommand, ScanResultDto?>
{
    public async ValueTask<ScanResultDto?> Handle(
        ScanParcelCommand request, CancellationToken cancellationToken)
    {
        var context = await ScanContext.LoadAsync(db, request.OrderId, request.WaypointId, cancellationToken);
        if (context is null) return null;

        var alreadyScanned = await db.ParcelScans.AsNoTracking()
            .Where(s => s.OrderId == request.OrderId
                        && s.ScanType == request.ScanType
                        && s.WaypointId == request.WaypointId
                        && s.Result == ParcelScanResult.Matched
                        && s.ParcelId != null)
            .Select(s => s.ParcelId!.Value)
            .ToListAsync(cancellationToken);

        var verification = ScanVerifier.Verify(
            request.Barcode, context.Parcels, context.WaypointPlaceId, alreadyScanned.ToHashSet());

        // Başarısız okutma da kaydedilir: yanlış kutunun araca girdiğini gösteren tek iz odur.
        var scan = ParcelScan.Create(
            request.OrderId, request.Barcode, request.ScanType, verification.Result,
            dateTime.Now, verification.ParcelId, request.WaypointId,
            driverId: null, request.Latitude, request.Longitude);

        scan.CompanyId = context.CompanyId;
        db.ParcelScans.Add(scan);
        await db.SaveChangesAsync(cancellationToken);

        var scannedCount = alreadyScanned.Count +
            (verification.Result == ParcelScanResult.Matched ? 1 : 0);

        var expected = ScanVerifier.Reconcile(
            context.Parcels, context.WaypointPlaceId, alreadyScanned.ToHashSet());

        return new ScanResultDto(
            verification.Result, ParcelScan.Label(verification.Result), verification.Message,
            verification.ParcelId, verification.ParcelName, scannedCount, expected.ExpectedCount);
    }
}

// ── Geçmiş ve mutabakat ──────────────────────────────────────────────────────
public sealed record GetParcelScansQuery(Guid OrderId) : IRequest<IReadOnlyList<ParcelScanDto>>;

internal sealed class GetParcelScansHandler(IApplicationDbContext db)
    : IRequestHandler<GetParcelScansQuery, IReadOnlyList<ParcelScanDto>>
{
    public async ValueTask<IReadOnlyList<ParcelScanDto>> Handle(
        GetParcelScansQuery request, CancellationToken cancellationToken)
    {
        var scans = await db.ParcelScans.AsNoTracking()
            .Where(s => s.OrderId == request.OrderId)
            .OrderByDescending(s => s.ScannedAt)
            .ToListAsync(cancellationToken);

        var parcelIds = scans.Where(s => s.ParcelId != null)
            .Select(s => s.ParcelId!.Value).Distinct().ToList();

        var names = await db.Parcels.AsNoTracking()
            .Where(p => parcelIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        return scans.Select(s => new ParcelScanDto(
            s.Id, s.OrderId, s.ParcelId,
            s.ParcelId is { } id ? names.GetValueOrDefault(id) : null,
            s.WaypointId, s.Barcode, s.ScanType, ParcelScan.Label(s.ScanType),
            s.Result, ParcelScan.Label(s.Result), s.ScannedAt, s.Note)).ToList();
    }
}

public sealed record GetScanReconciliationQuery(
    Guid OrderId, Guid? WaypointId, ParcelScanType ScanType = ParcelScanType.Delivery)
    : IRequest<ScanReconciliationDto?>;

internal sealed class GetScanReconciliationHandler(IApplicationDbContext db)
    : IRequestHandler<GetScanReconciliationQuery, ScanReconciliationDto?>
{
    public async ValueTask<ScanReconciliationDto?> Handle(
        GetScanReconciliationQuery request, CancellationToken cancellationToken)
    {
        var context = await ScanContext.LoadAsync(db, request.OrderId, request.WaypointId, cancellationToken);
        if (context is null) return null;

        var scans = await db.ParcelScans.AsNoTracking()
            .Where(s => s.OrderId == request.OrderId
                        && s.ScanType == request.ScanType
                        && s.WaypointId == request.WaypointId)
            .Select(s => new { s.ParcelId, s.Result, s.Barcode })
            .ToListAsync(cancellationToken);

        var scannedIds = scans
            .Where(s => s.Result == ParcelScanResult.Matched && s.ParcelId != null)
            .Select(s => s.ParcelId!.Value)
            .ToHashSet();

        var unknown = scans
            .Where(s => s.Result == ParcelScanResult.UnknownBarcode)
            .Select(s => s.Barcode)
            .ToList();

        var reconciliation = ScanVerifier.Reconcile(
            context.Parcels, context.WaypointPlaceId, scannedIds, unknown);

        return new ScanReconciliationDto(
            reconciliation.ExpectedCount, reconciliation.ScannedCount, reconciliation.IsComplete,
            reconciliation.Missing.Select(p => p.Name).ToList(),
            reconciliation.Extra);
    }
}

/// <summary>
/// Okutma için gereken sipariş bağlamı: koliler ve durağın adresi. İki sorgu da aynı
/// veriyi istediği için tek yerde toplandı.
/// </summary>
internal sealed record ScanContext(
    Guid CompanyId, IReadOnlyList<ScannableParcel> Parcels, Guid? WaypointPlaceId)
{
    public static async Task<ScanContext?> LoadAsync(
        IApplicationDbContext db, Guid orderId, Guid? waypointId, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new { o.Id, o.CompanyId, o.PayloadId })
            .FirstOrDefaultAsync(ct);

        if (order is null) return null;

        var parcels = await db.Parcels.AsNoTracking()
            .Where(p => p.PayloadId == order.PayloadId)
            .Select(p => new ScannableParcel(p.Id, p.Barcode, p.QrCode, p.DestinationId, p.Name))
            .ToListAsync(ct);

        Guid? placeId = null;
        if (waypointId is { } id)
            placeId = await db.Waypoints.AsNoTracking()
                .Where(w => w.Id == id)
                .Select(w => (Guid?)w.PlaceId)
                .FirstOrDefaultAsync(ct);

        return new ScanContext(order.CompanyId, parcels, placeId);
    }
}
