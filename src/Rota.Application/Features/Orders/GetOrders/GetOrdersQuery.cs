using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;

namespace Rota.Application.Features.Orders.GetOrders;

/// <summary>
/// Aktif şirketin siparişleri (opsiyonel durum filtresi), sayfalı.
///
/// <para><see cref="CustomerId"/> verildiğinde yalnızca o müşterinin siparişleri döner —
/// storefront'ta müşteri kendi sipariş geçmişini bu yolla görür. Değer çağıranın kimlik
/// bilgisinden gelir, istemciden değil.</para>
/// </summary>
public sealed record GetOrdersQuery(
    int Page = 1, int PageSize = 20, string? Status = null, Guid? CustomerId = null)
    : IRequest<PaginatedResult<OrderDto>>;

internal sealed class GetOrdersHandler(IApplicationDbContext db) : IRequestHandler<GetOrdersQuery, PaginatedResult<OrderDto>>
{
    public async ValueTask<PaginatedResult<OrderDto>> Handle(GetOrdersQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.Orders.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            var status = request.Status.Trim().ToLower();
            query = query.Where(o => o.Status == status);
        }

        if (request.CustomerId is { } customerId)
            query = query.Where(o => o.CustomerId == customerId);

        var ordered = query.OrderByDescending(o => o.Created);
        var total = await ordered.CountAsync(cancellationToken);
        var items = await ordered
            .Skip((page - 1) * size).Take(size)
            .Select(OrderProjections.ToSummary)
            .ToListAsync(cancellationToken);

        items = await EnrichAsync(items, cancellationToken);

        return new PaginatedResult<OrderDto>(items, total, page, size);
    }

    /// <summary>
    /// Satırları okunur bilgilerle doldurur: müşteri adı, güzergâh, takip numarası.
    ///
    /// <para>Liste eskiden yalnızca kimlik taşıyordu; operatör bir siparişin kime ve nereye
    /// gittiğini görmek için detayını açmak zorundaydı. Bilgiler sayfadaki siparişler için
    /// toplu sorgularla çekiliyor (sayfa başına sabit sayıda sorgu, satır başına değil).</para>
    /// </summary>
    private async Task<List<OrderDto>> EnrichAsync(List<OrderDto> items, CancellationToken ct)
    {
        if (items.Count == 0) return items;

        var orderIds = items.Select(o => o.Id).ToList();

        var links = await db.Orders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.PayloadId, o.TrackingNumberId })
            .ToListAsync(ct);

        var payloadIds = links.Select(l => l.PayloadId).Distinct().ToList();
        var payloads = await db.Payloads.AsNoTracking()
            .Where(p => payloadIds.Contains(p.Id))
            .Select(p => new { p.Id, p.PickupId, p.DropoffId })
            .ToDictionaryAsync(p => p.Id, ct);

        var placeIds = payloads.Values
            .SelectMany(p => new[] { p.PickupId, p.DropoffId })
            .Where(id => id is not null).Select(id => id!.Value).Distinct().ToList();
        var places = await db.Places.AsNoTracking()
            .Where(p => placeIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, City = p.Province ?? p.City })
            .ToDictionaryAsync(p => p.Id, ct);

        var trackingIds = links.Where(l => l.TrackingNumberId != null).Select(l => l.TrackingNumberId!.Value).ToList();
        var tracking = await db.TrackingNumbers.AsNoTracking()
            .Where(t => trackingIds.Contains(t.Id))
            .Select(t => new { t.Id, t.Code })
            .ToDictionaryAsync(t => t.Id, t => t.Code, ct);

        var customerIds = items.Where(o => o.CustomerId != null).Select(o => o.CustomerId!.Value).Distinct().ToList();
        var customers = await db.Contacts.AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Name })
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var vendors = await db.Vendors.AsNoTracking()
            .Where(v => customerIds.Contains(v.Id))
            .Select(v => new { v.Id, v.Name })
            .ToDictionaryAsync(v => v.Id, v => v.Name, ct);

        var linkById = links.ToDictionary(l => l.Id);

        return items.Select(o =>
        {
            var link = linkById.GetValueOrDefault(o.Id);
            var payload = link is null ? null : payloads.GetValueOrDefault(link.PayloadId);
            var pickup = payload?.PickupId is { } pid ? places.GetValueOrDefault(pid) : null;
            var dropoff = payload?.DropoffId is { } did ? places.GetValueOrDefault(did) : null;

            string? customer = null;
            if (o.CustomerId is { } cid)
                customer = customers.GetValueOrDefault(cid) ?? vendors.GetValueOrDefault(cid);

            return o with
            {
                CustomerName = customer,
                PickupName = pickup?.Name,
                PickupCity = pickup?.City,
                DropoffName = dropoff?.Name,
                DropoffCity = dropoff?.City,
                TrackingCode = link?.TrackingNumberId is { } tid ? tracking.GetValueOrDefault(tid) : null,
            };
        }).ToList();
    }
}
