using Mediator;
using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Models;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Webhooks;

public sealed record WebhookEndpointDto(
    Guid Id, string PublicId, string Url, string Events, string? Description,
    bool IsActive, string MaskedSecret, int ConsecutiveFailures,
    DateTime? LastSuccessAt, DateTime? LastFailureAt, string? DisabledReason, DateTime? Created);

public sealed record WebhookDeliveryDto(
    Guid Id, string PublicId, Guid EndpointId, string Event, WebhookDeliveryStatus Status,
    int Attempts, int? ResponseStatusCode, string? Error, int? DurationMs,
    DateTime? NextAttemptAt, DateTime? DeliveredAt, DateTime? Created);

// ── Uç noktalar ──────────────────────────────────────────────────────────────
public sealed record GetWebhookEndpointsQuery : IRequest<IReadOnlyList<WebhookEndpointDto>>;

internal sealed class GetWebhookEndpointsHandler(IApplicationDbContext db)
    : IRequestHandler<GetWebhookEndpointsQuery, IReadOnlyList<WebhookEndpointDto>>
{
    public async ValueTask<IReadOnlyList<WebhookEndpointDto>> Handle(
        GetWebhookEndpointsQuery request, CancellationToken cancellationToken)
    {
        var endpoints = await db.WebhookEndpoints.AsNoTracking()
            .OrderByDescending(e => e.Created)
            .ToListAsync(cancellationToken);

        return endpoints.Select(Map).ToList();
    }

    internal static WebhookEndpointDto Map(WebhookEndpoint e) => new(
        e.Id, e.PublicId, e.Url, e.Events, e.Description, e.IsActive, e.MaskedSecret,
        e.ConsecutiveFailures, e.LastSuccessAt, e.LastFailureAt, e.DisabledReason, e.Created);
}

/// <summary>Sır yalnızca burada açık döner — sonrasında maskelenir.</summary>
public sealed record CreateWebhookEndpointResult(Guid Id, string PublicId, string Secret);

public sealed record CreateWebhookEndpointCommand(string Url, string? Events, string? Description)
    : IRequest<CreateWebhookEndpointResult>;

internal sealed class CreateWebhookEndpointHandler(IApplicationDbContext db)
    : IRequestHandler<CreateWebhookEndpointCommand, CreateWebhookEndpointResult>
{
    public async ValueTask<CreateWebhookEndpointResult> Handle(
        CreateWebhookEndpointCommand request, CancellationToken cancellationToken)
    {
        var endpoint = WebhookEndpoint.Create(request.Url, request.Events, request.Description);

        db.WebhookEndpoints.Add(endpoint);
        await db.SaveChangesAsync(cancellationToken);

        return new CreateWebhookEndpointResult(endpoint.Id, endpoint.PublicId, endpoint.Secret);
    }
}

public sealed record UpdateWebhookEndpointCommand(Guid Id, string Url, string? Events, string? Description)
    : IRequest<bool>;

internal sealed class UpdateWebhookEndpointHandler(IApplicationDbContext db)
    : IRequestHandler<UpdateWebhookEndpointCommand, bool>
{
    public async ValueTask<bool> Handle(
        UpdateWebhookEndpointCommand request, CancellationToken cancellationToken)
    {
        var endpoint = await db.WebhookEndpoints.FirstOrDefaultAsync(e => e.Id == request.Id, cancellationToken);
        if (endpoint is null) return false;

        endpoint.Update(request.Url, request.Events, request.Description);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record SetWebhookEndpointActiveCommand(Guid Id, bool Active) : IRequest<bool>;

internal sealed class SetWebhookEndpointActiveHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<SetWebhookEndpointActiveCommand, bool>
{
    public async ValueTask<bool> Handle(
        SetWebhookEndpointActiveCommand request, CancellationToken cancellationToken)
    {
        var endpoint = await db.WebhookEndpoints.FirstOrDefaultAsync(e => e.Id == request.Id, cancellationToken);
        if (endpoint is null) return false;

        if (request.Active) endpoint.Enable();
        else endpoint.Disable("Kullanıcı kapattı.", dateTime.Now);

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record RotateWebhookSecretCommand(Guid Id) : IRequest<string?>;

internal sealed class RotateWebhookSecretHandler(IApplicationDbContext db)
    : IRequestHandler<RotateWebhookSecretCommand, string?>
{
    public async ValueTask<string?> Handle(
        RotateWebhookSecretCommand request, CancellationToken cancellationToken)
    {
        var endpoint = await db.WebhookEndpoints.FirstOrDefaultAsync(e => e.Id == request.Id, cancellationToken);
        if (endpoint is null) return null;

        var secret = endpoint.RotateSecret();
        await db.SaveChangesAsync(cancellationToken);
        return secret;
    }
}

public sealed record DeleteWebhookEndpointCommand(Guid Id) : IRequest<bool>;

internal sealed class DeleteWebhookEndpointHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<DeleteWebhookEndpointCommand, bool>
{
    public async ValueTask<bool> Handle(
        DeleteWebhookEndpointCommand request, CancellationToken cancellationToken)
    {
        var endpoint = await db.WebhookEndpoints.FirstOrDefaultAsync(e => e.Id == request.Id, cancellationToken);
        if (endpoint is null) return false;

        // Yumuşak silme: gönderim geçmişi denetim kaydıdır, ucu silmek onu yok etmemeli.
        endpoint.Deleted = dateTime.Now;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record PingWebhookEndpointCommand(Guid Id) : IRequest<WebhookPublishResult>;

internal sealed class PingWebhookEndpointHandler(IWebhookPublisher publisher)
    : IRequestHandler<PingWebhookEndpointCommand, WebhookPublishResult>
{
    public async ValueTask<WebhookPublishResult> Handle(
        PingWebhookEndpointCommand request, CancellationToken cancellationToken) =>
        await publisher.PingAsync(request.Id, cancellationToken);
}

// ── Gönderimler ──────────────────────────────────────────────────────────────
public sealed record GetWebhookDeliveriesQuery(
    Guid? EndpointId = null, WebhookDeliveryStatus? Status = null, int Page = 1, int PageSize = 25)
    : IRequest<PaginatedResult<WebhookDeliveryDto>>;

internal sealed class GetWebhookDeliveriesHandler(IApplicationDbContext db)
    : IRequestHandler<GetWebhookDeliveriesQuery, PaginatedResult<WebhookDeliveryDto>>
{
    public async ValueTask<PaginatedResult<WebhookDeliveryDto>> Handle(
        GetWebhookDeliveriesQuery request, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);

        var query = db.WebhookDeliveries.AsNoTracking();
        if (request.EndpointId is { } endpointId) query = query.Where(d => d.EndpointId == endpointId);
        if (request.Status is { } status) query = query.Where(d => d.Status == status);

        var ordered = query.OrderByDescending(d => d.Created);
        var total = await ordered.CountAsync(cancellationToken);

        var items = await ordered.Skip((page - 1) * size).Take(size)
            .Select(d => new WebhookDeliveryDto(
                d.Id, d.PublicId, d.EndpointId, d.Event, d.Status, d.Attempts,
                d.ResponseStatusCode, d.Error, d.DurationMs, d.NextAttemptAt, d.DeliveredAt, d.Created))
            .ToListAsync(cancellationToken);

        return new PaginatedResult<WebhookDeliveryDto>(items, total, page, size);
    }
}

/// <summary>Gönderimin gövdesi ve yanıtı — hata ayıklama ekranı için.</summary>
public sealed record WebhookDeliveryDetailDto(
    WebhookDeliveryDto Delivery, string Payload, string? ResponseBody);

public sealed record GetWebhookDeliveryQuery(Guid Id) : IRequest<WebhookDeliveryDetailDto?>;

internal sealed class GetWebhookDeliveryHandler(IApplicationDbContext db)
    : IRequestHandler<GetWebhookDeliveryQuery, WebhookDeliveryDetailDto?>
{
    public async ValueTask<WebhookDeliveryDetailDto?> Handle(
        GetWebhookDeliveryQuery request, CancellationToken cancellationToken)
    {
        var d = await db.WebhookDeliveries.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken);

        if (d is null) return null;

        return new WebhookDeliveryDetailDto(
            new WebhookDeliveryDto(
                d.Id, d.PublicId, d.EndpointId, d.Event, d.Status, d.Attempts,
                d.ResponseStatusCode, d.Error, d.DurationMs, d.NextAttemptAt, d.DeliveredAt, d.Created),
            d.Payload, d.ResponseBody);
    }
}

public sealed record RedeliverWebhookCommand(Guid Id) : IRequest<bool>;

internal sealed class RedeliverWebhookHandler(IApplicationDbContext db, IDateTime dateTime)
    : IRequestHandler<RedeliverWebhookCommand, bool>
{
    public async ValueTask<bool> Handle(RedeliverWebhookCommand request, CancellationToken cancellationToken)
    {
        var delivery = await db.WebhookDeliveries.FirstOrDefaultAsync(d => d.Id == request.Id, cancellationToken);
        if (delivery is null) return false;

        // Kuyruğa alınır, gönderimi arka plan turu yapar — istek anında dış sisteme
        // bağlanıp kullanıcıyı bekletmenin anlamı yok.
        delivery.Requeue(dateTime.Now);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public sealed record RetryDueWebhooksCommand(int Limit = 100) : IRequest<WebhookPublishResult>;

internal sealed class RetryDueWebhooksHandler(IWebhookPublisher publisher)
    : IRequestHandler<RetryDueWebhooksCommand, WebhookPublishResult>
{
    public async ValueTask<WebhookPublishResult> Handle(
        RetryDueWebhooksCommand request, CancellationToken cancellationToken) =>
        await publisher.RetryDueAsync(request.Limit, cancellationToken);
}

/// <summary>Abone olunabilecek olayların listesi — panelde seçim kutusunu doldurur.</summary>
public sealed record GetWebhookEventCatalogQuery : IRequest<IReadOnlyList<string>>;

internal sealed class GetWebhookEventCatalogHandler
    : IRequestHandler<GetWebhookEventCatalogQuery, IReadOnlyList<string>>
{
    public ValueTask<IReadOnlyList<string>> Handle(
        GetWebhookEventCatalogQuery request, CancellationToken cancellationToken) =>
        ValueTask.FromResult(WebhookEvents.All);
}
