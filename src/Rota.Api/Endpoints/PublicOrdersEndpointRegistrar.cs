using Mediator;
using Rota.Api.Authentication;
using Rota.Api.Authorization;
using Rota.Application.Common.Security;
using Rota.Application.Features.Orders.CreateOrder;
using Rota.Application.Features.Orders.GetOrder;
using Rota.Application.Features.Orders.GetOrderTracking;

namespace Rota.Api.Endpoints;

/// <summary>
/// Public <c>/v1</c> sipariş uçları — makine-istemciler için (API anahtarı şeması). Konsolla aynı
/// CQRS'i kullanır; API anahtarının şirketi + izinleri kapsamı/yetkiyi sağlar.
/// </summary>
public sealed class PublicOrdersEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/v1").WithTags("public-v1");

        group.MapPost("/orders", async (CreateOrderCommand command, ISender sender) =>
                TypedResults.Ok(await sender.Send(command)))
            .RequireAuthorization(p => p
                .AddAuthenticationSchemes(ApiKeyDefaults.Scheme).RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.FleetOpsCreateOrder)))
            .Produces<CreateOrderResult>()
            .WithSummary("Sipariş oluştur (public)");

        group.MapGet("/orders/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetOrderQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(p => p
                .AddAuthenticationSchemes(ApiKeyDefaults.Scheme).RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(Permissions.FleetOpsViewOrder)))
            .WithSummary("Sipariş detayı (public)");

        group.MapGet("/track/{code}", async (string code, ISender sender) =>
                await sender.Send(new GetOrderTrackingQuery(code)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(p => p
                .AddAuthenticationSchemes(ApiKeyDefaults.Scheme).RequireAuthenticatedUser())
            .Produces<OrderTrackingDto>()
            .WithSummary("Takip kodundan sipariş durumu (public)")
            .WithDescription("Takip numarası koduyla (ör. RT…) sipariş durum geçmişini döner.");
    }
}
