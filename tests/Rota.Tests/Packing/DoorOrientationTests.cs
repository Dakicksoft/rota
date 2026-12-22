using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

/// <summary>
/// Kapı açıklığı yalnızca "parça araca girebilir mi" sorusunu değil, <b>hangi yönde girdiğini</b>
/// de belirler: dolu bir kasada parçayı içeride çevirmek çoğu zaman mümkün olmadığından yerleşim
/// yönü kapıdan geçebilen yönlerle sınırlanır.
/// </summary>
[TestFixture]
public sealed class DoorOrientationTests
{
    private readonly ExtremePointBinPackingEngine _engine = new();

    /// <summary>Alçak ve dar kapılı geniş kasa — yön kısıtı burada belirleyici olur.</summary>
    private static CargoBaySpec Bay(
        int doorW = 1_200, int doorH = 1_200, bool requireDoorCompatible = true) => new()
    {
        Bay = new Dimensions3D(6_000, 3_000, 3_000),
        MaxPayloadKg = 10_000,
        DoorWidthMm = doorW,
        DoorHeightMm = doorH,
        RequireDoorCompatibleOrientation = requireDoorCompatible,
    };

    private static CargoItemInput Item(
        string label, int l, int w, int h, AllowedRotations rotations = AllowedRotations.All) => new()
    {
        Id = Guid.CreateVersion7(),
        Label = label,
        Dimensions = new Dimensions3D(l, w, h),
        WeightKg = 100,
        AllowedRotations = rotations,
    };

    private BinPackingResult Pack(CargoBaySpec bay, params CargoItemInput[] items) =>
        _engine.PackAsync(new BinPackingRequest(bay, items)).GetAwaiter().GetResult();

    [Test]
    public void Placed_orientation_can_pass_through_the_door()
    {
        // 2,5 m uzun ama kesiti dar bir kutu: yalnızca uzun kenarı içeri bakarken kapıdan geçer.
        var result = Pack(Bay(), Item("Uzun kiriş", 2_500, 1_000, 1_000));

        Assert.That(result.PlacedItems, Has.Count.EqualTo(1));

        var placed = result.PlacedItems[0].OrientedDimensions;
        var passes = (placed.WidthMm <= 1_200 && placed.HeightMm <= 1_200)
                     || (placed.HeightMm <= 1_200 && placed.WidthMm <= 1_200);

        Assert.That(passes, Is.True,
            $"Yerleştirilen yön ({placed.LengthMm}×{placed.WidthMm}×{placed.HeightMm}) kapıdan geçmiyor.");
    }

    [Test]
    public void Item_that_fits_no_orientation_is_still_rejected()
    {
        // Her yönde kapıdan büyük → araca hiç giremez.
        var result = Pack(Bay(), Item("Devasa", 2_000, 2_000, 2_000));

        Assert.Multiple(() =>
        {
            Assert.That(result.PlacedItems, Is.Empty);
            Assert.That(result.UnplacedItems[0].Reason, Does.Contain("kapı"));
        });
    }

    [Test]
    public void Relaxed_mode_allows_turning_the_item_inside()
    {
        // Kısıt kapatıldığında motor kapıdan geçmeyen bir yönü de seçebilir (içeride çevrilir
        // varsayımı). Her iki modda da parça yerleşmeli — fark yönlendirmede.
        var item = Item("Uzun kiriş", 2_500, 1_000, 1_000);

        var strict = Pack(Bay(), item);
        var relaxed = Pack(Bay(requireDoorCompatible: false), item);

        Assert.Multiple(() =>
        {
            Assert.That(strict.PlacedItems, Has.Count.EqualTo(1));
            Assert.That(relaxed.PlacedItems, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Door_frame_is_not_assumed_square()
    {
        // Geniş ama alçak kapı: 1600 geniş × 900 yüksek. Kutu 1500×800 kesitli — yalnızca
        // yatık girer; motor bunu bulabilmeli.
        var bay = new CargoBaySpec
        {
            Bay = new Dimensions3D(6_000, 3_000, 3_000),
            MaxPayloadKg = 10_000,
            DoorWidthMm = 1_600,
            DoorHeightMm = 900,
        };

        var result = Pack(bay, Item("Yassı pano", 2_000, 1_500, 800));

        Assert.That(result.PlacedItems, Has.Count.EqualTo(1),
            "Kapı çerçevesi dikdörtgen; parçanın yatık hâli denenmeli.");
    }

    [Test]
    public void No_door_dimensions_means_no_constraint()
    {
        var bay = new CargoBaySpec
        {
            Bay = new Dimensions3D(6_000, 3_000, 3_000),
            MaxPayloadKg = 10_000,
        };

        var result = Pack(bay, Item("Büyük", 2_000, 2_000, 2_000));

        Assert.That(result.PlacedItems, Has.Count.EqualTo(1),
            "Kapı ölçüsü bilinmiyorsa kısıt uygulanmamalı.");
    }

    [Test]
    public void Rotation_ban_is_still_honoured()
    {
        // Döndürme yasaksa yalnızca varsayılan yön denenir; o da kapıdan geçmiyorsa parça elenir.
        var result = Pack(Bay(), Item("Sabit", 1_000, 2_000, 2_000, AllowedRotations.None));

        Assert.That(result.UnplacedItems, Has.Count.EqualTo(1));
    }
}
