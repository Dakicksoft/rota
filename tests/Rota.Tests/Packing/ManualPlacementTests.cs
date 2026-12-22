using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Domain.Entities;
using Rota.Domain.Packing;

namespace Rota.Tests.Packing;

/// <summary>
/// Elle taşıma/döndürme doğrulamasının dayandığı ortak kurallar (<see cref="PlacementRules"/>)
/// ve <see cref="LoadPlanItem.Reposition"/> sözleşmesi. Otomatik motor da aynı kuralları
/// kullandığı için buradaki davranışlar iki akış için birden geçerlidir.
/// </summary>
[TestFixture]
public sealed class ManualPlacementTests
{
    private static readonly Dimensions3D Bay = new(3_000, 2_000, 2_000);

    private static CargoBaySpec Spec(int? maxFront = null, int? maxRear = null) => new()
    {
        Bay = Bay,
        MaxPayloadKg = 1_000,
        MaxFrontAxleLoadKg = maxFront,
        MaxRearAxleLoadKg = maxRear,
    };

    private static PlacedItem Placed(
        int x, int y, int z, int l = 1_000, int w = 1_000, int h = 1_000, double weightKg = 100,
        StackingRule rule = StackingRule.Stackable, double? maxOnTop = null, int? deliverySequence = null) =>
        new(Guid.CreateVersion7(), "parça", new Position3D(x, y, z), new Dimensions3D(l, w, h),
            weightKg, 0, StackingRule: rule, MaxStackWeightOnTopKg: maxOnTop,
            DeliverySequence: deliverySequence);

    // ── Kasa sınırı ve çakışma ──────────────────────────────────────────────

    [Test]
    public void Kasadan_tasan_konum_reddedilir()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.FitsWithinBay(
                new Position3D(2_500, 0, 0), new Dimensions3D(1_000, 1_000, 1_000), Bay), Is.False);
            Assert.That(PlacementRules.FitsWithinBay(
                new Position3D(-10, 0, 0), new Dimensions3D(1_000, 1_000, 1_000), Bay), Is.False);
            Assert.That(PlacementRules.FitsWithinBay(
                new Position3D(2_000, 1_000, 1_000), new Dimensions3D(1_000, 1_000, 1_000), Bay), Is.True);
        });
    }

    [Test]
    public void Cakisan_konum_reddedilir_bitisik_kabul_edilir()
    {
        var placed = new[] { Placed(0, 0, 0) };

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.Overlaps(
                new Position3D(500, 500, 0), new Dimensions3D(1_000, 1_000, 1_000), placed), Is.True);
            // Kenar kenara temas çakışma değildir — tam sayı mm bunun için var.
            Assert.That(PlacementRules.Overlaps(
                new Position3D(1_000, 0, 0), new Dimensions3D(1_000, 1_000, 1_000), placed), Is.False);
        });
    }

    // ── Destek ──────────────────────────────────────────────────────────────

    [Test]
    public void Havada_kalan_parca_desteksizdir()
    {
        Assert.That(PlacementRules.HasSupport(
            new Position3D(0, 0, 500), new Dimensions3D(1_000, 1_000, 1_000), []), Is.False);
    }

    [Test]
    public void Alt_yuzeye_tam_oturan_parca_desteklidir()
    {
        var placed = new[] { Placed(0, 0, 0) };

        Assert.That(PlacementRules.HasSupport(
            new Position3D(0, 0, 1_000), new Dimensions3D(1_000, 1_000, 500), placed), Is.True);
    }

    [Test]
    public void Yuzde_doksandan_az_tasinan_taban_reddedilir()
    {
        // Altta 1 m'lik kutu; üstteki kutu 500 mm dışarı taşarsa taban desteği %50'ye düşer.
        var placed = new[] { Placed(0, 0, 0) };

        Assert.That(PlacementRules.HasSupport(
            new Position3D(500, 0, 1_000), new Dimensions3D(1_000, 1_000, 500), placed), Is.False);
    }

    // ── İstifleme kuralları ─────────────────────────────────────────────────

    [Test]
    public void Ustune_konamaz_kutunun_ustune_tasima_reddedilir()
    {
        var placed = new[] { Placed(0, 0, 0, rule: StackingRule.NotStackable) };

        Assert.That(PlacementRules.RespectsStackingRules(
            new Position3D(0, 0, 1_000), new Dimensions3D(1_000, 1_000, 500), 50, placed), Is.False);
    }

    [Test]
    public void Kirilabilir_kutunun_ustune_agir_yuk_reddedilir_hafif_kabul_edilir()
    {
        var placed = new[] { Placed(0, 0, 0, rule: StackingRule.FragileTopOnly, maxOnTop: 20) };
        var pos = new Position3D(0, 0, 1_000);
        var dim = new Dimensions3D(1_000, 1_000, 500);

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.RespectsStackingRules(pos, dim, 50, placed), Is.False);
            Assert.That(PlacementRules.RespectsStackingRules(pos, dim, 10, placed), Is.True);
        });
    }

    [Test]
    public void En_ustte_olmali_kutunun_uzerine_hicbir_katmandan_yuk_konamaz()
    {
        // MustBeOnTop taraması yalnız doğrudan üst katmanı değil tüm yığını kapsar:
        // araya boşluk bırakıp daha yükseğe konan parça da reddedilir.
        var placed = new[] { Placed(0, 0, 0, rule: StackingRule.MustBeOnTop) };

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.RespectsStackingRules(
                new Position3D(0, 0, 1_000), new Dimensions3D(1_000, 1_000, 500), 50, placed), Is.False);
            Assert.That(PlacementRules.RespectsStackingRules(
                new Position3D(0, 0, 1_500), new Dimensions3D(1_000, 1_000, 500), 50, placed), Is.False);
            // Plan görünümünde çakışmayan parça serbesttir.
            Assert.That(PlacementRules.RespectsStackingRules(
                new Position3D(1_500, 0, 0), new Dimensions3D(1_000, 1_000, 500), 50, placed), Is.True);
        });
    }

    [Test]
    public void Ustune_konamaz_parca_mevcut_bir_sarkintinin_altina_sokulamaz()
    {
        // Sarkan kutunun tabanı 1000'de: altına sokulan 1000 yüksekliğindeki parçanın tepesi
        // tam tabana denk gelir — parçanın KENDİ kuralı (NotStackable) bunu reddetmeli.
        var overhang = new[] { Placed(0, 0, 1_000, h: 500) };

        Assert.Multiple(() =>
        {
            Assert.That(PlacementRules.RespectsStackingRulesAsBase(
                new Position3D(0, 0, 0), new Dimensions3D(1_000, 1_000, 1_000),
                StackingRule.NotStackable, null, overhang), Is.False);
            Assert.That(PlacementRules.RespectsStackingRulesAsBase(
                new Position3D(0, 0, 0), new Dimensions3D(1_000, 1_000, 1_000),
                StackingRule.FragileTopOnly, 20, overhang), Is.False, "üstteki 100 kg > 20 kg sınırı");
            Assert.That(PlacementRules.RespectsStackingRulesAsBase(
                new Position3D(0, 0, 0), new Dimensions3D(1_000, 1_000, 1_000),
                StackingRule.Stackable, null, overhang), Is.True);
        });
    }

    // ── LIFO (teslim sırası) ────────────────────────────────────────────────

    [Test]
    public void Gec_teslim_edilecek_parca_ayni_seritte_onune_gecerse_lifo_bozulur()
    {
        // 1 numara ilk teslim: kapı ile arasında (aynı şeritte) sonraki durağın yükü olamaz.
        var placed = new[] { Placed(1_500, 0, 0, deliverySequence: 1) };

        Assert.Multiple(() =>
        {
            // Aynı şeritte, kapı tarafında → 1 numarayı engeller.
            Assert.That(PlacementRules.RespectsDeliveryOrder(
                new Position3D(2_500, 0, 0), new Dimensions3D(1_000, 1_000, 1_000), 2, placed), Is.False);
            // Komşu şeritte kapı tarafında → engel değil, 1 numara kendi şeridinden çıkar.
            Assert.That(PlacementRules.RespectsDeliveryOrder(
                new Position3D(2_000, 1_000, 0), new Dimensions3D(1_000, 1_000, 1_000), 2, placed), Is.True);
            // Daha içeride → serbest.
            Assert.That(PlacementRules.RespectsDeliveryOrder(
                new Position3D(0, 0, 0), new Dimensions3D(1_000, 1_000, 1_000), 2, placed), Is.True);
        });
    }

    // ── İstatistiklerin yeniden hesabı ──────────────────────────────────────

    [Test]
    public void Tasima_sonrasi_agirlik_merkezi_ve_aks_dagilimi_kayar()
    {
        // Tek kutu kapı tarafına (X sonuna) taşındığında arka aks yükü artmalı.
        var atFront = new[] { Placed(0, 500, 0, weightKg: 400) };
        var atRear = new[] { Placed(2_000, 500, 0, weightKg: 400) };

        var (frontBefore, rearBefore, _) = PlacementRules.ComputeAxleBalance(Spec(), atFront);
        var (frontAfter, rearAfter, _) = PlacementRules.ComputeAxleBalance(Spec(), atRear);

        Assert.Multiple(() =>
        {
            Assert.That(frontAfter, Is.LessThan(frontBefore));
            Assert.That(rearAfter, Is.GreaterThan(rearBefore));
        });

        var centre = PlacementRules.ComputeCentreOfGravity(Spec(), atRear, 400);
        Assert.That(centre, Is.Not.Null);
        Assert.That(centre!.XMm, Is.EqualTo(2_500).Within(0.1));
    }

    [Test]
    public void Aks_siniri_asilirsa_denge_gecersiz_olur()
    {
        var rearHeavy = new[] { Placed(2_000, 500, 0, weightKg: 900) };

        var (_, _, valid) = PlacementRules.ComputeAxleBalance(Spec(maxRear: 500), rearHeavy);

        Assert.That(valid, Is.False);
    }

    // ── Reposition sözleşmesi ───────────────────────────────────────────────

    [Test]
    public void Reposition_dondurmeyi_kabul_eder_olcu_degisikligini_reddeder()
    {
        var item = LoadPlanItem.Create(
            Guid.CreateVersion7(), "koli", new Position3D(0, 0, 0),
            new Dimensions3D(1_200, 800, 1_000), 50, 0);

        // 90° yan yatırma: uzunluk ↔ yükseklik takası bir permütasyondur.
        item.Reposition(new Position3D(100, 200, 0), new Dimensions3D(1_000, 800, 1_200));

        Assert.Multiple(() =>
        {
            Assert.That(item.Position, Is.EqualTo(new Position3D(100, 200, 0)));
            Assert.That(item.Dimensions, Is.EqualTo(new Dimensions3D(1_000, 800, 1_200)));
        });

        Assert.Multiple(() =>
        {
            // Permütasyon olmayan ölçü = kutuyu büyütme girişimi.
            Assert.That(() => item.Reposition(new Position3D(0, 0, 0), new Dimensions3D(2_000, 800, 1_200)),
                Throws.ArgumentException);
            Assert.That(() => item.Reposition(new Position3D(-1, 0, 0), item.Dimensions),
                Throws.ArgumentException);
        });
    }
}
