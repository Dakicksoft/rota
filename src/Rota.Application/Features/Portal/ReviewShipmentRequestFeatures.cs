using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Portal;

/// <summary>Konsolda görülen talep — müşterinin adı da geliyor.</summary>
public sealed record ReviewShipmentRequestDto(
    Guid Id, string PublicId, string Status, string StatusLabel,
    Guid CustomerId, string CustomerName,
    string PickupAddress, string DropoffAddress, string CargoDescription,
    string? PickupContact, string? DropoffContact,
    DateTime? RequestedPickupAt, double? WeightKg, int? PieceCount,
    string? Notes, string? RejectionReason, Guid? OrderId,
    DateTime? Created, DateTime? ReviewedAt);

/// <summary>
/// Konsoldaki talep listesi.
///
/// <para>Süzgeç verilmezse tüm durumlar geliyor. Ekran varsayılan olarak bekleyenleri
/// istiyor — operasyonun sorusu "bugün neye bakmam lazım" — ama bu kararı sorgu değil
/// çağıran veriyor: iki yerde varsayılan tutmak, birini değiştirince ötekinin sessizce
/// farklı davranması demekti.</para>
/// </summary>
/// <param name="Status">Null ise tüm durumlar döner; süzgeç kararı çağırana ait.</param>
public sealed record GetShipmentRequestsQuery(
    int Page = 1, int PageSize = 20, ShipmentRequestStatus? Status = null)
    : IRequest<PaginatedResult<ReviewShipmentRequestDto>>;

internal sealed class GetShipmentRequestsHandler(IApplicationDbContext db)
    : IRequestHandler<GetShipmentRequestsQuery, PaginatedResult<ReviewShipmentRequestDto>>
{
    public async ValueTask<PaginatedResult<ReviewShipmentRequestDto>> Handle(
        GetShipmentRequestsQuery request, CancellationToken cancellationToken)
    {
        var query = db.ShipmentRequests.AsNoTracking();

        if (request.Status is { } status)
            query = query.Where(r => r.Status == status);

        var total = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderBy(r => r.Status == ShipmentRequestStatus.Pending ? 0 : 1)
            .ThenByDescending(r => r.Created)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            // Müşteri adı olmadan liste işe yaramıyor: operatör "kim istedi" sorusuna
            // cevap arıyor ve GUID ona bir şey söylemiyor.
            .Join(db.Contacts.AsNoTracking(), r => r.CustomerId, c => c.Id,
                (r, c) => new { Request = r, CustomerName = c.Name })
            .ToListAsync(cancellationToken);

        var items = rows.Select(x => ReviewShipmentRequestMapper.ToDto(x.Request, x.CustomerName)).ToList();

        return new PaginatedResult<ReviewShipmentRequestDto>(items, total, request.Page, request.PageSize);
    }
}

/// <summary>
/// Talep → DTO dönüşümü tek yerde. İki sorgu aynı gövdeyi üretiyor (liste ve tek kayıt);
/// ikisine ayrı ayrı yazılsaydı, alan eklendiğinde birinin unutulması an meselesiydi.
/// </summary>
internal static class ReviewShipmentRequestMapper
{
    public static ReviewShipmentRequestDto ToDto(ShipmentRequest request, string customerName) =>
        new(request.Id, request.PublicId, request.Status.ToString(),
            GetMyShipmentRequestsHandler.StatusLabel(request.Status),
            request.CustomerId, customerName,
            request.PickupAddress, request.DropoffAddress, request.CargoDescription,
            request.PickupContact, request.DropoffContact,
            request.RequestedPickupAt, request.WeightKg, request.PieceCount,
            request.Notes, request.RejectionReason, request.OrderId,
            request.Created, request.ReviewedAt);
}

/// <summary>
/// Tek talep.
///
/// <para>Sipariş oluşturma ekranı talepten geliniyorsa formu bununla dolduruyor. Listeyi
/// çekip aradığını içinden aramak, sayfa boyutunun dışında kalan talebi "yok" göstermek
/// demekti — bekleyen talep sayısı sayfa boyutunu her an aşabilir.</para>
/// </summary>
public sealed record GetShipmentRequestQuery(Guid Id) : IRequest<ReviewShipmentRequestDto?>;

internal sealed class GetShipmentRequestHandler(IApplicationDbContext db)
    : IRequestHandler<GetShipmentRequestQuery, ReviewShipmentRequestDto?>
{
    public async ValueTask<ReviewShipmentRequestDto?> Handle(
        GetShipmentRequestQuery request, CancellationToken cancellationToken)
    {
        var row = await db.ShipmentRequests.AsNoTracking()
            .Where(r => r.Id == request.Id)
            .Join(db.Contacts.AsNoTracking(), r => r.CustomerId, c => c.Id,
                (r, c) => new { Request = r, CustomerName = c.Name })
            .FirstOrDefaultAsync(cancellationToken);

        return row is null ? null : ReviewShipmentRequestMapper.ToDto(row.Request, row.CustomerName);
    }
}

/// <summary>Bekleyen talep sayısı — konsolda rozet olarak gösteriliyor.</summary>
public sealed record GetPendingRequestCountQuery : IRequest<int>;

internal sealed class GetPendingRequestCountHandler(IApplicationDbContext db)
    : IRequestHandler<GetPendingRequestCountQuery, int>
{
    public ValueTask<int> Handle(GetPendingRequestCountQuery request, CancellationToken cancellationToken) =>
        new(db.ShipmentRequests.AsNoTracking()
            .CountAsync(r => r.Status == ShipmentRequestStatus.Pending, cancellationToken));
}

public sealed record ReviewResult(bool Ok, string? Error = null)
{
    public static readonly ReviewResult Success = new(true);
    public static ReviewResult Fail(string error) => new(false, error);
}

/// <summary>
/// Talebi siparişe bağlar.
///
/// <para><b>Sipariş burada oluşturulmuyor.</b> Operatör talebi okuyup adresleri kendi
/// <see cref="Place"/> kayıtlarına eşleştiriyor ve siparişi normal akıştan açıyor; bu komut
/// yalnızca talebi o siparişe bağlıyor. Otomatik dönüştürme, müşterinin serbest metin
/// yazdığı adresten adres kaydı üretmek demekti — yanlış koordinatlı bir adres rota
/// optimizasyonunu ve teslimatı doğrudan bozar.</para>
/// </summary>
public sealed record LinkShipmentRequestToOrderCommand(Guid RequestId, Guid OrderId) : IRequest<ReviewResult>;

internal sealed class LinkShipmentRequestToOrderHandler(
    IApplicationDbContext db, IDateTime dateTime, ICurrentUserAccessor currentUser)
    : IRequestHandler<LinkShipmentRequestToOrderCommand, ReviewResult>
{
    public async ValueTask<ReviewResult> Handle(
        LinkShipmentRequestToOrderCommand request, CancellationToken cancellationToken)
    {
        var entity = await db.ShipmentRequests
            .FirstOrDefaultAsync(r => r.Id == request.RequestId, cancellationToken);

        if (entity is null) return ReviewResult.Fail("Talep bulunamadı.");

        // Siparişin gerçekten var olduğu doğrulanıyor: olmayan bir siparişe bağlanan
        // talep, listede "kabul edildi" görünüp hiçbir yere gitmezdi.
        if (!await db.Orders.AsNoTracking().AnyAsync(o => o.Id == request.OrderId, cancellationToken))
            return ReviewResult.Fail("Sipariş bulunamadı.");

        try
        {
            entity.MarkConverted(request.OrderId, dateTime.Now, currentUser.UserId);
        }
        catch (InvalidOperationException ex)
        {
            return ReviewResult.Fail(ex.Message);
        }

        await db.SaveChangesAsync(cancellationToken);
        return ReviewResult.Success;
    }
}

/// <summary>Talebi reddeder. Gerekçe müşteriye gösterildiği için zorunlu.</summary>
public sealed record RejectShipmentRequestCommand(Guid RequestId, string Reason) : IRequest<ReviewResult>;

internal sealed class RejectShipmentRequestHandler(
    IApplicationDbContext db, IDateTime dateTime, ICurrentUserAccessor currentUser)
    : IRequestHandler<RejectShipmentRequestCommand, ReviewResult>
{
    public async ValueTask<ReviewResult> Handle(
        RejectShipmentRequestCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
            return ReviewResult.Fail("Reddetme gerekçesi zorunlu — müşteri nedenini görmeli.");

        var entity = await db.ShipmentRequests
            .FirstOrDefaultAsync(r => r.Id == request.RequestId, cancellationToken);

        if (entity is null) return ReviewResult.Fail("Talep bulunamadı.");

        try
        {
            entity.Reject(request.Reason, dateTime.Now, currentUser.UserId);
        }
        catch (InvalidOperationException ex)
        {
            return ReviewResult.Fail(ex.Message);
        }

        await db.SaveChangesAsync(cancellationToken);
        return ReviewResult.Success;
    }
}
