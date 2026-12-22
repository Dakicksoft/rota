using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Domain.Entities;

namespace Rota.Application.Features.DespatchAdvices;

public sealed record DespatchAdviceDto(
    Guid Id, string PublicId, string Number, Guid Ettn,
    DespatchAdviceType Type, DespatchAdviceStatus Status,
    Guid? OrderId, Guid? InvoiceId, DateTime DespatchedAt,
    string CustomerTitle, string? CustomerVkn, string? CustomerTckn,
    string? VehiclePlate, string? TrailerPlate,
    string? DriverFirstName, string? DriverLastName, string? DriverTckn,
    string? CarrierTitle, DateTime? SentAt, string? GibStatus, string? GibMessage,
    int LineCount, DateTime? Created);

public sealed record DespatchAdviceLineDto(
    Guid Id, int Sequence, string Name, string? Sku, decimal Quantity, string Unit,
    long? DeclaredValue, string? Description);

public sealed record DespatchAdviceDetailDto(
    DespatchAdviceDto Advice, IReadOnlyList<DespatchAdviceLineDto> Lines);

// ── Listele ──────────────────────────────────────────────────────────────────
public sealed record GetDespatchAdvicesQuery(
    int Page = 1, int PageSize = 20, DespatchAdviceStatus? Status = null, Guid? OrderId = null)
    : IRequest<PaginatedResult<DespatchAdviceDto>>;

internal sealed class GetDespatchAdvicesHandler(IApplicationDbContext db)
    : IRequestHandler<GetDespatchAdvicesQuery, PaginatedResult<DespatchAdviceDto>>
{
    public async ValueTask<PaginatedResult<DespatchAdviceDto>> Handle(
        GetDespatchAdvicesQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.DespatchAdvices.AsNoTracking();
        if (request.Status is { } status) query = query.Where(d => d.Status == status);
        if (request.OrderId is { } orderId) query = query.Where(d => d.OrderId == orderId);

        var ordered = query.OrderByDescending(d => d.DespatchedAt);
        var total = await ordered.CountAsync(cancellationToken);

        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(d => new DespatchAdviceDto(
                d.Id, d.PublicId, d.Number, d.Ettn, d.Type, d.Status, d.OrderId, d.InvoiceId,
                d.DespatchedAt, d.CustomerTitle, d.CustomerVkn, d.CustomerTckn,
                d.VehiclePlate, d.TrailerPlate, d.DriverFirstName, d.DriverLastName, d.DriverTckn,
                d.CarrierTitle, d.SentAt, d.GibStatus, d.GibMessage,
                db.DespatchAdviceLines.Count(l => l.DespatchAdviceId == d.Id), d.Created))
            .ToListAsync(cancellationToken);

        return new PaginatedResult<DespatchAdviceDto>(items, total, page, size);
    }
}

// ── Detay ────────────────────────────────────────────────────────────────────
public sealed record GetDespatchAdviceQuery(Guid Id) : IRequest<DespatchAdviceDetailDto?>;

internal sealed class GetDespatchAdviceHandler(IApplicationDbContext db)
    : IRequestHandler<GetDespatchAdviceQuery, DespatchAdviceDetailDto?>
{
    public async ValueTask<DespatchAdviceDetailDto?> Handle(
        GetDespatchAdviceQuery request, CancellationToken cancellationToken)
    {
        var advice = await db.DespatchAdvices.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == request.Id, cancellationToken);

        if (advice is null) return null;

        var lines = await db.DespatchAdviceLines.AsNoTracking()
            .Where(l => l.DespatchAdviceId == request.Id)
            .OrderBy(l => l.Sequence)
            .Select(l => new DespatchAdviceLineDto(
                l.Id, l.Sequence, l.Name, l.Sku, l.Quantity, l.Unit, l.DeclaredValue, l.Description))
            .ToListAsync(cancellationToken);

        var dto = new DespatchAdviceDto(
            advice.Id, advice.PublicId, advice.Number, advice.Ettn, advice.Type, advice.Status,
            advice.OrderId, advice.InvoiceId, advice.DespatchedAt, advice.CustomerTitle,
            advice.CustomerVkn, advice.CustomerTckn, advice.VehiclePlate, advice.TrailerPlate,
            advice.DriverFirstName, advice.DriverLastName, advice.DriverTckn, advice.CarrierTitle,
            advice.SentAt, advice.GibStatus, advice.GibMessage, lines.Count, advice.Created);

        return new DespatchAdviceDetailDto(dto, lines);
    }
}

// ── Siparişten üret ──────────────────────────────────────────────────────────
public sealed record CreateDespatchAdviceFromOrderCommand(Guid OrderId, DateTime? DespatchedAt = null)
    : IRequest<Guid?>;

internal sealed class CreateDespatchAdviceFromOrderHandler(IDespatchAdviceService service)
    : IRequestHandler<CreateDespatchAdviceFromOrderCommand, Guid?>
{
    public async ValueTask<Guid?> Handle(
        CreateDespatchAdviceFromOrderCommand request, CancellationToken cancellationToken) =>
        await service.CreateFromOrderAsync(request.OrderId, request.DespatchedAt, cancellationToken);
}

// ── Taşıma bilgisini güncelle ────────────────────────────────────────────────
public sealed record UpdateDespatchTransportCommand(
    Guid Id, string? VehiclePlate, string? DriverFirstName, string? DriverLastName,
    string? DriverTckn, string? TrailerPlate) : IRequest<bool>;

internal sealed class UpdateDespatchTransportHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateDespatchTransportCommand, bool>
{
    public async ValueTask<bool> Handle(
        UpdateDespatchTransportCommand request, CancellationToken cancellationToken)
    {
        var advice = await db.DespatchAdvices.FirstOrDefaultAsync(d => d.Id == request.Id, cancellationToken);
        if (advice is null) return false;

        // Gönderilmiş belgede SetTransport zaten hata atar; burada yakalayıp 404 yerine
        // anlamlı bir sonuç dönmek için önceden bakmıyoruz — invariant entity'de kalsın.
        advice.SetTransport(
            request.VehiclePlate, request.DriverFirstName, request.DriverLastName,
            request.DriverTckn, request.TrailerPlate);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

// ── XML önizleme ─────────────────────────────────────────────────────────────
public sealed record GetDespatchAdviceXmlQuery(Guid Id) : IRequest<string?>;

internal sealed class GetDespatchAdviceXmlHandler(IDespatchAdviceService service)
    : IRequestHandler<GetDespatchAdviceXmlQuery, string?>
{
    public async ValueTask<string?> Handle(GetDespatchAdviceXmlQuery request, CancellationToken cancellationToken) =>
        await service.BuildXmlAsync(request.Id, cancellationToken);
}

// ── GİB'e gönder ─────────────────────────────────────────────────────────────
public sealed record SendDespatchAdviceCommand(Guid Id) : IRequest<DespatchAdviceResult>;

internal sealed class SendDespatchAdviceHandler(IDespatchAdviceService service)
    : IRequestHandler<SendDespatchAdviceCommand, DespatchAdviceResult>
{
    public async ValueTask<DespatchAdviceResult> Handle(
        SendDespatchAdviceCommand request, CancellationToken cancellationToken) =>
        await service.SendAsync(request.Id, cancellationToken);
}

// ── İptal ────────────────────────────────────────────────────────────────────
public sealed record CancelDespatchAdviceCommand(Guid Id) : IRequest<bool>;

internal sealed class CancelDespatchAdviceHandler(IApplicationDbContext db)
    : IRequestHandler<CancelDespatchAdviceCommand, bool>
{
    public async ValueTask<bool> Handle(CancelDespatchAdviceCommand request, CancellationToken cancellationToken)
    {
        var advice = await db.DespatchAdvices.FirstOrDefaultAsync(d => d.Id == request.Id, cancellationToken);
        if (advice is null) return false;

        advice.Cancel();
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
