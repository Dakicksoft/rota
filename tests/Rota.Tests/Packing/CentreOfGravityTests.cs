using Rota.Application.Common.Interfaces;
using Rota.Domain.Packing;
using Rota.Infrastructure.Packing;

namespace Rota.Tests.Packing;

/// <summary>
/// Ağırlık merkezi: yükün nereye yığıldığını gösterir. Yanal sapma devrilme riskini,
/// boyuna konum aks yükü dağılımını haber verir.
/// </summary>
[TestFixture]
public sealed class CentreOfGravityTests
{
    private readonly ExtremePointBinPackingEngine _engine = new();

    private static CargoBaySpec Bay(int l = 4_000, int w = 2_000, int h = 2_000) => new()
    {
        Bay = new Dimensions3D(l, w, h),
        MaxPayloadKg = 10_000,
    };

    private static CargoItemInput Item(string label, int l, int w, int h, double weightKg) => new()
    {
        Id = Guid.CreateVersion7(),
        Label = label,
        Dimensions = new Dimensions3D(l, w, h),
        WeightKg = weightKg,
        AllowedRotations = AllowedRotations.None,
    };

    private BinPackingResult Pack(CargoBaySpec bay, params CargoItemInput[] items) =>
        _engine.PackAsync(new BinPackingRequest(bay, items)).GetAwaiter().GetResult();

    [Test]
    public void Empty_plan_has_no_centre()
    {
        var result = Pack(Bay(), Item("Devasa", 9_000, 9_000, 9_000, 100));

        Assert.Multiple(() =>
        {
            Assert.That(result.PlacedItems, Is.Empty);
            Assert.That(result.CentreOfGravity, Is.Null, "Yerleşim yoksa merkez hesaplanmamalı.");
        });
    }

    [Test]
    public void Single_item_centre_is_its_own_centre()
    {
        // Kasa tabanına oturan 2×2×1 m kutu: merkezi (1000, 1000, 500).
        var result = Pack(Bay(), Item("Kutu", 2_000, 2_000, 1_000, 500));
        var centre = result.CentreOfGravity!;

        Assert.Multiple(() =>
        {
            Assert.That(centre.XMm, Is.EqualTo(1_000).Within(1));
            Assert.That(centre.YMm, Is.EqualTo(1_000).Within(1));
            Assert.That(centre.ZMm, Is.EqualTo(500).Within(1));
        });
    }

    [Test]
    public void Centre_is_weighted_not_geometric()
    {
        // Genişliğin iki yarısına eşit hacimde ama farklı ağırlıkta kutular: merkez ağıra kayar.
        var bay = Bay(l: 2_000, w: 2_000);

        var result = Pack(bay,
            Item("Ağır", 2_000, 1_000, 1_000, 900),
            Item("Hafif", 2_000, 1_000, 1_000, 100));

        var heavy = result.PlacedItems.First(p => p.Label == "Ağır");
        var heavyCentreY = heavy.Position.Y + heavy.OrientedDimensions.WidthMm / 2.0;
        var centre = result.CentreOfGravity!;

        // Geometrik orta 1000 mm; ağırlık merkezi ağır kutunun tarafına yakın olmalı.
        Assert.That(Math.Abs(centre.YMm - heavyCentreY), Is.LessThan(Math.Abs(centre.YMm - 1_000)),
            "Merkez ağır parçaya doğru kaymalı.");
    }

    [Test]
    public void Balanced_load_reports_low_lateral_offset()
    {
        // Kasa genişliğini tam dolduran kutu → merkez orta eksende.
        var result = Pack(Bay(), Item("Tam genişlik", 2_000, 2_000, 1_000, 500));

        Assert.That(result.CentreOfGravity!.LateralOffsetPercent, Is.LessThan(1),
            "Ortalanmış yükte yanal sapma ~sıfır olmalı.");
    }

    [Test]
    public void Load_stacked_on_one_side_reports_high_lateral_offset()
    {
        // Kasanın bir yarısına (elle) konmuş yük → merkez yana kayar. Motor böyle bir tek sırayı
        // artık ortalar; ölçüm, elle taşınmış planlar için de doğru olmalı.
        var spec = Bay();
        IReadOnlyList<PlacedItem> placed =
        [
            new(Guid.NewGuid(), "Yarım genişlik", new Position3D(0, 0, 0), new Dimensions3D(2_000, 1_000, 1_000), 500, 0),
        ];

        var centre = Rota.Application.Common.Packing.PlacementRules.ComputeCentreOfGravity(spec, placed, 500);

        Assert.That(centre!.LateralOffsetPercent, Is.GreaterThan(20),
            "Tek tarafa yığılan yük belirgin yanal sapma üretmeli.");
    }

    [Test]
    public void Engine_centres_a_half_width_load()
    {
        var result = Pack(Bay(), Item("Yarım genişlik", 2_000, 1_000, 1_000, 500));

        Assert.That(result.CentreOfGravity!.LateralOffsetPercent, Is.LessThan(1));
    }

    [Test]
    public void Longitudinal_position_reflects_where_the_load_sits()
    {
        // Kasanın yalnızca ilk çeyreğini dolduran yük → boyuna konum düşük (kabine yakın).
        var result = Pack(Bay(l: 8_000), Item("Ön yük", 2_000, 2_000, 1_000, 500));

        Assert.That(result.CentreOfGravity!.LongitudinalPositionPercent, Is.LessThan(30),
            "Kasanın önünde duran yük düşük yüzde vermeli.");
    }

    [Test]
    public void Centre_stays_inside_the_bay()
    {
        var bay = Bay();
        var result = Pack(bay,
            Item("A", 1_000, 1_000, 1_000, 200),
            Item("B", 1_000, 1_000, 1_000, 300),
            Item("C", 1_000, 1_000, 1_000, 150));

        var centre = result.CentreOfGravity!;

        Assert.Multiple(() =>
        {
            Assert.That(centre.XMm, Is.InRange(0, bay.Bay.LengthMm));
            Assert.That(centre.YMm, Is.InRange(0, bay.Bay.WidthMm));
            Assert.That(centre.ZMm, Is.InRange(0, bay.Bay.HeightMm));
            Assert.That(centre.LateralOffsetPercent, Is.InRange(0, 100));
            Assert.That(centre.LongitudinalPositionPercent, Is.InRange(0, 100));
        });
    }

    [Test]
    public void Zero_weight_load_reports_no_centre()
    {
        // Ağırlığı girilmemiş koliler — merkez tanımsızdır, uydurulmamalı.
        var result = Pack(Bay(), Item("Ağırlıksız", 1_000, 1_000, 1_000, 0));

        Assert.Multiple(() =>
        {
            Assert.That(result.PlacedItems, Has.Count.EqualTo(1));
            Assert.That(result.CentreOfGravity, Is.Null);
        });
    }
}
