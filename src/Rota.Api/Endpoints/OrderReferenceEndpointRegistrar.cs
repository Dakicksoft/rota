using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Orders.References;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Harici referans uçları. Referans siparişin parçası olduğu için ayrı bir izin ailesi
/// açılmadı; sipariş görme/güncelleme yetkileri geçerli.
/// </summary>
public sealed class OrderReferenceEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/orders").WithTags("order-references").RequireAuthorization();

        group.MapGet("/lookup", async (ISender sender, string reference, int limit = 20) =>
                TypedResults.Ok(await sender.Send(new LookupOrdersQuery(reference, limit))))
            .RequireAuthorization(Permissions.FleetOpsViewOrder)
            .Produces<IReadOnlyList<OrderLookupResultDto>>()
            .WithSummary("Numaradan sipariş bul (harici referans, sipariş kodu, iç numara, takip no)");

        group.MapGet("/{orderId:guid}/references", async (Guid orderId, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetOrderReferencesQuery(orderId))))
            .RequireAuthorization(Permissions.FleetOpsViewOrder)
            .Produces<IReadOnlyList<OrderReferenceDto>>()
            .WithSummary("Siparişin harici referansları");

        group.MapPost("/{orderId:guid}/references", async (
                Guid orderId, ReferenceBody body, ISender sender) =>
                await sender.Send(new AddOrderReferenceCommand(
                    orderId, body.Type, body.Value, body.Source)) is { } id
                    ? Results.Ok(new { id }) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateOrder)
            .WithSummary("Referans ekle (aynısı varsa mevcut kaydı döndürür)");

        group.MapDelete("/references/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteOrderReferenceCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsUpdateOrder)
            .WithSummary("Referansı sil");
    }

    public sealed record ReferenceBody(OrderReferenceType Type, string Value, string? Source);
}
