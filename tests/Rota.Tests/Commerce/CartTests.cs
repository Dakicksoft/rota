using Rota.Domain.Commerce;
using Rota.Domain.Entities;

namespace Rota.Tests.Commerce;

[TestFixture]
public sealed class CartTests
{
    private static readonly DateTime Now = new(2026, 1, 15, 10, 0, 0, DateTimeKind.Utc);

    private static CartLineItem Item(
        string id, Guid? productId = null, int quantity = 1, long unitPrice = 10_000,
        IReadOnlyList<CartVariantSelection>? variants = null,
        IReadOnlyList<CartAddonSelection>? addons = null) =>
        new()
        {
            Id = id,
            ProductId = productId ?? Guid.CreateVersion7(),
            StoreId = Guid.CreateVersion7(),
            Name = "Ürün",
            Quantity = quantity,
            UnitPrice = unitPrice,
            Variants = variants ?? [],
            Addons = addons ?? [],
        };

    [Test]
    public void Line_subtotal_includes_variants_and_addons_times_quantity()
    {
        var item = Item("i1", quantity: 3, unitPrice: 10_000,
            variants: [new CartVariantSelection(Guid.CreateVersion7(), Guid.CreateVersion7(), "Boyut", "Büyük", 1_500)],
            addons: [new CartAddonSelection(Guid.CreateVersion7(), "Ekstra", 500)]);

        // (10000 + 1500 + 500) × 3
        Assert.That(item.Subtotal, Is.EqualTo(36_000));
    }

    [Test]
    public void Adding_same_configuration_merges_quantity()
    {
        var cart = Cart.Create("device-1", Now);
        var productId = Guid.CreateVersion7();

        cart.AddItem(Item("i1", productId, quantity: 2));
        cart.AddItem(Item("i2", productId, quantity: 3));

        Assert.Multiple(() =>
        {
            Assert.That(cart.GetItems(), Has.Count.EqualTo(1));
            Assert.That(cart.TotalItems, Is.EqualTo(5));
        });
    }

    [Test]
    public void Adding_same_product_with_different_variant_keeps_separate_lines()
    {
        var cart = Cart.Create("device-1", Now);
        var productId = Guid.CreateVersion7();
        var variantId = Guid.CreateVersion7();

        cart.AddItem(Item("i1", productId,
            variants: [new CartVariantSelection(variantId, Guid.CreateVersion7(), "Boyut", "Küçük", 0)]));
        cart.AddItem(Item("i2", productId,
            variants: [new CartVariantSelection(variantId, Guid.CreateVersion7(), "Boyut", "Büyük", 2_000)]));

        Assert.That(cart.GetItems(), Has.Count.EqualTo(2));
    }

    [Test]
    public void Cart_subtotal_sums_all_lines()
    {
        var cart = Cart.Create("device-1", Now);
        cart.AddItem(Item("i1", quantity: 2, unitPrice: 5_000));   // 10.000
        cart.AddItem(Item("i2", quantity: 1, unitPrice: 7_500));   //  7.500

        Assert.That(cart.Subtotal, Is.EqualTo(17_500));
    }

    [Test]
    public void Updating_quantity_to_zero_removes_the_line()
    {
        var cart = Cart.Create("device-1", Now);
        cart.AddItem(Item("i1"));

        var lineId = cart.GetItems()[0].Id;
        Assert.Multiple(() =>
        {
            Assert.That(cart.UpdateItemQuantity(lineId, 0), Is.True);
            Assert.That(cart.GetItems(), Is.Empty);
        });
    }

    [Test]
    public void Expiry_is_seven_days_and_reported_correctly()
    {
        var cart = Cart.Create("device-1", Now);

        Assert.Multiple(() =>
        {
            Assert.That(cart.ExpiresAt, Is.EqualTo(Now.AddDays(7)));
            Assert.That(cart.IsExpired(Now.AddDays(6)), Is.False);
            Assert.That(cart.IsExpired(Now.AddDays(8)), Is.True);
        });
    }

    [Test]
    public void Corrupt_items_json_degrades_to_empty_cart()
    {
        var cart = Cart.Create("device-1", Now);
        cart.SetItems([Item("i1")]);

        // Bozuk JSON'da patlamak yerine boş sepete düşülür.
        Assert.That(CartItemsSerializer.Deserialize("{ bozuk"), Is.Empty);
    }

    [Test]
    public void Items_round_trip_through_json()
    {
        var original = Item("i1", quantity: 2, unitPrice: 4_200,
            addons: [new CartAddonSelection(Guid.CreateVersion7(), "Ekstra", 300)]);

        var restored = CartItemsSerializer.Deserialize(CartItemsSerializer.Serialize([original]));

        Assert.Multiple(() =>
        {
            Assert.That(restored, Has.Count.EqualTo(1));
            Assert.That(restored[0].UnitPrice, Is.EqualTo(4_200));
            Assert.That(restored[0].Addons, Has.Count.EqualTo(1));
            Assert.That(restored[0].Subtotal, Is.EqualTo(original.Subtotal));
        });
    }
}
