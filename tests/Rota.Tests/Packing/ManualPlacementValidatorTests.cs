using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Packing;
using Rota.Application.Features.LoadPlans;
using Rota.Domain.Packing;

namespace Rota.Tests.Packing;

/// <summary>
/// Elle taşımanın tam plan doğrulaması. Kritik sözleşme: yalnız taşımanın YENİ ürettiği
/// ihlaller engeller — motorun artımlı doğrulamasından sızmış (ya da eski veriden gelen)
/// ihlaller alakasız taşımaları kilitlemez; taşınan parçanın kendisi ise her zaman vardığı
/// yerde geçerli olmalıdır.
/// </summary>
[TestFixture]
public sealed class ManualPlacementValidatorTests
{
    private static readonly Dimensions3D Bay = new(7_000, 2_400, 2_500);

    private static PlacedItem Placed(
        Guid id, int x, int y, int z, int l = 1_000, int w = 1_000, int h = 1_000,
        double weightKg = 100, int sequence = 0, StackingRule rule = StackingRule.Stackable,
        double? maxOnTop = null, int? deliverySequence = null,
        AllowedRotations rotations = AllowedRotations.RotateXY) =>
        new(id, $"parça-{sequence}", new Position3D(x, y, z), new Dimensions3D(l, w, h),
            weightKg, sequence, StackingRule: rule, MaxStackWeightOnTopKg: maxOnTop,
            DeliverySequence: deliverySequence, AllowedRotations: rotations);

    private static ManualPlacementValidator.Output Validate(
        IReadOnlyList<PlacedItem> current, Guid movedId, Position3D pos, Dimensions3D dims,
        int? doorW = null, int? doorH = null) =>
        ManualPlacementValidator.Validate(new(Bay, doorW, doorH, current, movedId, pos, dims));

    [Test]
    public void Yiginin_altindan_cekilen_kutu_ustundekini_desteksiz_birakirsa_engellenir()
    {
        var baseId = Guid.CreateVersion7();
        var topId = Guid.CreateVersion7();
        var current = new[]
        {
            Placed(baseId, 0, 0, 0),
            Placed(topId, 0, 0, 1_000, h: 500, sequence: 1),
        };

        var result = Validate(current, baseId, new Position3D(3_000, 0, 0), new Dimensions3D(1_000, 1_000, 1_000));

        Assert.That(result.Errors, Has.Some.Contains("desteksiz"));
    }

    [Test]
    public void Onceden_var_olan_ihlal_alakasiz_tasimayi_engellemez()
    {
        // F "havada" (desteksiz) — motor dışı/eski veriden gelmiş bozuk bir durum.
        var floatingId = Guid.CreateVersion7();
        var movedId = Guid.CreateVersion7();
        var current = new[]
        {
            Placed(floatingId, 0, 0, 500),
            Placed(movedId, 3_000, 0, 0, sequence: 1),
        };

        var result = Validate(current, movedId, new Position3D(5_000, 0, 0), new Dimensions3D(1_000, 1_000, 1_000));

        Assert.That(result.Errors, Is.Empty,
            "taşımadan önce de var olan ihlal, alakasız bir taşımayı kilitlememeli");
    }

    [Test]
    public void Tasinan_parca_vardigi_yerde_her_zaman_gecerli_olmali()
    {
        // Parça zaten havadaydı; başka bir havada konuma taşımak yine de reddedilir —
        // öncesi/sonrası kıyası yalnız DİĞER parçalar için geçerlidir.
        var floatingId = Guid.CreateVersion7();
        var current = new[] { Placed(floatingId, 0, 0, 500) };

        var result = Validate(current, floatingId, new Position3D(2_000, 0, 700), new Dimensions3D(1_000, 1_000, 1_000));

        Assert.That(result.Errors, Has.Some.Contains("havada"));
    }

    [Test]
    public void Lifo_uyarisi_yalniz_yeni_ihlalde_verilir()
    {
        var earlyId = Guid.CreateVersion7();
        var lateId = Guid.CreateVersion7();

        // Başlangıç LIFO uyumlu: erken teslim (1) kapıya yakın (X büyük), geç teslim (2) içeride.
        var current = new[]
        {
            Placed(earlyId, 4_000, 0, 0, deliverySequence: 1),
            Placed(lateId, 0, 0, 0, sequence: 1, deliverySequence: 2),
        };

        // Geç teslim parça kapı önüne taşınırsa uyarı üretilmeli.
        var broken = Validate(current, lateId, new Position3D(5_500, 0, 0), new Dimensions3D(1_000, 1_000, 1_000));
        Assert.That(broken.Warnings, Has.Some.Contains("LIFO"));
        Assert.That(broken.Errors, Is.Empty, "LIFO engellemez, yalnız uyarır");

        // Planda ihlal ZATEN varsa alakasız taşıma uyarı üretmemeli.
        var alreadyBroken = new[]
        {
            Placed(earlyId, 0, 0, 0, deliverySequence: 1),                    // erken teslim içeride
            Placed(lateId, 4_000, 0, 0, sequence: 1, deliverySequence: 2),    // geç teslim kapıda
            Placed(Guid.CreateVersion7(), 0, 1_200, 0, sequence: 2),
        };
        var unrelated = Validate(alreadyBroken, alreadyBroken[2].CargoItemId,
            new Position3D(2_000, 1_200, 0), new Dimensions3D(1_000, 1_000, 1_000));

        Assert.That(unrelated.Warnings, Has.None.Contains("LIFO"),
            "önceden var olan LIFO ihlali operatörün hamlesine mal edilmemeli");
    }

    [Test]
    public void Kapidan_gecmeyen_dondurme_engellenir_tasima_engellenmez()
    {
        var id = Guid.CreateVersion7();
        var current = new[] { Placed(id, 0, 0, 0, l: 1_000, w: 1_000, h: 1_400, rotations: AllowedRotations.All) };

        // 1000×1400 kesit 1200×1500 kapıdan geçer; yan yatınca kesit 1000×... swap(X,Z):
        // (1400,1000,1000) — kesit 1000×1000, geçer. swap(Y,Z): (1000,1400,1000) — kesit
        // 1400×1000: 1400 > 1200 (genişlik) ama döndürülmüş hâli 1000×1400 ≤ 1200×1500... geçer.
        // Geçmeyen örnek için dar kapı kullan: 900×1500.
        var rotated = Validate(current, id, new Position3D(0, 0, 0), new Dimensions3D(1_000, 1_400, 1_000),
            doorW: 900, doorH: 1_500);
        Assert.That(rotated.Errors, Has.Some.Contains("kapı"), "kesiti kapıya sığmayan döndürme engellenmeli");

        // Aynı kapıyla YÖN DEĞİŞTİRMEDEN taşıma serbesttir — parça kasaya zaten girmiş kabul edilir.
        var movedOnly = Validate(current, id, new Position3D(2_000, 0, 0), new Dimensions3D(1_000, 1_000, 1_400),
            doorW: 900, doorH: 1_500);
        Assert.That(movedOnly.Errors, Has.None.Contains("kapı"));
    }

    [Test]
    public void Yan_yatirma_izni_olmayan_parca_yan_yatirilamaz()
    {
        var id = Guid.CreateVersion7();
        var upright = new[] { Placed(id, 0, 0, 0, l: 1_200, w: 800, h: 1_000) };   // yalnız RotateXY

        var tilt = Validate(upright, id, new Position3D(0, 0, 0), new Dimensions3D(1_000, 800, 1_200));
        Assert.That(tilt.Errors, Has.Some.Contains("yan yatırılamaz"));

        var yaw = Validate(upright, id, new Position3D(0, 0, 0), new Dimensions3D(800, 1_200, 1_000));
        Assert.That(yaw.Errors, Is.Empty, "yatay çevirme (RotateXY) serbest olmalı");

        var free = new[] { Placed(id, 0, 0, 0, l: 1_200, w: 800, h: 1_000, rotations: AllowedRotations.All) };
        var tiltFree = Validate(free, id, new Position3D(0, 0, 0), new Dimensions3D(1_000, 800, 1_200));
        Assert.That(tiltFree.Errors, Is.Empty);
    }

    [Test]
    public void Yukleme_sirasiyla_celisen_istif_uyari_uretir()
    {
        // 0 numaralı parça (önce yüklenir) 1 numaralının (sonra yüklenir) üstüne taşınırsa
        // kâğıttaki sıra uygulanamaz: alttaki henüz yokken üstteki yüklenemez.
        var firstId = Guid.CreateVersion7();
        var secondId = Guid.CreateVersion7();
        var current = new[]
        {
            Placed(firstId, 0, 0, 0, sequence: 0),
            Placed(secondId, 3_000, 0, 0, sequence: 1),
        };

        var result = Validate(current, firstId, new Position3D(3_000, 0, 1_000), new Dimensions3D(1_000, 1_000, 1_000));

        Assert.That(result.Errors, Is.Empty);
        Assert.That(result.Warnings, Has.Some.Contains("Yükleme sırası"));
    }

    [Test]
    public void Uc_deger_tasmasi_kasaya_sigiyor_yanilsamasi_yaratamaz()
    {
        var id = Guid.CreateVersion7();
        var current = new[] { Placed(id, 0, 0, 0) };

        // int aralığının ucunda konum: toplam taşarsa eski kod negatife sarıp "sığıyor" derdi.
        var result = Validate(current, id, new Position3D(2_147_483_000, 0, 0), new Dimensions3D(1_000, 1_000, 1_000));

        Assert.That(result.Errors, Has.Some.Contains("kasa sınırları"));
    }
}
