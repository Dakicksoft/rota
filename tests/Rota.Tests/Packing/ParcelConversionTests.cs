using Rota.Application.Features.LoadPlans;

namespace Rota.Tests.Packing;

/// <summary>
/// Fleet-Ops kolisinin planlama girdisine dönüşümü. Koli ölçüleri serbest birimde girildiğinden
/// (cm/m/inç) milimetreye çevrim doğru olmazsa plan sessizce saçmalar — bu yüzden ayrıca test edilir.
/// </summary>
[TestFixture]
public sealed class ParcelConversionTests
{
    private static readonly Guid ParcelId = Guid.CreateVersion7();

    [Test]
    public void Centimetres_convert_to_millimetres()
    {
        var input = LoadPlanMapper.ToCargoInput(
            ParcelId, null, "Koli", null, 120, 80, 100, "cm", 250, "kg");

        Assert.That(input, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(input!.Dimensions.LengthMm, Is.EqualTo(1_200));
            Assert.That(input.Dimensions.WidthMm, Is.EqualTo(800));
            Assert.That(input.Dimensions.HeightMm, Is.EqualTo(1_000));
            Assert.That(input.WeightKg, Is.EqualTo(250));
        });
    }

    [Test]
    public void Missing_unit_is_treated_as_centimetres()
    {
        // Fleet-Ops kolilerinde birim çoğu zaman boş bırakılır; TR pratiğinde varsayılan cm'dir.
        var input = LoadPlanMapper.ToCargoInput(ParcelId, null, "Koli", null, 100, 50, 40, null, 10, null);

        Assert.That(input!.Dimensions.LengthMm, Is.EqualTo(1_000));
    }

    [Test]
    public void Metres_and_millimetres_are_supported()
    {
        var metres = LoadPlanMapper.ToCargoInput(ParcelId, null, "Palet", null, 1.2, 0.8, 1.0, "m", 250, "kg");
        var millimetres = LoadPlanMapper.ToCargoInput(ParcelId, null, "Palet", null, 1200, 800, 1000, "mm", 250, "kg");

        Assert.Multiple(() =>
        {
            Assert.That(metres!.Dimensions.LengthMm, Is.EqualTo(1_200));
            Assert.That(millimetres!.Dimensions.LengthMm, Is.EqualTo(1_200));
        });
    }

    [Test]
    public void Inches_convert_correctly()
    {
        var input = LoadPlanMapper.ToCargoInput(ParcelId, null, "Kutu", null, 10, 10, 10, "in", 5, "kg");

        // 10 inç = 254 mm
        Assert.That(input!.Dimensions.LengthMm, Is.EqualTo(254));
    }

    [Test]
    public void Weight_units_convert_to_kilograms()
    {
        var grams = LoadPlanMapper.ToCargoInput(ParcelId, null, "Küçük", null, 10, 10, 10, "cm", 500, "g");
        var tons = LoadPlanMapper.ToCargoInput(ParcelId, null, "Ağır", null, 100, 100, 100, "cm", 2, "ton");
        var pounds = LoadPlanMapper.ToCargoInput(ParcelId, null, "Kutu", null, 10, 10, 10, "cm", 10, "lb");

        Assert.Multiple(() =>
        {
            Assert.That(grams!.WeightKg, Is.EqualTo(0.5));
            Assert.That(tons!.WeightKg, Is.EqualTo(2_000));
            Assert.That(pounds!.WeightKg, Is.EqualTo(4.536).Within(0.001));
        });
    }

    [Test]
    public void Parcel_without_dimensions_is_skipped()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LoadPlanMapper.ToCargoInput(ParcelId, null, "Ölçüsüz", null, null, 80, 100, "cm", 10, "kg"),
                Is.Null, "Ölçüsü eksik koli plana alınmamalı.");
            Assert.That(LoadPlanMapper.ToCargoInput(ParcelId, null, "Sıfır", null, 0, 80, 100, "cm", 10, "kg"),
                Is.Null, "Sıfır ölçü geçersiz.");
        });
    }

    [Test]
    public void Parcel_and_order_references_are_preserved()
    {
        var orderId = Guid.CreateVersion7();
        var input = LoadPlanMapper.ToCargoInput(ParcelId, orderId, "Koli", "SKU-1", 100, 50, 40, "cm", 10, "kg");

        Assert.Multiple(() =>
        {
            Assert.That(input!.ParcelId, Is.EqualTo(ParcelId));
            Assert.That(input.OrderId, Is.EqualTo(orderId),
                "Sipariş bağı korunmalı — çok siparişli seferde renklendirme buna dayanıyor.");
            Assert.That(input.Sku, Is.EqualTo("SKU-1"));
        });
    }
}
