using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Domain.Packing;

namespace Rota.Tests.Packing;

/// <summary>Taban kullanımı: yük boyu, LDM ve euro palet yeri.</summary>
[TestFixture]
public sealed class FloorMetricsTests
{
    private static readonly Dimensions3D StandardTrailer = new(13_600, 2_450, 2_700);

    private static PlacedItem Box(int x, int y, int z, int l, int w, int h = 1_000) =>
        new(Guid.NewGuid(), "kutu", new Position3D(x, y, z), new Dimensions3D(l, w, h), 100, 0);

    [Test]
    public void Empty_plan_has_no_floor_metrics() =>
        Assert.That(PlacementRules.ComputeFloorMetrics(StandardTrailer, []), Is.Null);

    [Test]
    public void Full_width_row_of_pallets_counts_as_loading_metres_and_pallet_places()
    {
        // Üç euro palet yan yana (800 genişlik), dört sıra: 4,8 m, 12 palet yeri.
        var placed = Enumerable.Range(0, 4)
            .SelectMany(row => Enumerable.Range(0, 3).Select(col => Box(row * 1_200, col * 800, 0, 1_200, 800)))
            .ToList();

        var floor = PlacementRules.ComputeFloorMetrics(StandardTrailer, placed)!;

        Assert.Multiple(() =>
        {
            Assert.That(floor.LoadLengthMm, Is.EqualTo(4_800));
            Assert.That(floor.LoadingMetres, Is.EqualTo(4.8));
            Assert.That(floor.PalletPlacesUsed, Is.EqualTo(12));
            Assert.That(floor.DoorGapMm, Is.EqualTo(8_800));
            Assert.That(floor.FrontGapMm, Is.Zero);
        });
    }

    [Test]
    public void Stacked_items_do_not_take_extra_pallet_places()
    {
        var placed = new List<PlacedItem> { Box(0, 0, 0, 1_200, 800), Box(0, 0, 1_000, 1_200, 800) };

        Assert.That(PlacementRules.ComputeFloorMetrics(StandardTrailer, placed)!.PalletPlacesUsed, Is.EqualTo(1));
    }

    [Test]
    public void Narrow_body_scales_loading_metres_by_width()
    {
        var van = new Dimensions3D(4_000, 1_800, 1_900);

        var floor = PlacementRules.ComputeFloorMetrics(van, [Box(0, 0, 0, 2_000, 1_800)])!;

        // 2 m × (1,8 / 2,4) = 1,5 LDM
        Assert.That(floor.LoadingMetres, Is.EqualTo(1.5));
    }

    [Test]
    public void Standard_trailer_offers_at_least_33_euro_pallet_places()
    {
        var floor = PlacementRules.ComputeFloorMetrics(StandardTrailer, [Box(0, 0, 0, 1_200, 800)])!;

        Assert.That(floor.PalletPlacesTotal, Is.GreaterThanOrEqualTo(33));
    }

    [Test]
    public void Item_straddling_the_middle_splits_its_weight_by_length()
    {
        // Kasa 13,6 m, orta 6,8 m. Parça 6,0–8,0 m: 0,8 m önde, 1,2 m arkada → %40 ön yarı.
        var floor = PlacementRules.ComputeFloorMetrics(StandardTrailer, [Box(6_000, 0, 0, 2_000, 800)])!;

        Assert.That(floor.FrontHalfWeightPercent, Is.EqualTo(40));
    }

    [Test]
    public void Deck_height_gives_heights_above_ground()
    {
        // İki eş ağırlıklı kutu üst üste: tepe 2,0 m, ağırlık merkezi 1,0 m; taban 1,2 m.
        var floor = PlacementRules.ComputeFloorMetrics(StandardTrailer,
            [Box(0, 0, 0, 1_200, 800), Box(0, 0, 1_000, 1_200, 800)], deckHeightMm: 1_200)!;

        Assert.Multiple(() =>
        {
            Assert.That(floor.LoadTopMm, Is.EqualTo(2_000));
            Assert.That(floor.LoadTopAboveGroundMm, Is.EqualTo(3_200));
            Assert.That(floor.CentreOfGravityAboveGroundMm, Is.EqualTo(2_200));
            Assert.That(floor.ExceedsRoadHeight, Is.False);
        });
    }

    [Test]
    public void Load_above_four_metres_from_the_ground_is_flagged()
    {
        var floor = PlacementRules.ComputeFloorMetrics(new Dimensions3D(13_600, 2_480, 3_000),
            [Box(0, 0, 0, 1_200, 800, 2_900)], deckHeightMm: 1_200)!;

        Assert.That(floor.ExceedsRoadHeight, Is.True);
    }

    [Test]
    public void Unknown_deck_height_leaves_ground_heights_empty()
    {
        var floor = PlacementRules.ComputeFloorMetrics(StandardTrailer, [Box(0, 0, 0, 1_200, 800)])!;

        Assert.Multiple(() =>
        {
            Assert.That(floor.LoadTopMm, Is.EqualTo(1_000));
            Assert.That(floor.LoadTopAboveGroundMm, Is.Null);
            Assert.That(floor.ExceedsRoadHeight, Is.False);
        });
    }

    [Test]
    public void Vehicle_takes_the_preset_deck_height_unless_given()
    {
        var bay = new Dimensions3D(13_600, 2_450, 2_700);
        var preset = Rota.Domain.Entities.Vehicle.Create("Tır", "34 TST 02");
        preset.SetCargoBody(CargoBodyType.SemiTrailerMega, bay, 24_000);
        var manual = Rota.Domain.Entities.Vehicle.Create("Tır", "34 TST 03");
        manual.SetCargoBody(CargoBodyType.SemiTrailerMega, bay, 24_000, deckHeightMm: 1_050);

        Assert.Multiple(() =>
        {
            Assert.That(preset.DeckHeightMm, Is.EqualTo(CargoBodyPresets.Find(CargoBodyType.SemiTrailerMega)!.DeckHeightMm));
            Assert.That(manual.DeckHeightMm, Is.EqualTo(1_050));
            Assert.That(CargoBodyPresets.All.All(p => p.DeckHeightMm > 0), Is.True, "her şablonun taban yüksekliği var");
        });
    }
}
