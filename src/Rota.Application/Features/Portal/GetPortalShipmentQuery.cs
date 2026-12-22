using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Flow;

namespace Rota.Application.Features.Portal;

/// <summary>Sevkiyatın bir durağı — müşteriye adresiyle gösteriliyor.</summary>
/// <param name="Address">Tek satıra indirilmiş adres; portalda satır satır göstermek yer kaplıyor.</param>
public sealed record PortalStopDto(
    int Sequence, string? Type, string PlaceName, string? Address,
    DateTime? WindowStart, DateTime? WindowEnd, string Status, string StatusLabel, bool PodRequired);

/// <summary>Takip zaman çizelgesinin bir satırı.</summary>
public sealed record PortalTrackingEventDto(
    string Status, string? Details, bool Complete, DateTime? At);

/// <summary>Sevkiyatın kolisi. Müşteri neyin gönderildiğini görebilmeli.</summary>
public sealed record PortalParcelDto(string Name, string? Type, double? Weight, string? WeightUnit);

/// <summary>
/// Portalda gösterilen sevkiyat detayı.
///
/// <para>Konsolun <c>OrderDetailDto</c>'sundan ayrı tutuluyor. Müşterinin görmesi
/// gereken şeyler farklı: adres adı yerine tam adres, sürücü/araç kimliği yerine hiçbir
/// şey. Ortak DTO kullanmak, ya müşteriye operasyonel iç bilgi sızdırmak ya da konsolu
/// kırpmak demekti.</para>
/// </summary>
public sealed record PortalShipmentDto(
    Guid Id, string PublicId, string Type, string TypeLabel,
    string Status, string StatusLabel,
    DateTime? ScheduledAt, DateTime? Created, string? TrackingCode, string? Notes,
    bool PodRequired, bool HasProof,
    IReadOnlyList<PortalStopDto> Stops,
    IReadOnlyList<PortalParcelDto> Parcels,
    IReadOnlyList<PortalTrackingEventDto> Timeline);

/// <summary>
/// Müşterinin kendi sevkiyatının detayı.
///
/// <para><b>Sahiplik burada doğrulanıyor:</b> <paramref name="CustomerId"/> oturumdan
/// geliyor ve sipariş ona ait değilse sorgu <c>null</c> dönüyor. Kimliği istekten almak,
/// müşteri numarasını değiştiren birinin başkasının sevkiyatını görmesi demekti.</para>
/// </summary>
public sealed record GetPortalShipmentQuery(Guid OrderId, Guid CustomerId)
    : IRequest<PortalShipmentDto?>;

internal sealed class GetPortalShipmentHandler(IApplicationDbContext db)
    : IRequestHandler<GetPortalShipmentQuery, PortalShipmentDto?>
{
    public async ValueTask<PortalShipmentDto?> Handle(
        GetPortalShipmentQuery request, CancellationToken cancellationToken)
    {
        // Kiracı kapsamı global süzgeçten; müşteri kapsamı burada. İkisi birlikte:
        // başka şirketin ya da aynı şirketteki başka müşterinin siparişi görünmüyor.
        var order = await db.Orders.AsNoTracking()
            .FirstOrDefaultAsync(
                o => o.Id == request.OrderId && o.CustomerId == request.CustomerId,
                cancellationToken);

        if (order is null) return null;

        var parcels = await db.Parcels.AsNoTracking()
            .Where(p => p.PayloadId == order.PayloadId)
            .Select(p => new PortalParcelDto(p.Name, p.Type, p.Weight, p.WeightUnit))
            .ToListAsync(cancellationToken);

        // Duraklar adresleriyle birlikte: müşteriye PlaceId göstermenin anlamı yok.
        var stops = await db.Waypoints.AsNoTracking()
            .Where(w => w.PayloadId == order.PayloadId)
            .OrderBy(w => w.Sequence)
            .Join(db.Places.AsNoTracking(), w => w.PlaceId, p => p.Id, (w, p) => new
            {
                w.Sequence, w.Type, w.TimeWindowStart, w.TimeWindowEnd, w.Status, w.PodRequired,
                PlaceName = p.Name,
                p.Street1, p.Neighborhood, p.District, p.City, p.Province,
            })
            .ToListAsync(cancellationToken);

        var trackingCode = order.TrackingNumberId is { } tnId
            ? await db.TrackingNumbers.AsNoTracking()
                .Where(t => t.Id == tnId).Select(t => t.Code).FirstOrDefaultAsync(cancellationToken)
            : null;

        var timeline = order.TrackingNumberId is { } id
            ? await db.TrackingStatuses.AsNoTracking()
                .Where(s => s.TrackingNumberId == id)
                .OrderBy(s => s.Created)
                .Select(s => new PortalTrackingEventDto(s.Status, s.Details, s.Complete, s.Created))
                .ToListAsync(cancellationToken)
            : [];

        // Kanıtın kendisi (imza/fotoğraf) burada dönmüyor, yalnızca var olup olmadığı.
        // Dosyayı indirmek ayrı bir istek ve ayrı bir yetki kontrolü gerektiriyor.
        var hasProof = await db.Proofs.AsNoTracking()
            .AnyAsync(p => p.OrderId == order.Id, cancellationToken);

        return new PortalShipmentDto(
            order.Id, order.PublicId, order.Type, OrderFlow.TypeLabel(order.Type),
            order.Status, OrderFlow.Label(order.Status, order.Type),
            order.ScheduledAt, order.Created, trackingCode, order.Notes,
            order.PodRequired, hasProof,
            stops.Select(s => new PortalStopDto(
                s.Sequence, s.Type, s.PlaceName,
                FormatAddress(s.Street1, s.Neighborhood, s.District, s.City, s.Province),
                s.TimeWindowStart, s.TimeWindowEnd, s.Status, OrderFlow.Label(s.Status),
                s.PodRequired)).ToList(),
            parcels,
            timeline);
    }

    /// <summary>
    /// Adres parçalarını tek satıra indirir. Boş parçalar atlanıyor — aksi hâlde
    /// "Mahalle yok, İlçe yok, İstanbul" gibi virgül yığınları çıkıyordu.
    /// </summary>
    private static string? FormatAddress(params string?[] parts)
    {
        var filled = parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return filled.Count == 0 ? null : string.Join(", ", filled);
    }
}
