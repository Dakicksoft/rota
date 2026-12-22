using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;

using Rota.Domain.Flow;

namespace Rota.Application.Features.Orders.References;

public sealed record OrderReferenceDto(
    Guid Id, Guid OrderId, OrderReferenceType Type, string TypeLabel,
    string Value, string? Source, DateTime? Created);

/// <summary>
/// Arama sonucu. <paramref name="MatchedOn"/> siparişin hangi numarayla bulunduğunu söyler —
/// operatör telefondaki müşteriye "evet, sizin 12345 numaranız bizde şu sipariş" diyebilsin.
/// </summary>
public sealed record OrderLookupResultDto(
    Guid OrderId, string PublicId, string Status, DateTime? ScheduledAt, DateTime? Created,
    string MatchedOn, string MatchedValue, string? TrackingCode)
{
    public string StatusLabel => OrderFlow.Label(Status);
}

// ── Referans yönetimi ────────────────────────────────────────────────────────
public sealed record GetOrderReferencesQuery(Guid OrderId) : IRequest<IReadOnlyList<OrderReferenceDto>>;

internal sealed class GetOrderReferencesHandler(IApplicationDbContext db)
    : IRequestHandler<GetOrderReferencesQuery, IReadOnlyList<OrderReferenceDto>>
{
    public async ValueTask<IReadOnlyList<OrderReferenceDto>> Handle(
        GetOrderReferencesQuery request, CancellationToken cancellationToken)
    {
        var references = await db.OrderReferences.AsNoTracking()
            .Where(r => r.OrderId == request.OrderId)
            .OrderBy(r => r.Type)
            .ToListAsync(cancellationToken);

        return references
            .Select(r => new OrderReferenceDto(
                r.Id, r.OrderId, r.Type, OrderReference.Label(r.Type), r.Value, r.Source, r.Created))
            .ToList();
    }
}

public sealed record AddOrderReferenceCommand(
    Guid OrderId, OrderReferenceType Type, string Value, string? Source) : IRequest<Guid?>;

internal sealed class AddOrderReferenceHandler(IApplicationDbContext db)
    : IRequestHandler<AddOrderReferenceCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(
        AddOrderReferenceCommand request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking()
            .Where(o => o.Id == request.OrderId)
            .Select(o => new { o.Id, o.CompanyId })
            .FirstOrDefaultAsync(cancellationToken);

        if (order is null) return null;

        var normalized = OrderReference.Normalize(request.Value);

        // Aynı siparişe aynı numarayı iki kez eklemek listeyi kirletir; ikinci ekleme
        // mevcut kaydı döndürür.
        var existing = await db.OrderReferences
            .FirstOrDefaultAsync(
                r => r.OrderId == request.OrderId && r.Type == request.Type
                     && r.NormalizedValue == normalized,
                cancellationToken);

        if (existing is not null) return existing.Id;

        var reference = OrderReference.Create(request.OrderId, request.Type, request.Value, request.Source);
        reference.CompanyId = order.CompanyId;

        db.OrderReferences.Add(reference);
        await db.SaveChangesAsync(cancellationToken);
        return reference.Id;
    }
}

public sealed record DeleteOrderReferenceCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteOrderReferenceHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<DeleteOrderReferenceCommand, bool>
{
    public async ValueTask<bool> Handle(
        DeleteOrderReferenceCommand request, CancellationToken cancellationToken)
    {
        var reference = await db.OrderReferences
            .FirstOrDefaultAsync(r => r.Id == request.Id, cancellationToken);

        if (reference is null) return false;

        reference.Deleted = dateTime.Now;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── Birleşik arama ───────────────────────────────────────────────────────────
/// <summary>
/// Tek kutudan sipariş arama: harici referans, kendi sipariş kodumuz, iç numara ve
/// takip numarası birlikte taranır.
///
/// <para>Operatör telefondaki numaranın hangi sisteme ait olduğunu bilmez; kullanıcıya
/// "bu müşteri numarası mı takip numarası mı" diye sormak yerine hepsine bakarız.</para>
/// </summary>
public sealed record LookupOrdersQuery(string Reference, int Limit = 20)
    : IRequest<IReadOnlyList<OrderLookupResultDto>>;

internal sealed class LookupOrdersHandler(IApplicationDbContext db)
    : IRequestHandler<LookupOrdersQuery, IReadOnlyList<OrderLookupResultDto>>
{
    public async ValueTask<IReadOnlyList<OrderLookupResultDto>> Handle(
        LookupOrdersQuery request, CancellationToken cancellationToken)
    {
        var raw = request.Reference?.Trim() ?? "";
        if (raw.Length < 3) return [];   // iki karakterlik arama tüm listeyi getirir

        var normalized = OrderReference.Normalize(raw);
        if (normalized.Length == 0) return [];

        var limit = Math.Clamp(request.Limit, 1, 100);
        var matches = new Dictionary<Guid, (string MatchedOn, string Value)>();

        // 1) Harici referanslar — aranan numaranın asıl yeri.
        var references = await db.OrderReferences.AsNoTracking()
            .Where(r => r.NormalizedValue == normalized || r.NormalizedValue.Contains(normalized))
            .OrderBy(r => r.NormalizedValue.Length)   // tam eşleşme önce
            .Take(limit)
            .Select(r => new { r.OrderId, r.Type, r.Value })
            .ToListAsync(cancellationToken);

        foreach (var reference in references)
            matches.TryAdd(reference.OrderId, (OrderReference.Label(reference.Type), reference.Value));

        // 2) Kendi sipariş kodumuz ve müşterinin bize verdiği iç numara.
        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.PublicId.ToUpper().Contains(normalized)
                        || (o.InternalId != null && o.InternalId.ToUpper().Contains(normalized)))
            .Take(limit)
            .Select(o => new { o.Id, o.PublicId, o.InternalId })
            .ToListAsync(cancellationToken);

        foreach (var order in orders)
            matches.TryAdd(order.Id, (
                order.PublicId.ToUpperInvariant().Contains(normalized) ? "Sipariş kodu" : "İç numara",
                order.PublicId));

        // 3) Takip numarası — müşteriye SMS'le giden numara da aranabilmeli.
        var tracking = await db.TrackingNumbers.AsNoTracking()
            .Where(t => t.Code.ToUpper().Contains(normalized) && t.OwnerType == "order")
            .Take(limit)
            .Select(t => new { OrderId = t.OwnerId, t.Code })
            .ToListAsync(cancellationToken);

        foreach (var item in tracking)
            matches.TryAdd(item.OrderId, ("Takip numarası", item.Code));

        if (matches.Count == 0) return [];

        var ids = matches.Keys.ToList();
        var found = await db.Orders.AsNoTracking()
            .Where(o => ids.Contains(o.Id))
            .Select(o => new { o.Id, o.PublicId, o.Status, o.ScheduledAt, o.Created, o.TrackingNumberId })
            .ToListAsync(cancellationToken);

        var trackingIds = found.Where(o => o.TrackingNumberId != null)
            .Select(o => o.TrackingNumberId!.Value).ToList();

        var trackingCodes = await db.TrackingNumbers.AsNoTracking()
            .Where(t => trackingIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Code, cancellationToken);

        return found
            .Select(o =>
            {
                var (matchedOn, value) = matches[o.Id];
                return new OrderLookupResultDto(
                    o.Id, o.PublicId, o.Status, o.ScheduledAt, o.Created, matchedOn, value,
                    o.TrackingNumberId is { } tid ? trackingCodes.GetValueOrDefault(tid) : null);
            })
            .OrderByDescending(o => o.Created)
            .Take(limit)
            .ToList();
    }
}
