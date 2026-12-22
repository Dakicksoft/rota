using Mediator;
using Rota.Application.Common.Models;
using Rota.Application.Common.Security;
using Rota.Application.Features.Storefront.Carts;
using Rota.Application.Features.Storefront.Checkouts;
using Rota.Application.Features.Storefront.Products;
using Rota.Application.Features.Storefront.Stores;
using Rota.Domain.Enums;

namespace Rota.Api.Endpoints;

/// <summary>
/// Storefront konsol uçları (çerez oturumu + <c>storefront:*</c> izinleri). Müşteriye dönük
/// <c>/storefront/v1</c> API'si ayrıdır (mağaza anahtarı ile kimliklenir).
/// </summary>
public sealed class StorefrontEndpointRegistrar : IEndpointRegistrar
{
    public void RegisterRoutes(IEndpointRouteBuilder routes)
    {
        RegisterStores(routes);
        RegisterProducts(routes);
        RegisterCategories(routes);
        RegisterCarts(routes);
        RegisterCheckouts(routes);
    }

    /// <summary>Ödeme geçidi yönetimi + ödeme oturumu (konsol tarafı).</summary>
    private static void RegisterCheckouts(IEndpointRouteBuilder routes)
    {
        var gateways = routes.MapGroup("/int/v1/storefront/gateways").WithTags("storefront-gateways").RequireAuthorization();

        gateways.MapGet("/", async (ISender sender, Guid? storeId = null, bool activeOnly = false) =>
                TypedResults.Ok(await sender.Send(new GetGatewaysQuery(storeId, activeOnly))))
            .RequireAuthorization(Permissions.StorefrontListGateway)
            .Produces<IReadOnlyList<GatewayDto>>()
            .WithSummary("Ödeme geçitlerini listele");

        gateways.MapPost("/", async (CreateGatewayCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.StorefrontManageGateway)
            .WithSummary("Ödeme geçidi oluştur");

        gateways.MapPut("/{id:guid}", async (Guid id, UpdateGatewayCommand command, ISender sender) =>
                await sender.Send(command with { Id = id }) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontManageGateway)
            .WithSummary("Ödeme geçidi güncelle");

        gateways.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteGatewayCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontManageGateway)
            .WithSummary("Ödeme geçidi sil");

        var checkouts = routes.MapGroup("/int/v1/storefront/checkouts").WithTags("storefront-checkouts").RequireAuthorization();

        checkouts.MapPost("/begin", async (BeginCheckoutCommand command, ISender sender) =>
            {
                var result = await sender.Send(command);
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .RequireAuthorization(Permissions.StorefrontListCheckout)
            .Produces<CheckoutSessionResult>()
            .WithSummary("Ödeme oturumu başlat (tutarı hesaplar, ödemeyi başlatır)");

        checkouts.MapPost("/capture", async (CaptureCheckoutCommand command, ISender sender) =>
            {
                var result = await sender.Send(command);
                return result.Success ? Results.Ok(result) : Results.UnprocessableEntity(result);
            })
            .RequireAuthorization(Permissions.StorefrontListCheckout)
            .Produces<CaptureCheckoutResult>()
            .WithSummary("Ödemeyi yakala ve siparişi oluştur");

        checkouts.MapGet("/status/{token}", async (string token, ISender sender) =>
                await sender.Send(new GetCheckoutStatusQuery(token)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontListCheckout)
            .Produces<CheckoutStatusDto>()
            .WithSummary("Ödeme durumunu sorgula");
    }

    /// <summary>
    /// Sepet uçları (konsol tarafı — sipariş destek ekibinin müşteri sepetini görmesi/düzenlemesi için).
    /// Müşterinin kendi sepeti <c>/storefront/v1/carts</c> üzerinden mağaza anahtarıyla yönetilir.
    /// </summary>
    private static void RegisterCarts(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/storefront/carts").WithTags("storefront-carts").RequireAuthorization();

        group.MapPost("/", async (GetOrCreateCartCommand command, ISender sender) =>
                TypedResults.Ok(await sender.Send(command)))
            .RequireAuthorization(Permissions.StorefrontListCheckout)
            .Produces<CartDto>()
            .WithSummary("Sepeti getir veya oluştur");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetCartQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontListCheckout)
            .Produces<CartDto>()
            .WithSummary("Sepet detayı");

        group.MapPost("/{id:guid}/items", async (Guid id, AddCartItemCommand command, ISender sender) =>
                await sender.Send(command with { CartId = id }) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontListCheckout)
            .Produces<CartDto>()
            .WithSummary("Sepete ürün ekle");

        group.MapPut("/{id:guid}/items/{lineItemId}", async (Guid id, string lineItemId, UpdateCartItemCommand command, ISender sender) =>
                await sender.Send(command with { CartId = id, LineItemId = lineItemId }) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontListCheckout)
            .Produces<CartDto>()
            .WithSummary("Sepet satırı adedini güncelle");

        group.MapDelete("/{id:guid}/items/{lineItemId}", async (Guid id, string lineItemId, ISender sender) =>
                await sender.Send(new RemoveCartItemCommand(id, lineItemId)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontListCheckout)
            .Produces<CartDto>()
            .WithSummary("Sepet satırını kaldır");

        group.MapDelete("/{id:guid}/items", async (Guid id, ISender sender) =>
                await sender.Send(new EmptyCartCommand(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontListCheckout)
            .Produces<CartDto>()
            .WithSummary("Sepeti boşalt");

        group.MapGet("/{id:guid}/quote", async (Guid id, Guid dropoffPlaceId, ISender sender,
                Guid? serviceRateId = null, Guid? storeLocationId = null) =>
                await sender.Send(new GetCartQuoteQuery(id, dropoffPlaceId, serviceRateId, storeLocationId)) is { } dto
                    ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.FleetOpsQuoteService)
            .Produces<CartQuoteResult>()
            .WithSummary("Sepet için teslimat fiyat teklifi");
    }

    private static void RegisterStores(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/storefront/stores").WithTags("storefront-stores").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, string? search = null, bool? online = null) =>
                TypedResults.Ok(await sender.Send(new GetStoresQuery(page, pageSize, search, online))))
            .RequireAuthorization(Permissions.StorefrontListStore)
            .Produces<PaginatedResult<StoreDto>>()
            .WithSummary("Mağazaları listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetStoreQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontViewStore)
            .Produces<StoreDetailDto>()
            .WithSummary("Mağaza detayı (şubeler + çalışma saatleri)");

        group.MapPost("/", async (CreateStoreCommand command, ISender sender) =>
                TypedResults.Ok(await sender.Send(command)))
            .RequireAuthorization(Permissions.StorefrontCreateStore)
            .Produces<CreateStoreResult>()
            .WithSummary("Mağaza oluştur (public anahtar döner)");

        group.MapPut("/{id:guid}", async (Guid id, UpdateStoreCommand command, ISender sender) =>
                await sender.Send(command with { Id = id }) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontUpdateStore)
            .WithSummary("Mağaza güncelle");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteStoreCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontDeleteStore)
            .WithSummary("Mağaza sil");

        // Kısa ad ayrı uçta: adres müşteriye gönderiliyor ve değiştirmek gönderilmiş
        // bağlantıları kırıyor. Genel güncellemeye gömülü olsaydı, ad ya da para birimi
        // düzenleyen biri farkında olmadan bütün bağlantıları bozabilirdi.
        group.MapPut("/{id:guid}/slug", async (Guid id, SlugBody body, ISender sender) =>
            {
                var result = await sender.Send(new ChangeStoreSlugCommand(id, body.Slug));

                return result.Ok
                    ? Results.Ok(new { slug = result.Slug })
                    : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.StorefrontUpdateStore)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithSummary("Vitrin kısa adını değiştir")
            .WithDescription("Adres bu addan oluşuyor; değiştirmek gönderilmiş bağlantıları kırar.");

        // Alan adı da ayrı uçta ve aynı gerekçeyle: müşterinin markası olan adres,
        // mağaza adı düzenlenirken yanlışlıkla değişmemeli.
        group.MapPut("/{id:guid}/host", async (Guid id, HostBody body, ISender sender) =>
            {
                var result = await sender.Send(new ChangeStoreHostCommand(id, body.Host));

                return result.Ok
                    ? Results.Ok(new { host = result.Host })
                    : Results.BadRequest(new { error = result.Error });
            })
            .RequireAuthorization(Permissions.StorefrontUpdateStore)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithSummary("Vitrin alan adını belirle")
            .WithDescription("Boş gönderilirse alan adı kaldırılır; vitrin yol parçasına döner.");

        group.MapPost("/{id:guid}/locations", async (Guid id, CreateStoreLocationCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command with { StoreId = id }) }))
            .RequireAuthorization(Permissions.StorefrontUpdateStore)
            .WithSummary("Mağazaya şube ekle");

        group.MapDelete("/locations/{locationId:guid}", async (Guid locationId, ISender sender) =>
                await sender.Send(new DeleteStoreLocationCommand(locationId)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontUpdateStore)
            .WithSummary("Şube sil");

        group.MapPut("/locations/{locationId:guid}/hours", async (Guid locationId, SetStoreHoursCommand command, ISender sender) =>
                TypedResults.Ok(new { count = await sender.Send(command with { StoreLocationId = locationId }) }))
            .RequireAuthorization(Permissions.StorefrontUpdateStore)
            .WithSummary("Şube çalışma saatlerini ayarla");
    }

    private static void RegisterProducts(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/storefront/products").WithTags("storefront-products").RequireAuthorization();

        group.MapGet("/", async (ISender sender, int page = 1, int pageSize = 20, Guid? storeId = null,
                Guid? categoryId = null, ProductStatus? status = null, bool? availableOnly = null, string? search = null) =>
                TypedResults.Ok(await sender.Send(
                    new GetProductsQuery(page, pageSize, storeId, categoryId, status, availableOnly, search))))
            .RequireAuthorization(Permissions.StorefrontListProduct)
            .Produces<PaginatedResult<ProductDto>>()
            .WithSummary("Ürünleri listele");

        group.MapGet("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new GetProductQuery(id)) is { } dto ? Results.Ok(dto) : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontViewProduct)
            .Produces<ProductDetailDto>()
            .WithSummary("Ürün detayı (varyantlar + eklentiler)");

        group.MapPost("/", async (CreateProductCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.StorefrontCreateProduct)
            .WithSummary("Ürün oluştur (varyantlarıyla)");

        group.MapPut("/{id:guid}", async (Guid id, UpdateProductCommand command, ISender sender) =>
                await sender.Send(command with { Id = id }) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontUpdateProduct)
            .WithSummary("Ürün güncelle");

        group.MapDelete("/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteProductCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontDeleteProduct)
            .WithSummary("Ürün sil");


        group.MapPost("/{id:guid}/addon-categories", async (Guid id, AttachAddonCategoryCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command with { ProductId = id }) }))
            .RequireAuthorization(Permissions.StorefrontUpdateProduct)
            .WithSummary("Ürüne eklenti kategorisi bağla");
    }

    private static void RegisterCategories(IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/int/v1/storefront").WithTags("storefront-catalog").RequireAuthorization();

        group.MapGet("/categories", async (ISender sender, string? ownerType = null, Guid? ownerId = null, Guid? parentId = null) =>
                TypedResults.Ok(await sender.Send(new GetCategoriesQuery(ownerType, ownerId, parentId))))
            .RequireAuthorization(Permissions.StorefrontListCategory)
            .Produces<IReadOnlyList<CategoryDto>>()
            .WithSummary("Kategorileri listele");

        group.MapPost("/categories", async (CreateCategoryCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.StorefrontManageCategory)
            .WithSummary("Kategori oluştur");

        group.MapDelete("/categories/{id:guid}", async (Guid id, ISender sender) =>
                await sender.Send(new DeleteCategoryCommand(id)) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Permissions.StorefrontManageCategory)
            .WithSummary("Kategori sil");

        group.MapGet("/addons", async (Guid categoryId, ISender sender) =>
                TypedResults.Ok(await sender.Send(new GetProductAddonsQuery(categoryId))))
            .RequireAuthorization(Permissions.StorefrontListProduct)
            .Produces<IReadOnlyList<ProductAddonDto>>()
            .WithSummary("Eklenti kategorisindeki eklentiler");

        group.MapPost("/addons", async (CreateProductAddonCommand command, ISender sender) =>
                TypedResults.Ok(new { id = await sender.Send(command) }))
            .RequireAuthorization(Permissions.StorefrontManageCategory)
            .WithSummary("Eklenti oluştur");
    }

    public sealed record SlugBody(string Slug);

    public sealed record HostBody(string? Host);
}
