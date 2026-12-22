using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.ServiceQuotes;
using Rota.Domain.Common;
using Rota.Domain.Pricing;

namespace Rota.Application.Features.Storefront.Carts;

/// <summary>
/// Sepet için teslimat fiyat teklifi (Fleetbase <c>service-quotes/from-cart</c>). Alım noktası
/// sepetteki mağazanın şubesi, teslim noktası müşterinin seçtiği adrestir; mesafe kuş uçuşu
/// hesaplanır ve mağazanın (yoksa şirketin) tarifesiyle fiyatlandırılır.
/// </summary>
public sealed record GetCartQuoteQuery(
    Guid CartId, Guid DropoffPlaceId, Guid? ServiceRateId = null, Guid? StoreLocationId = null,
    DateTime? At = null)
    : IRequest<CartQuoteResult?>;

public sealed record CartQuoteResult(
    long Subtotal, long DeliveryFee, long Total, string Currency,
    double DistanceMeters, Guid ServiceRateId, IReadOnlyList<QuoteLine> DeliveryLines);

internal sealed class GetCartQuoteHandler(IApplicationDbContext db) : IRequestHandler<GetCartQuoteQuery, CartQuoteResult?>
{
    public async ValueTask<CartQuoteResult?> Handle(GetCartQuoteQuery request, CancellationToken cancellationToken)
    {
        var cart = await db.Carts.AsNoTracking().FirstOrDefaultAsync(c => c.Id == request.CartId, cancellationToken);
        if (cart is null) return null;

        var items = cart.GetItems();
        if (items.Count == 0) return null;

        var dropoff = await db.Places.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.DropoffPlaceId, cancellationToken);
        if (dropoff?.Location is null) return null;

        // Alım noktası: açıkça verilen şube, yoksa sepetteki ilk satırın şubesi, o da yoksa mağazanın
        // ilk şubesi. Şubesiz mağazada teslimat mesafesi hesaplanamaz.
        var storeLocationId = request.StoreLocationId
            ?? items.FirstOrDefault(i => i.StoreLocationId.HasValue)?.StoreLocationId;

        if (storeLocationId is null)
        {
            var storeId = items[0].StoreId;
            storeLocationId = await db.StoreLocations.AsNoTracking()
                .Where(l => l.StoreId == storeId)
                .Select(l => (Guid?)l.Id)
                .FirstOrDefaultAsync(cancellationToken);
        }

        if (storeLocationId is null) return null;

        var pickupPlaceId = await db.StoreLocations.AsNoTracking()
            .Where(l => l.Id == storeLocationId)
            .Select(l => (Guid?)l.PlaceId)
            .FirstOrDefaultAsync(cancellationToken);

        var pickup = pickupPlaceId is null ? null : await db.Places.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == pickupPlaceId, cancellationToken);
        if (pickup?.Location is null) return null;

        var distance = GeoDistance.Haversine(
            pickup.Location.X, pickup.Location.Y, dropoff.Location.X, dropoff.Location.Y);

        // Tarife: açıkça verilen, yoksa şirketin ilk aktif tarifesi.
        var serviceRateId = request.ServiceRateId ?? await db.ServiceRates.AsNoTracking()
            .OrderBy(r => r.Created)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (serviceRateId is null) return null;

        var parcels = items
            .Select(i => new QuoteParcelInput(i.Weight))
            .ToList();

        var breakdown = await QuoteCalculator.ComputeAsync(
            db, serviceRateId.Value, distance, dropCount: 1, parcels, codAmount: null,
            request.At, cancellationToken);

        if (breakdown is null) return null;

        var subtotal = cart.Subtotal;
        return new CartQuoteResult(
            subtotal, breakdown.Total, subtotal + breakdown.Total, cart.Currency,
            Math.Round(distance), serviceRateId.Value, breakdown.Lines);
    }
}
