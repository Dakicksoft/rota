using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Domain.Packing;

namespace Rota.Tests.Packing;

/// <summary>
/// Genel istif kuralları (ağır/hafif, büyük/küçük taban), kat sınırı, kırılgan yükün zincir
/// boyunca sınırı ve teslim sırası erişilebilirliği — kural düzeyinde.
/// </summary>
[TestFixture]
public sealed class StackingAndAccessRuleTests
{
    private static readonly Guid ItemA = Guid.CreateVersion7();

    private static PlacedItem Placed(
        int x, int y, int z, int l = 1_000, int w = 1_000, int h = 1_000, double weightKg = 100,
        StackingRule rule = StackingRule.Stackable, double? maxOnTop = null, int? deliverySequence = null,
        Guid? id = null) =>
        new(id ?? Guid.CreateVersion7(), "parça", new Position3D(x, y, z), new Dimensions3D(l, w, h),
            weightKg, 0, StackingRule: rule, MaxStackWeightOnTopKg: maxOnTop, DeliverySequence: deliverySequence);

    private static readonly Dimensions3D Cube = new(1_000, 1_000, 1_000);

    // ── Ağır yük hafifin üstüne konmaz ──────────────────────────────────────

    [Test]
    public void Heavy_item_is_rejected_on_a_clearly_lighter_one()
    {
        var placed = new[] { Placed(0, 0, 0, weightKg: 100) };
        var onTop = new Position3D(0, 0, 1_000);

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.RespectsStackingRules(onTop, Cube, 120, placed), Is.False, "%20 ağır");
            Assert.That(PlacementRules.RespectsStackingRules(onTop, Cube, 110, placed), Is.True, "%10 tolerans içinde");
            Assert.That(PlacementRules.RespectsStackingRules(onTop, Cube, 120, placed, StackingPolicy.None), Is.True,
                "kural kapatılabilir");
        });
    }

    [Test]
    public void Heavy_item_cannot_be_slid_under_as_a_base_for_a_heavier_one()
    {
        // Sarkan 200 kg'lık kutunun altına 100 kg'lık parça sokulursa ağır olan hafifin üstünde kalır.
        var overhang = new[] { Placed(0, 0, 1_000, weightKg: 200) };

        Assert.That(PlacementRules.RespectsStackingRulesAsBase(
            new Position3D(0, 0, 0), Cube, StackingRule.Stackable, null, overhang, weightKg: 100), Is.False);
    }

    // ── Büyük taban küçüğün üstüne konmaz ───────────────────────────────────

    [Test]
    public void Big_base_is_rejected_on_small_boxes()
    {
        // İki küçük koli yan yana; üstüne ikisini birden kaplayan geniş yük köprü kuramaz.
        var placed = new[]
        {
            Placed(0, 0, 0, l: 500, w: 1_000, weightKg: 300),
            Placed(500, 0, 0, l: 500, w: 1_000, weightKg: 300),
        };

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.RespectsStackingRules(new Position3D(0, 0, 1_000), Cube, 100, placed), Is.False);
            Assert.That(PlacementRules.RespectsStackingRules(
                new Position3D(0, 0, 1_000), Cube, 100, placed, StackingPolicy.None), Is.True);
        });
    }

    // ── Kat sınırı ──────────────────────────────────────────────────────────

    [Test]
    public void Same_item_stack_count_is_limited()
    {
        var placed = new[]
        {
            Placed(0, 0, 0, h: 400, id: ItemA),
            Placed(0, 0, 400, h: 400, id: ItemA),
        };
        var third = new Position3D(0, 0, 800);
        var dim = new Dimensions3D(1_000, 1_000, 400);

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.RespectsStackingRules(third, dim, 100, placed, null, ItemA, 2), Is.False);
            Assert.That(PlacementRules.RespectsStackingRules(third, dim, 100, placed, null, ItemA, 3), Is.True);
            // Başka kalemin üstüne gelince sayım sıfırlanır.
            Assert.That(PlacementRules.RespectsStackingRules(third, dim, 100, placed, null, Guid.CreateVersion7(), 1), Is.True);
        });
    }

    // ── Kırılgan yük: sınır bütün yığına uygulanır ──────────────────────────

    [Test]
    public void Fragile_limit_applies_to_the_whole_stack_above_it()
    {
        // Altta kırılgan (üstüne en fazla 50 kg); ortada 40 kg; tepeye 20 kg daha gelirse 60 kg olur.
        var placed = new[]
        {
            Placed(0, 0, 0, weightKg: 100, rule: StackingRule.FragileTopOnly, maxOnTop: 50),
            Placed(0, 0, 1_000, weightKg: 40),
        };

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.RespectsStackingRules(
                new Position3D(0, 0, 2_000), Cube, 20, placed, StackingPolicy.None), Is.False);
            Assert.That(PlacementRules.RespectsStackingRules(
                new Position3D(0, 0, 2_000), Cube, 10, placed, StackingPolicy.None), Is.True);
        });
    }

    [Test]
    public void Fragile_item_without_a_limit_carries_at_most_its_own_weight()
    {
        // "Kırılabilir" seçilip kg girilmezse kural yok sayılmamalı: sınır parçanın kendi ağırlığı.
        var placed = new[] { Placed(0, 0, 0, weightKg: 30, rule: StackingRule.FragileTopOnly) };
        var onTop = new Position3D(0, 0, 1_000);

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.RespectsStackingRules(onTop, Cube, 40, placed, StackingPolicy.None), Is.False);
            Assert.That(PlacementRules.RespectsStackingRules(onTop, Cube, 25, placed, StackingPolicy.None), Is.True);
        });
    }

    // ── Teslim sırası erişilebilirliği ──────────────────────────────────────

    [Test]
    public void Later_stop_on_top_of_earlier_stop_blocks_it()
    {
        var placed = new[] { Placed(0, 0, 0, deliverySequence: 1) };

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.RespectsDeliveryOrder(new Position3D(0, 0, 1_000), Cube, 2, placed), Is.False);
            // Tersi serbest: önce inecek yük sonra inecek olanın üstünde durabilir.
            Assert.That(PlacementRules.RespectsDeliveryOrder(
                new Position3D(0, 0, 1_000), Cube, 1, [Placed(0, 0, 0, deliverySequence: 2)]), Is.True);
        });
    }

    [Test]
    public void Earlier_stop_cannot_be_placed_behind_a_later_stop_in_the_same_lane()
    {
        // Kural iki yönlü: motor parçaları hangi sırayla koyarsa koysun aynı ölçüt geçerli.
        var placed = new[] { Placed(2_000, 0, 0, deliverySequence: 2) };

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.RespectsDeliveryOrder(new Position3D(0, 0, 0), Cube, 1, placed), Is.False);
            Assert.That(PlacementRules.RespectsDeliveryOrder(new Position3D(0, 1_000, 0), Cube, 1, placed), Is.True,
                "komşu şerit");
            Assert.That(PlacementRules.RespectsDeliveryOrder(new Position3D(3_000, 0, 0), Cube, 1, placed), Is.True,
                "kapı tarafında");
        });
    }
}
