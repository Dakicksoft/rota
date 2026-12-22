using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Tests.Packing;

/// <summary>
/// Ekipman uyumluluğu ve soğuk zincir. Yanlış araç göndermek rampada yükleme yapamamak
/// ya da yükün bozulması demek — ikame kuralları burada sabitleniyor.
/// </summary>
[TestFixture]
public sealed class EquipmentTests
{
    // ── İkame kuralları ─────────────────────────────────────────────────────────

    [Test]
    public void Same_equipment_is_always_compatible()
    {
        Assert.That(
            EquipmentCompatibility.CanSubstitute(EquipmentType.Curtainsider, EquipmentType.Curtainsider),
            Is.True);
    }

    [Test]
    public void Reefer_can_carry_dry_box_loads()
    {
        // Frigo kasa zaten kapalıdır; soğutma kapatılıp kuru yük taşınabilir.
        Assert.That(
            EquipmentCompatibility.CanSubstitute(EquipmentType.DryBox, EquipmentType.Reefer),
            Is.True);
    }

    [Test]
    public void Dry_box_cannot_replace_a_reefer()
    {
        Assert.That(
            EquipmentCompatibility.CanSubstitute(EquipmentType.Reefer, EquipmentType.DryBox),
            Is.False);
    }

    [Test]
    public void Curtainsider_and_dry_box_are_not_interchangeable()
    {
        // Biri yandan, diğeri arkadan yüklenir; yanlış araç giderse rampada iş durur.
        Assert.Multiple(() =>
        {
            Assert.That(EquipmentCompatibility.CanSubstitute(
                EquipmentType.Curtainsider, EquipmentType.DryBox), Is.False);
            Assert.That(EquipmentCompatibility.CanSubstitute(
                EquipmentType.DryBox, EquipmentType.Curtainsider), Is.False);
        });
    }

    [Test]
    public void Flatbed_cannot_replace_lowbed()
    {
        Assert.That(
            EquipmentCompatibility.CanSubstitute(EquipmentType.Lowbed, EquipmentType.Flatbed),
            Is.False);
    }

    // ── Sıcaklık aralığı ────────────────────────────────────────────────────────

    [Test]
    public void Vehicle_range_must_cover_the_load_range()
    {
        Assert.Multiple(() =>
        {
            // Araç -25/+25 yapabiliyor, yük -18 istiyor → uyumlu.
            Assert.That(EquipmentCompatibility.CoversTemperature(-25m, 25m, -18m, -18m), Is.True);
            // Araç yalnızca 0/+8 yapabiliyor, yük -18 istiyor → uyumsuz.
            Assert.That(EquipmentCompatibility.CoversTemperature(0m, 8m, -18m, -18m), Is.False);
        });
    }

    [Test]
    public void Missing_vehicle_range_is_treated_as_compatible()
    {
        // Frigo ama aralık girilmemiş: eksik veriyle operasyonu durdurmak yerine uyarı verilir.
        Assert.That(EquipmentCompatibility.CoversTemperature(null, null, -18m, -18m), Is.True);
    }

    [Test]
    public void Regime_ranges_match_the_sector_standard()
    {
        Assert.Multiple(() =>
        {
            Assert.That(EquipmentCompatibility.RangeFor(TemperatureRegime.Chilled), Is.EqualTo((2m, 8m)));
            Assert.That(EquipmentCompatibility.RangeFor(TemperatureRegime.Frozen), Is.EqualTo((-25m, -18m)));
            Assert.That(EquipmentCompatibility.RangeFor(TemperatureRegime.Cool), Is.EqualTo((15m, 25m)));
        });
    }

    // ── Araç ────────────────────────────────────────────────────────────────────

    private static Vehicle NewVehicle() => Vehicle.Create("Test aracı", plateNumber: "34ABC123");

    [Test]
    public void Temperature_range_is_kept_only_for_reefers()
    {
        var vehicle = NewVehicle();
        vehicle.SetEquipment(EquipmentType.Reefer, -25m, 25m);

        Assert.Multiple(() =>
        {
            Assert.That(vehicle.IsRefrigerated, Is.True);
            Assert.That(vehicle.MinTemperatureC, Is.EqualTo(-25m));
        });

        // Frigo olmayan araçta aralık anlamsızdır ve yanlış eşleştirme üretir.
        vehicle.SetEquipment(EquipmentType.Curtainsider, -25m, 25m);

        Assert.Multiple(() =>
        {
            Assert.That(vehicle.IsRefrigerated, Is.False);
            Assert.That(vehicle.MinTemperatureC, Is.Null);
            Assert.That(vehicle.MaxTemperatureC, Is.Null);
        });
    }

    [Test]
    public void Inverted_vehicle_range_is_rejected()
    {
        var vehicle = NewVehicle();

        Assert.Throws<ArgumentException>(() => vehicle.SetEquipment(EquipmentType.Reefer, 10m, -10m));
    }

    // ── Yük gereksinimi ─────────────────────────────────────────────────────────

    private static Payload NewPayload() => Payload.Create();

    [Test]
    public void Ambient_regime_clears_the_temperature_range()
    {
        var payload = NewPayload();
        payload.SetRequirements(EquipmentType.Reefer, TemperatureRegime.Frozen, -20m, -18m);

        Assert.That(payload.RequiresTemperatureControl, Is.True);

        payload.SetRequirements(EquipmentType.Curtainsider);

        Assert.Multiple(() =>
        {
            Assert.That(payload.RequiresTemperatureControl, Is.False);
            Assert.That(payload.MinTemperatureC, Is.Null);
            Assert.That(payload.MaxTemperatureC, Is.Null);
        });
    }

    [Test]
    public void Effective_range_falls_back_to_the_regime_default()
    {
        var payload = NewPayload();
        payload.SetRequirements(null, TemperatureRegime.Chilled);

        Assert.That(payload.EffectiveTemperatureRange(), Is.EqualTo((2m, 8m)));
    }

    [Test]
    public void Explicit_range_narrows_the_regime_default()
    {
        var payload = NewPayload();
        // Rejim +2/+8 diyor ama bu yük +4/+6 istiyor.
        payload.SetRequirements(null, TemperatureRegime.Chilled, 4m, 6m);

        Assert.That(payload.EffectiveTemperatureRange(), Is.EqualTo((4m, 6m)));
    }

    [Test]
    public void Inverted_payload_range_is_rejected()
    {
        var payload = NewPayload();

        Assert.Throws<ArgumentException>(() =>
            payload.SetRequirements(null, TemperatureRegime.Frozen, 5m, -5m));
    }
}
