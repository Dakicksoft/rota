using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

/// <summary>
/// LIFO teslim sırası: kasa arkadan boşaltılır, dolayısıyla ilk teslim edilecek yük kapıya
/// yakın (X büyük), geç teslim edilecek yük içeride (X küçük) olmalıdır.
/// </summary>
[TestFixture]
public sealed class LifoOrderingTests
{
    private readonly ExtremePointBinPackingEngine _engine = new();

    /// <summary>Uzun ve dar kasa — parçalar X ekseninde arka arkaya dizilir, sıra gözle görülür.</summary>
    private static CargoBaySpec Bay() => new()
    {
        Bay = new Dimensions3D(6_000, 1_000, 1_000),
        MaxPayloadKg = 10_000,
    };

    private static CargoItemInput Item(string label, int? deliverySequence, int length = 1_000) => new()
    {
        Id = Guid.CreateVersion7(),
        Label = label,
        Dimensions = new Dimensions3D(length, 1_000, 1_000),
        WeightKg = 100,
        DeliverySequence = deliverySequence,
        AllowedRotations = AllowedRotations.None,
    };

    private BinPackingResult Pack(params CargoItemInput[] items) =>
        _engine.PackAsync(new BinPackingRequest(Bay(), items)).GetAwaiter().GetResult();

    private static double CenterX(PlacedItem item) =>
        item.Position.X + item.OrientedDimensions.LengthMm / 2.0;

    [Test]
    public void First_delivery_ends_up_closest_to_the_door()
    {
        // Durak 1 ilk boşaltılır → kapıya (X büyük) en yakın olmalı.
        var result = Pack(
            Item("1. durak", 1),
            Item("2. durak", 2),
            Item("3. durak", 3));

        var first = result.PlacedItems.First(p => p.Label == "1. durak");
        var second = result.PlacedItems.First(p => p.Label == "2. durak");
        var third = result.PlacedItems.First(p => p.Label == "3. durak");

        Assert.Multiple(() =>
        {
            Assert.That(result.UnplacedItems, Is.Empty);
            Assert.That(CenterX(first), Is.GreaterThan(CenterX(second)),
                "1. durak yükü 2. duraktan kapıya daha yakın olmalı.");
            Assert.That(CenterX(second), Is.GreaterThan(CenterX(third)),
                "2. durak yükü 3. duraktan kapıya daha yakın olmalı.");
        });
    }

    [Test]
    public void Loading_order_is_the_reverse_of_delivery_order()
    {
        // Son teslim ilk yüklenir: yükleme sırası (PackingSequence) teslim sırasının tersidir.
        var result = Pack(
            Item("1. durak", 1),
            Item("2. durak", 2),
            Item("3. durak", 3));

        var byLoadOrder = result.PlacedItems
            .OrderBy(p => p.PackingSequence)
            .Select(p => p.Label)
            .ToList();

        Assert.That(byLoadOrder, Is.EqualTo(new[] { "3. durak", "2. durak", "1. durak" }));
    }

    [Test]
    public void Items_in_the_same_stop_are_not_constrained_against_each_other()
    {
        // Aynı duraktaki iki parça arasında sıra kısıtı yok — ikisi de yerleşebilmeli.
        var result = Pack(
            Item("A", 1), Item("B", 1), Item("C", 2));

        Assert.That(result.PlacedItems, Has.Count.EqualTo(3));
    }

    [Test]
    public void Without_delivery_sequence_no_ordering_constraint_is_applied()
    {
        // Sıra verilmeyen parçalar kısıta girmez; kasa serbestçe doldurulur.
        var result = Pack(
            Item("A", null), Item("B", null), Item("C", null));

        Assert.Multiple(() =>
        {
            Assert.That(result.PlacedItems, Has.Count.EqualTo(3));
            Assert.That(result.UnplacedItems, Is.Empty);
        });
    }

    [Test]
    public void Unsequenced_items_do_not_block_sequenced_ones()
    {
        // Karışık veri (bazı kolilerde durak bilgisi yok) planı bozmamalı.
        var result = Pack(
            Item("Sırasız", null),
            Item("1. durak", 1),
            Item("2. durak", 2));

        Assert.Multiple(() =>
        {
            Assert.That(result.PlacedItems, Has.Count.EqualTo(3));

            var first = result.PlacedItems.First(p => p.Label == "1. durak");
            var second = result.PlacedItems.First(p => p.Label == "2. durak");
            Assert.That(CenterX(first), Is.GreaterThan(CenterX(second)));
        });
    }

    [Test]
    public void Delivery_sequence_is_carried_into_the_placement()
    {
        var result = Pack(Item("1. durak", 1));

        Assert.That(result.PlacedItems[0].DeliverySequence, Is.EqualTo(1));
    }

    [Test]
    public void Tight_bay_still_respects_order_or_drops_the_item()
    {
        // Kasaya 6 parça sığar; 7. parça sığmaz. Yerleşenlerde sıra bozulmamalı.
        var items = Enumerable.Range(1, 7).Select(i => Item($"{i}. durak", i)).ToArray();
        var result = Pack(items);

        var placed = result.PlacedItems
            .Where(p => p.DeliverySequence is not null)
            .OrderBy(p => p.DeliverySequence)
            .ToList();

        for (var i = 1; i < placed.Count; i++)
        {
            Assert.That(CenterX(placed[i - 1]), Is.GreaterThan(CenterX(placed[i])),
                $"{placed[i - 1].Label} ile {placed[i].Label} arasında LIFO sırası bozulmuş.");
        }
    }
}
