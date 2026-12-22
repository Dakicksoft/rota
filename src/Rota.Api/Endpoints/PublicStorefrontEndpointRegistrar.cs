using System.Security.Claims;
using Mediator;
using Rota.Api.Authentication;
using Rota.Application.Common.Models;
using Rota.Application.Features.Orders.GetOrderTracking;
using Rota.Application.Features.Storefront.Addresses;
using Rota.Application.Features.Storefront.Carts;
using Rota.Application.Features.Storefront.Checkouts;
using Rota.Application.Features.Storefront.Products;
using Rota.Application.Features.Storefront.Stores;
using Rota.Domain.Enums;

namespace Rota.Api.Endpoints;

/// <summary>
/// Müşteriye dönük mağaza API'si (Fleetbase <c>storefront/v1/*</c>). Kimlik = mağazanın public
/// anahtarı (<c>Authorization: Bearer store_...</c>); opsiyonel <c>Customer-Token</c> başlığı
/// müşteriyi tanımlar. Konsol izinleri burada geçerli DEĞİLDİR — erişim mağaza kapsamıyla sınırlıdır
/// ve yalnızca vitrin/sepet/ödeme uçları açıktır.
/// </summary>
public sealed class PublicStorefrontEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/storefront/v1")
            .WithTags("storefront-public")
            .RequireAuthorization(policy => policy
                .AddAuthenticationSchemes(StorefrontAuthDefaults.Scheme)
                .RequireAuthenticatedUser());

        // ── Vitrin ──────────────────────────────────────────────────────────────
        group.MapGet("/about", async (ClaimsPrincipal user, ISender sender) =>
                await sender.Send(new GetStoreQuery(StoreId(user))) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .Produces<StoreDetailDto>()
            .WithSummary("Mağaza bilgisi (şubeler + çalışma saatleri)");

        group.MapGet("/categories", async (ClaimsPrincipal user, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetCategoriesQuery("store", StoreId(user)))))
            .Produces<IReadOnlyList<CategoryDto>>()
            .WithSummary("Mağaza kategorileri");

        // Vitrin yalnızca yayınlanmış ve satışa açık ürünleri gösterir — mağaza kapsamı zorunlu.
        group.MapGet("/products", async (ClaimsPrincipal user, ISender sender,
                int page = 1, int pageSize = 20, Guid? categoryId = null, string? search = null) =>
                TypedResults.Ok(await sender.Send(new GetProductsQuery(
                    page, pageSize, StoreId(user), categoryId, ProductStatus.Published,
                    AvailableOnly: true, Search: search))))
            .Produces<PaginatedResult<ProductDto>>()
            .WithSummary("Ürünleri listele");

        group.MapGet("/products/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetProductQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .Produces<ProductDetailDto>()
            .WithSummary("Ürün detayı");

        group.MapGet("/gateways", async (ClaimsPrincipal user, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetGatewaysQuery(StoreId(user), ActiveOnly: true))))
            .Produces<IReadOnlyList<GatewayDto>>()
            .WithSummary("Kullanılabilir ödeme yöntemleri");

        // ── Sepet ───────────────────────────────────────────────────────────────
        group.MapPost("/carts", async (ClaimsPrincipal user, GetOrCreateCartCommand command, ISender sender) =>
                TypedResults.Ok(await sender.Send(command with { CustomerId = CustomerId(user) ?? command.CustomerId })))
            .Produces<CartDto>()
            .WithSummary("Sepeti getir veya oluştur");

        group.MapGet("/carts/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetCartQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .Produces<CartDto>()
            .WithSummary("Sepet detayı");

        group.MapPost("/carts/{id:guid}/items", async (Guid id, AddCartItemCommand command, ISender sender) =>
                await sender.Send(command with { CartId = id }) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .Produces<CartDto>()
            .WithSummary("Sepete ürün ekle");

        group.MapPut("/carts/{id:guid}/items/{lineItemId}", async (
                Guid id, string lineItemId, UpdateCartItemCommand command, ISender sender) =>
                await sender.Send(command with { CartId = id, LineItemId = lineItemId }) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .Produces<CartDto>()
            .WithSummary("Sepet satırı adedini güncelle");

        group.MapDelete("/carts/{id:guid}/items/{lineItemId}", async (Guid id, string lineItemId, ISender sender) =>
                await sender.Send(new RemoveCartItemCommand(id, lineItemId)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .Produces<CartDto>()
            .WithSummary("Sepet satırını kaldır");

        group.MapDelete("/carts/{id:guid}/items", async (Guid id, ISender sender) =>
                await sender.Send(new EmptyCartCommand(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .Produces<CartDto>()
            .WithSummary("Sepeti boşalt");

        // ── Teslimat adresi ─────────────────────────────────────────────────────
        // Vitrin müşterisinin adres defteri yok; adresi buradan yazıp koordinatını
        // alıyor. Teklif ve ödeme adımları koordinatsız çalışmıyor — teslimat ücreti
        // mesafeden hesaplanıyor ve sürücü o noktaya gidiyor.
        group.MapGet("/addresses/search", async (string q, ISender sender, int limit = 5) =>
                TypedResults.Ok(await sender.Send(new SearchDeliveryAddressQuery(q, Math.Clamp(limit, 1, 10)))))
            .Produces<IReadOnlyList<AddressSuggestionDto>>()
            .WithSummary("Adres ara")
            .WithDescription("Serbest metin adresten koordinatlı aday listesi üretir.");

        group.MapPost("/addresses", async (ClaimsPrincipal user, CreateDeliveryAddressCommand command, ISender sender) =>
                TypedResults.Ok(await sender.Send(command with { CustomerId = CustomerId(user) ?? command.CustomerId })))
            .Produces<DeliveryAddressResult>()
            .WithSummary("Teslimat adresi kaydet");

        group.MapGet("/carts/{id:guid}/quote", async (Guid id, Guid dropoffPlaceId, ISender sender,
                Guid? serviceRateId = null, Guid? storeLocationId = null) =>
                await sender.Send(new GetCartQuoteQuery(id, dropoffPlaceId, serviceRateId, storeLocationId)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .Produces<CartQuoteResult>()
            .WithSummary("Teslimat ücreti teklifi");

        // ── Ödeme ───────────────────────────────────────────────────────────────
        group.MapPost("/checkouts/before", async (ClaimsPrincipal user, BeginCheckoutCommand command, ISender sender) =>
            {
                var result = await sender.Send(command with { CustomerId = CustomerId(user) ?? command.CustomerId });
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .Produces<CheckoutSessionResult>()
            .WithSummary("Ödeme oturumu başlat");

        group.MapPost("/checkouts/capture", async (CaptureCheckoutCommand command, ISender sender) =>
            {
                var result = await sender.Send(command);
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .Produces<CaptureCheckoutResult>()
            .WithSummary("Ödemeyi yakala ve siparişi oluştur");

        group.MapGet("/checkouts/status/{token}", async (string token, ISender sender) =>
                await sender.Send(new GetCheckoutStatusQuery(token)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .Produces<CheckoutStatusDto>()
            .WithSummary("Ödeme durumunu sorgula");

        // ── Sipariş takibi ──────────────────────────────────────────────────────
        group.MapGet("/track/{code}", async (string code, ISender sender) =>
                await sender.Send(new GetOrderTrackingQuery(code)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .WithSummary("Siparişi takip numarasıyla izle");
    }

    private static Guid StoreId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(StorefrontAuthDefaults.StoreIdClaim), out var id) ? id : Guid.Empty;

    private static Guid? CustomerId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(StorefrontAuthDefaults.CustomerIdClaim), out var id) ? id : null;
}
