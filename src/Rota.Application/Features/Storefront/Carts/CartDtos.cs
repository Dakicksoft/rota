using Rota.Domain.Commerce;
using Rota.Domain.Entities;

namespace Rota.Application.Features.Storefront.Carts;

public sealed record CartItemDto(
    string Id, Guid ProductId, Guid StoreId, Guid? StoreLocationId, string Name, string? Description,
    string? ImageUrl, int Quantity, long UnitPrice, long Subtotal,
    IReadOnlyList<CartVariantSelection> Variants, IReadOnlyList<CartAddonSelection> Addons,
    double? Weight, string? WeightUnit);

public sealed record CartDto(
    Guid Id, string PublicId, string UniqueIdentifier, Guid? CustomerId, string Currency,
    string? DiscountCode, int TotalItems, long Subtotal, DateTime ExpiresAt,
    IReadOnlyList<CartItemDto> Items);

internal static class CartMapper
{
    public static CartDto ToDto(Cart cart)
    {
        var items = cart.GetItems()
            .Select(i => new CartItemDto(
                i.Id, i.ProductId, i.StoreId, i.StoreLocationId, i.Name, i.Description, i.ImageUrl,
                i.Quantity, i.UnitPrice, i.Subtotal, i.Variants, i.Addons, i.Weight, i.WeightUnit))
            .ToList();

        return new CartDto(
            cart.Id, cart.PublicId, cart.UniqueIdentifier, cart.CustomerId, cart.Currency,
            cart.DiscountCode, cart.TotalItems, cart.Subtotal, cart.ExpiresAt, items);
    }
}
