using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

/// <summary>Yanal ortalama ve devrilme riski.</summary>
[TestFixture]
public sealed class StabilityRuleTests
{
    private static readonly Dimensions3D Bay = new(6_000, 2_400, 2_600);

    private static PlacedItem At(int x, int y, int z, int l, int w, int h, int? stop = null) =>
        new(Guid.NewGuid(), "parça", new Position3D(x, y, z), new Dimensions3D(l, w, h), 100, 0,
            DeliverySequence: stop);

    [Test]
    public void Single_row_is_moved_to_the_middle_of_the_bay()
    {
        // Sol duvara dayalı tek palet sırası ve üstündeki palet.
        IReadOnlyList<PlacedItem> placed = [At(0, 0, 0, 1_200, 800, 1_000), At(0, 0, 1_000, 1_200, 800, 1_000)];

        var centred = PlacementRules.CenterSlicesLaterally(Bay, placed);

        Assert.Multiple(() =>
        {
            Assert.That(centred.Select(p => p.Position.Y), Is.All.EqualTo(800), "(2400 − 800) / 2");
            Assert.That(centred.Select(p => p.Position.Z), Is.EqualTo(new[] { 0, 1_000 }), "yığın birlikte kayar");
        });
    }

    [Test]
    public void Full_width_slice_is_left_where_it_is()
    {
        IReadOnlyList<PlacedItem> placed = [At(0, 0, 0, 1_200, 800, 1_000), At(0, 800, 0, 1_200, 800, 1_000), At(0, 1_600, 0, 1_200, 800, 1_000)];

        Assert.That(PlacementRules.CenterSlicesLaterally(Bay, placed).Select(p => p.Position.Y),
            Is.EqualTo(new[] { 0, 800, 1_600 }));
    }

    [Test]
    public void Centering_never_blocks_an_earlier_delivery()
    {
        // Derindeki ilk durak yükü sol şeritte, kapıdaki sonraki durak yükü sağ şeritte: sıra
        // yalnız şeritler ayrı olduğu için geçerli. Kapıdaki dilimi ortalamak ilk durağın önünü keser.
        IReadOnlyList<PlacedItem> placed =
        [
            At(0, 0, 0, 1_200, 1_000, 1_000, stop: 1),
            At(1_200, 1_400, 0, 1_200, 1_000, 1_000, stop: 2),
        ];

        var centred = PlacementRules.CenterSlicesLaterally(Bay, placed);

        Assert.That(PlacementRules.CountBlockedDeliveries(centred), Is.Zero);
    }

    [Test]
    public void Free_standing_slender_item_is_a_tip_risk()
    {
        // 400×400 tabanlı, 1500 yüksek: kasanın ortasında, iki yanı boş.
        IReadOnlyList<PlacedItem> placed = [At(2_000, 1_000, 0, 400, 400, 1_500)];

        Assert.That(PlacementRules.CountTipRisks(Bay, placed), Is.EqualTo(1));
    }

    [Test]
    public void Slender_item_against_a_wall_or_a_tall_neighbour_is_braced()
    {
        IReadOnlyList<PlacedItem> againstWall = [At(2_000, 0, 0, 1_000, 400, 1_500)];
        IReadOnlyList<PlacedItem> besideNeighbour =
        [
            At(2_000, 1_000, 0, 1_000, 400, 1_500),
            At(2_000, 1_400, 0, 1_000, 800, 1_200),
        ];

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.CountTipRisks(Bay, againstWall), Is.Zero);
            Assert.That(PlacementRules.CountTipRisks(Bay, besideNeighbour), Is.Zero);
        });
    }

    [Test]
    public void Squat_item_is_never_a_tip_risk() =>
        Assert.That(PlacementRules.CountTipRisks(Bay, [At(2_000, 1_000, 0, 1_200, 800, 1_000)]), Is.Zero);

    [Test]
    public async Task Benchmark_load_stays_close_to_the_centre_line()
    {
        var spec = BenchmarkScenarioTests.HighCube40;
        var result = await new ExtremePointBinPackingEngine()
            .PackAsync(new BinPackingRequest(spec, BenchmarkScenarioTests.Build(withStops: true)));

        // Yanal sapma kasa yarı genişliğine göre yüzde; %5 ≈ 6 cm.
        Assert.That(result.CentreOfGravity!.LateralOffsetPercent, Is.LessThan(5));
    }
}
