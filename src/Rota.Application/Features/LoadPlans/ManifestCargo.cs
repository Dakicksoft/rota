using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;

namespace Rota.Application.Features.LoadPlans;

/// <summary>
/// Planlamada sefere ait bir siparişin seçimi: listede olmayan sipariş plana alınmaz, teslim
/// sırası seferdekinin yerine geçer. Seferin kendisi değişmez.
/// </summary>
public sealed record ManifestOrderChoice(Guid OrderId, int DeliverySequence);

/// <summary>Seferdeki bir siparişin yükü — plana dahil etme ve durak sırası ekranı için.</summary>
/// <param name="MeasuredCount">Ölçüsü girilmiş, yani plana girebilecek koli.</param>
public sealed record ManifestCargoOrderDto(
    Guid OrderId, string PublicId, string? CustomerName, string? PlaceName, int DeliverySequence,
    int ParcelCount, int MeasuredCount, double WeightKg);

public sealed record GetManifestCargoQuery(Guid ManifestId) : IRequest<IReadOnlyList<ManifestCargoOrderDto>>;

internal sealed class GetManifestCargoHandler(IApplicationDbContext db)
    : IRequestHandler<GetManifestCargoQuery, IReadOnlyList<ManifestCargoOrderDto>>
{
    public async ValueTask<IReadOnlyList<ManifestCargoOrderDto>> Handle(
        GetManifestCargoQuery request, CancellationToken cancellationToken)
    {
        var stops = await db.ManifestStops.AsNoTracking()
            .Where(s => s.ManifestId == request.ManifestId && s.OrderId != null)
            .OrderBy(s => s.Sequence)
            .Select(s => new
            {
                OrderId = s.OrderId!.Value, s.Sequence,
                Place = db.Places.Where(p => p.Id == s.PlaceId).Select(p => p.Name).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var firstStops = stops.GroupBy(s => s.OrderId).ToDictionary(g => g.Key, g => g.First());
        var orderIds = firstStops.Keys.ToList();

        var orders = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => new
            {
                o.Id, o.PublicId, o.PayloadId,
                Customer = db.Contacts.Where(c => c.Id == o.CustomerId).Select(c => c.Name).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var payloads = orders.Select(o => o.PayloadId).ToList();
        var counts = await db.Parcels.AsNoTracking()
            .Where(p => payloads.Contains(p.PayloadId))
            .GroupBy(p => p.PayloadId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);

        // Birim dönüşümü ve ölçü denetimi planlamayla aynı yerden: ekrandaki sayı plana girenle tutar.
        var measured = (await LoadPlanBuilder.ReadParcelsAsync(
                db, payloads, orders.ToDictionary(o => o.PayloadId, o => o.Id), cancellationToken))
            .ToLookup(i => i.OrderId);

        return orders
            .Select(o => new ManifestCargoOrderDto(
                o.Id, o.PublicId, o.Customer, firstStops[o.Id].Place, firstStops[o.Id].Sequence,
                counts.GetValueOrDefault(o.PayloadId), measured[o.Id].Count(),
                Math.Round(measured[o.Id].Sum(i => i.WeightKg), 1)))
            .OrderBy(o => o.DeliverySequence)
            .ToList();
    }
}
