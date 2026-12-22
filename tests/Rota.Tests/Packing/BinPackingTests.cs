using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

[TestFixture]
public sealed class ExtremePointBinPackingEngineTests
{
    private readonly ExtremePointBinPackingEngine _engine = new();

    /// <summary>Küçük bir test kasası: 3 m × 2 m × 2 m, 1000 kg.</summary>
    private static CargoBaySpec Bay(
        int lengthMm = 3_000, int widthMm = 2_000, int heightMm = 2_000, int maxPayloadKg = 1_000,
        int? maxFront = null, int? maxRear = null, int? doorW = null, int? doorH = null) =>
        new()
        {
            Bay = new Dimensions3D(lengthMm, widthMm, heightMm),
            MaxPayloadKg = maxPayloadKg,
            MaxFrontAxleLoadKg = maxFront,
            MaxRearAxleLoadKg = maxRear,
            DoorWidthMm = doorW,
            DoorHeightMm = doorH,
        };

    private static CargoItemInput Item(
        string label, int l = 1_000, int w = 1_000, int h = 1_000, double weightKg = 100,
        int quantity = 1, StackingRule rule = StackingRule.Stackable,
        double? maxOnTop = null, AllowedRotations rotations = AllowedRotations.RotateXY) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            Label = label,
            Dimensions = new Dimensions3D(l, w, h),
            WeightKg = weightKg,
            Quantity = quantity,
            StackingRule = rule,
            MaxStackWeightOnTopKg = maxOnTop,
            AllowedRotations = rotations,
        };

    private BinPackingResult Pack(CargoBaySpec bay, params CargoItemInput[] items) =>
        _engine.PackAsync(new BinPackingRequest(bay, items)).GetAwaiter().GetResult();

    [Test]
    public void Items_are_placed_without_overlapping()
    {
        var result = Pack(Bay(), Item("A"), Item("B"), Item("C"));

        Assert.That(result.PlacedItems, Has.Count.EqualTo(3));

        // Hiçbir çift, üç eksende birden kesişmemeli.
        foreach (var (a, b) in result.PlacedItems
                     .SelectMany((a, i) => result.PlacedItems.Skip(i + 1).Select(b => (a, b))))
        {
            var overlaps =
                a.Position.X < b.Position.X + b.OrientedDimensions.LengthMm &&
                b.Position.X < a.Position.X + a.OrientedDimensions.LengthMm &&
                a.Position.Y < b.Position.Y + b.OrientedDimensions.WidthMm &&
                b.Position.Y < a.Position.Y + a.OrientedDimensions.WidthMm &&
                a.Position.Z < b.Position.Z + b.OrientedDimensions.HeightMm &&
                b.Position.Z < a.Position.Z + a.OrientedDimensions.HeightMm;

            Assert.That(overlaps, Is.False, $"{a.Label} ile {b.Label} çakışıyor.");
        }
    }

    [Test]
    public void Items_stay_inside_the_bay()
    {
        var bay = Bay();
        var result = Pack(bay, Item("A", quantity: 5));

        foreach (var p in result.PlacedItems)
        {
            Assert.Multiple(() =>
            {
                Assert.That(p.Position.X + p.OrientedDimensions.LengthMm, Is.LessThanOrEqualTo(bay.Bay.LengthMm));
                Assert.That(p.Position.Y + p.OrientedDimensions.WidthMm, Is.LessThanOrEqualTo(bay.Bay.WidthMm));
                Assert.That(p.Position.Z + p.OrientedDimensions.HeightMm, Is.LessThanOrEqualTo(bay.Bay.HeightMm));
            });
        }
    }

    [Test]
    public void Oversized_item_is_reported_as_unplaced()
    {
        var result = Pack(Bay(), Item("Devasa", l: 9_000, w: 9_000, h: 9_000, rotations: AllowedRotations.None));

        Assert.Multiple(() =>
        {
            Assert.That(result.PlacedItems, Is.Empty);
            Assert.That(result.UnplacedItems, Has.Count.EqualTo(1));
            Assert.That(result.UnplacedItems[0].Reason, Does.Contain("boşluk"));
        });
    }

    [Test]
    public void Payload_limit_is_enforced_not_just_reported()
    {
        // Kaynak sezgiselde ağırlık yalnızca yüzde olarak raporlanıyordu; kapasite aşılabiliyordu.
        var result = Pack(Bay(maxPayloadKg: 250), Item("Ağır", weightKg: 100, quantity: 5));

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalWeightKg, Is.LessThanOrEqualTo(250),
                "Toplam ağırlık azami yükü aşmamalı.");
            Assert.That(result.PlacedItems, Has.Count.EqualTo(2));
            Assert.That(result.UnplacedItems, Has.Count.EqualTo(3));
            Assert.That(result.UnplacedItems[0].Reason, Does.Contain("Azami yük"));
            Assert.That(result.WeightUtilizationPercent, Is.LessThanOrEqualTo(100));
        });
    }

    [Test]
    public void Item_that_cannot_pass_the_door_is_rejected_early()
    {
        var result = Pack(
            Bay(doorW: 1_000, doorH: 1_000),
            Item("Geniş", l: 1_000, w: 1_800, h: 1_800, rotations: AllowedRotations.None));

        Assert.Multiple(() =>
        {
            Assert.That(result.PlacedItems, Is.Empty);
            Assert.That(result.UnplacedItems[0].Reason, Does.Contain("kapı"));
        });
    }

    [Test]
    public void Nothing_is_stacked_on_a_not_stackable_item()
    {
        // Kasa tam iki kutu genişliğinde: ikinci kutu ya yanına ya üstüne gider.
        var result = Pack(
            Bay(lengthMm: 1_000, widthMm: 1_000, heightMm: 3_000),
            Item("Alt", l: 1_000, w: 1_000, h: 1_000, rule: StackingRule.NotStackable),
            Item("Üst", l: 1_000, w: 1_000, h: 1_000));

        var bottom = result.PlacedItems.FirstOrDefault(p => p.Label == "Alt");
        var top = result.PlacedItems.FirstOrDefault(p => p.Label == "Üst");

        Assert.Multiple(() =>
        {
            Assert.That(bottom, Is.Not.Null);
            Assert.That(top, Is.Null, "İstiflenemez parçanın üstüne yük konmamalı.");
            Assert.That(result.UnplacedItems, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Fragile_item_accepts_only_light_loads_on_top()
    {
        // Kırılabilir parça altta kalmalı ki kural sınansın. Hacimler eşit olduğunda motor
        // ağıra öncelik verdiğinden kırılabilir olan bilerek daha ağır seçilir.
        var heavy = Pack(
            Bay(lengthMm: 1_000, widthMm: 1_000, heightMm: 3_000),
            Item("Kırılabilir", rule: StackingRule.FragileTopOnly, maxOnTop: 20, weightKg: 100),
            Item("Ağır", weightKg: 80));

        var light = Pack(
            Bay(lengthMm: 1_000, widthMm: 1_000, heightMm: 3_000),
            Item("Kırılabilir", rule: StackingRule.FragileTopOnly, maxOnTop: 20, weightKg: 100),
            Item("Hafif", weightKg: 10));

        Assert.Multiple(() =>
        {
            Assert.That(heavy.PlacedItems.Any(p => p.Label == "Ağır"), Is.False,
                "Sınırdan ağır yük kırılabilir parçanın üstüne konmamalı.");
            Assert.That(light.PlacedItems.Any(p => p.Label == "Hafif"), Is.True,
                "Sınır altındaki yük konabilmeli.");
        });
    }

    [Test]
    public void Must_be_on_top_item_never_gets_anything_above_it()
    {
        var result = Pack(
            Bay(lengthMm: 1_000, widthMm: 1_000, heightMm: 3_000),
            Item("İlk teslim", rule: StackingRule.MustBeOnTop),
            Item("Sonraki"));

        var mustBeOnTop = result.PlacedItems.First(p => p.Label == "İlk teslim");
        var above = result.PlacedItems
            .Where(p => p.Label != "İlk teslim")
            .Any(p => p.Position.Z >= mustBeOnTop.Position.Z + mustBeOnTop.OrientedDimensions.HeightMm);

        Assert.That(above, Is.False, "MustBeOnTop parçanın üstüne hiçbir şey konmamalı.");
    }

    [Test]
    public void Floating_items_are_not_allowed()
    {
        var result = Pack(Bay(), Item("A", quantity: 4));

        foreach (var p in result.PlacedItems.Where(p => p.Position.Z > 0))
        {
            // Havada duran kutu olmamalı: altında, aynı seviyede biten bir parça bulunmalı.
            var supported = result.PlacedItems.Any(other =>
                other != p &&
                other.Position.Z + other.OrientedDimensions.HeightMm == p.Position.Z);

            Assert.That(supported, Is.True, $"{p.Label} havada duruyor.");
        }
    }

    [Test]
    public void Axle_balance_is_flagged_when_limits_are_exceeded()
    {
        var result = Pack(
            Bay(maxPayloadKg: 1_000, maxFront: 50, maxRear: 50),
            Item("Ağır", weightKg: 400));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsAxleBalanceValid, Is.False);
            Assert.That(result.FrontAxleLoadKg + result.RearAxleLoadKg, Is.EqualTo(400).Within(0.5),
                "Aks yüklerinin toplamı toplam ağırlığa eşit olmalı.");
        });
    }

    [Test]
    public void Axle_check_is_skipped_when_limits_are_unknown()
    {
        var result = Pack(Bay(), Item("A", weightKg: 500));

        Assert.That(result.IsAxleBalanceValid, Is.True,
            "Aks sınırı tanımlı değilse plan geçersiz sayılmamalı.");
    }

    [Test]
    public void Utilization_is_reported()
    {
        // Kasa 3×2×2 m = 12 m³; kutu 1×1×1 m = 1 m³ → 1 kutu ≈ %8,3
        var result = Pack(Bay(), Item("A"));

        Assert.Multiple(() =>
        {
            Assert.That(result.VolumeUtilizationPercent, Is.EqualTo(8.3).Within(0.1));
            Assert.That(result.WeightUtilizationPercent, Is.EqualTo(10).Within(0.1));
            Assert.That(result.TotalWeightKg, Is.EqualTo(100));
        });
    }

    [Test]
    public void Invalid_dimensions_are_reported_not_crashed()
    {
        var result = Pack(Bay(), Item("Ölçüsüz", l: 0, w: 0, h: 0));

        Assert.Multiple(() =>
        {
            Assert.That(result.UnplacedItems, Has.Count.EqualTo(1));
            Assert.That(result.UnplacedItems[0].Reason, Does.Contain("Ölçü"));
        });
    }

    [Test]
    public void Rotation_lets_a_long_item_fit_across_the_bay()
    {
        // 2,5 m uzunluk 2 m'lik kasaya sığmaz ama çevrilince 2,5 m genişliğe... o da sığmaz.
        // Bu yüzden kasa 2,6 m genişletilir: yalnızca döndürerek sığar.
        var bay = Bay(lengthMm: 2_000, widthMm: 2_600, heightMm: 2_000);

        var withRotation = Pack(bay, Item("Uzun", l: 2_500, w: 800, h: 800, rotations: AllowedRotations.RotateXY));
        var withoutRotation = Pack(bay, Item("Uzun", l: 2_500, w: 800, h: 800, rotations: AllowedRotations.None));

        Assert.Multiple(() =>
        {
            Assert.That(withRotation.PlacedItems, Has.Count.EqualTo(1), "Döndürmeye izin varsa sığmalı.");
            Assert.That(withoutRotation.PlacedItems, Is.Empty, "Döndürme yasaksa sığmamalı.");
        });
    }

    [Test]
    public void Packing_sequence_is_assigned_in_load_order()
    {
        var result = Pack(Bay(), Item("A", quantity: 3));

        Assert.That(result.PlacedItems.Select(p => p.PackingSequence),
            Is.EqualTo(new[] { 0, 1, 2 }), "Yükleme sırası artan olmalı (boşaltma bunun tersi).");
    }
}
