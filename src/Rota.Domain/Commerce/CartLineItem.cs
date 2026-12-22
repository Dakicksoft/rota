using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rota.Domain.Commerce;

/// <summary>Sepet satırında seçilmiş varyant seçeneği — fiyat etkisi <see cref="AdditionalCost"/> (kuruş).</summary>
public sealed record CartVariantSelection(
    Guid VariantId, Guid OptionId, string VariantName, string OptionName, long AdditionalCost);

/// <summary>Sepet satırına eklenmiş ilave — fiyatı satır tutarına eklenir (kuruş).</summary>
public sealed record CartAddonSelection(Guid AddonId, string Name, long Price);

/// <summary>
/// Sepet satırı. Fleetbase'de sepet <b>şemasız JSON</b>'dur; burada da öyle saklanır (jsonb) ama
/// tipli bir kayıtla okunur/yazılır. Fiyatlar satır oluşturulurken <b>kopyalanır</b> — ürün fiyatı
/// sonradan değişse bile sepetteki fiyat sabit kalır (Fleetbase davranışı).
/// </summary>
public sealed record CartLineItem
{
    public required string Id { get; init; }
    public required Guid ProductId { get; init; }
    public required Guid StoreId { get; init; }
    public Guid? StoreLocationId { get; init; }

    public required string Name { get; init; }
    public string? Description { get; init; }
    public string? ImageUrl { get; init; }

    public required int Quantity { get; init; }

    /// <summary>Ürünün satır oluşturulduğu andaki geçerli birim fiyatı (kuruş).</summary>
    public required long UnitPrice { get; init; }

    public IReadOnlyList<CartVariantSelection> Variants { get; init; } = [];
    public IReadOnlyList<CartAddonSelection> Addons { get; init; } = [];

    public DateTime? ScheduledAt { get; init; }
    public double? Weight { get; init; }
    public string? WeightUnit { get; init; }

    /// <summary>Satır ara toplamı (kuruş): (birim fiyat + varyant ekleri + eklentiler) × adet.</summary>
    [JsonIgnore]
    public long Subtotal =>
        (UnitPrice + Variants.Sum(v => v.AdditionalCost) + Addons.Sum(a => a.Price)) * Quantity;
}

/// <summary>
/// Sepet satırlarının JSON serileştirmesi. Sepet gövdesi <c>jsonb</c> bir dizi olarak saklanır;
/// bozuk/boş içerik sessizce boş sepete düşer — sepet kaybı, patlayan istekten iyidir.
/// </summary>
public static class CartItemsSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize(IEnumerable<CartLineItem> items) =>
        JsonSerializer.Serialize(items, Options);

    public static IReadOnlyList<CartLineItem> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];

        try
        {
            return JsonSerializer.Deserialize<List<CartLineItem>>(json, Options) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
