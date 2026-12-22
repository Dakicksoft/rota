using Mediator;
using Rota.Application.Common.Security;
using Rota.Application.Features.Storefront.Discounts;
using Rota.Domain.Entities;

namespace Rota.Api.Endpoints;

/// <summary>
/// Kupon uçları. Kampanya tanımlamak doğrudan ciroyu etkilediği için ayrı izne bağlı;
/// sepete kupon uygulamak müşteri akışının parçasıdır.
/// </summary>
public sealed class DiscountEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/discounts").WithTags("discounts").RequireAuthorization();

        group.MapGet("/", async (ISender sender, bool activeOnly = false) =>
                TypedResults.Ok(await sender.Send(new GetDiscountsQuery(activeOnly))))
            .RequireAuthorization(Permissions.StorefrontListDiscount)
            .Produces<IReadOnlyList<DiscountDto>>()
            .WithSummary("Kuponlar");

        group.MapGet("/usage", async (ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetDiscountUsageQuery())))
            .RequireAuthorization(Permissions.StorefrontListDiscount)
            .Produces<IReadOnlyList<DiscountUsageDto>>()
            .WithSummary("Kampanya etkisi (kullanım, verilen indirim, getirilen ciro)");

        group.MapPost("/", async (DiscountBody body, ISender sender) =>
                await sender.Send(new CreateDiscountCommand(
                    body.Code, body.Name, body.Type, body.Value, body.MinimumSubtotal,
                    body.MaxDiscountAmount, body.StartsAt, body.EndsAt,
                    body.UsageLimit, body.PerCustomerLimit, body.StoreId, body.Description)) is { } id
                    ? Results.Ok(new { id })
                    : Results.Conflict(new { error = "Bu kod zaten kullanılıyor." }))
            .RequireAuthorization(Permissions.StorefrontManageDiscount)
            .WithSummary("Kupon oluştur");

        group.MapPut("/{id:guid}", async (Guid id, DiscountBody body, ISender sender) =>
                await sender.Send(new UpdateDiscountCommand(
                    id, body.Name, body.Description, body.Value, body.MinimumSubtotal,
                    body.MaxDiscountAmount, body.StartsAt, body.EndsAt,
                    body.UsageLimit, body.PerCustomerLimit, body.IsActive))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontManageDiscount)
            .WithSummary("Kuponu güncelle");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteDiscountCommand(id))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontManageDiscount)
            .WithSummary("Kuponu sil");

        // ── Sepet akışı ─────────────────────────────────────────────────────────
        var carts = routes.MapGroup("/int/v1/carts/{cartId:guid}/discount")
            .WithTags("discounts").RequireAuthorization();

        carts.MapPost("/", async (Guid cartId, ApplyBody body, ISender sender) =>
                await sender.Send(new ApplyDiscountToCartCommand(cartId, body.Code, body.DeliveryFee))
                    is { } check ? Results.Ok(check) : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontListDiscount)
            .Produces<DiscountCheckDto>()
            .WithSummary("Sepete kupon uygula (geçersizse sepet değişmez, sebep döner)");

        carts.MapDelete("/", async (Guid cartId, ISender sender) =>
                await sender.Send(new RemoveDiscountFromCartCommand(cartId))
                    ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontListDiscount)
            .WithSummary("Sepetten kuponu kaldır");
    }

    public sealed record DiscountBody(
        string Code, string Name, DiscountType Type, long Value, long MinimumSubtotal,
        long? MaxDiscountAmount, DateTime? StartsAt, DateTime? EndsAt,
        int? UsageLimit, int? PerCustomerLimit, Guid? StoreId, string? Description,
        bool IsActive = true);

    public sealed record ApplyBody(string Code, long DeliveryFee = 0);
}
