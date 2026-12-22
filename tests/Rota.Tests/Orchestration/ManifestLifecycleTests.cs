using Rota.Application.Features.Manifests;
using Rota.Domain.Entities;

namespace Rota.Tests.Orchestration;

/// <summary>
/// Sefer durum makinesi ve durak düzenleme kuralları. Korumalar olmadan tamamlanmış bir sefer
/// yeniden başlatılabiliyordu — bu da sürüş kaydını ve U-ETDS bildirimini ikinci kez tetiklerdi.
/// </summary>
[TestFixture]
public sealed class ManifestLifecycleTests
{
    private static Manifest Draft() => Manifest.Create(Guid.CreateVersion7(), Guid.CreateVersion7());

    // ── Sefer durum makinesi ────────────────────────────────────────────────

    [Test]
    public void Sefer_yasam_dongusu_taslak_yolda_tamamlandi()
    {
        var manifest = Draft();
        Assert.That(manifest.Status, Is.EqualTo("draft"));

        manifest.Start(DateTime.UtcNow);
        Assert.That(manifest.Status, Is.EqualTo("in_progress"));

        manifest.Complete(DateTime.UtcNow);
        Assert.That(manifest.Status, Is.EqualTo("completed"));
    }

    [Test]
    public void Tamamlanmis_sefer_yeniden_baslatilamaz()
    {
        var manifest = Draft();
        manifest.Start(DateTime.UtcNow);
        manifest.Complete(DateTime.UtcNow);

        Assert.Multiple(() =>
        {
            Assert.That(() => manifest.Start(DateTime.UtcNow), Throws.InvalidOperationException);
            Assert.That(() => manifest.Complete(DateTime.UtcNow), Throws.InvalidOperationException);
            Assert.That(() => manifest.Cancel(), Throws.InvalidOperationException);
        });
    }

    [Test]
    public void Taslak_sefer_tamamlanamaz_ama_iptal_edilebilir()
    {
        var draft = Draft();
        Assert.That(() => draft.Complete(DateTime.UtcNow), Throws.InvalidOperationException);

        draft.Cancel();
        Assert.That(draft.Status, Is.EqualTo("cancelled"));
        Assert.That(() => draft.Cancel(), Throws.InvalidOperationException, "iptal iki kez işlenemez");
    }

    [Test]
    public void Surucu_arac_yalniz_taslak_seferde_degistirilebilir()
    {
        var manifest = Draft();
        var newDriver = Guid.CreateVersion7();

        manifest.Reassign(newDriver, null);
        Assert.That(manifest.DriverId, Is.EqualTo(newDriver));

        manifest.Start(DateTime.UtcNow);
        Assert.That(() => manifest.Reassign(Guid.CreateVersion7(), null), Throws.InvalidOperationException);
    }

    // ── Durak geçişleri ─────────────────────────────────────────────────────

    [Test]
    public void Durak_gecisleri_korunur()
    {
        var stop = ManifestStop.Create(Guid.CreateVersion7(), 1);

        stop.MarkArrived(DateTime.UtcNow);
        Assert.That(stop.Status, Is.EqualTo("arrived"));

        // Varılmış durağa ikinci varış işlenemez; tamamlandıktan sonra da geçiş kapanır.
        Assert.That(() => stop.MarkArrived(DateTime.UtcNow), Throws.InvalidOperationException);

        stop.MarkCompleted();
        Assert.Multiple(() =>
        {
            Assert.That(stop.Status, Is.EqualTo("completed"));
            Assert.That(() => stop.MarkCompleted(), Throws.InvalidOperationException);
            Assert.That(() => stop.MarkSkipped(), Throws.InvalidOperationException);
        });
    }

    [Test]
    public void Bekleyen_durak_dogrudan_tamamlanabilir_veya_atlanabilir()
    {
        var completed = ManifestStop.Create(Guid.CreateVersion7(), 1);
        completed.MarkCompleted();
        Assert.That(completed.Status, Is.EqualTo("completed"));

        var skipped = ManifestStop.Create(Guid.CreateVersion7(), 2);
        skipped.MarkSkipped();
        Assert.That(skipped.Status, Is.EqualTo("skipped"));
    }

    // ── Rota bacak hesabı ───────────────────────────────────────────────────

    [Test]
    public void Yeniden_siralama_bacaklari_ve_toplami_gunceller()
    {
        var manifestId = Guid.CreateVersion7();
        var placeA = Guid.CreateVersion7();   // İstanbul civarı
        var placeB = Guid.CreateVersion7();   // ~78 km doğusu (İzmit yönü)

        var stops = new List<ManifestStop>
        {
            ManifestStop.Create(manifestId, 1, placeId: placeB),
            ManifestStop.Create(manifestId, 2, placeId: placeA),
        };

        var locations = new Dictionary<Guid, (double Lon, double Lat)>
        {
            [placeA] = (29.0, 41.0),
            [placeB] = (29.9, 40.8),
        };

        var (distance, duration) = ManifestRouting.RecalculateLegs(stops, locations, origin: (29.0, 41.0));

        Assert.Multiple(() =>
        {
            Assert.That(stops[0].Sequence, Is.EqualTo(1));
            Assert.That(stops[1].Sequence, Is.EqualTo(2));
            Assert.That(stops[0].DistanceFromPrevMeters, Is.GreaterThan(70_000).And.LessThan(90_000));
            Assert.That(stops[1].DistanceFromPrevMeters, Is.EqualTo(stops[0].DistanceFromPrevMeters).Within(1),
                "gidiş-dönüş aynı iki nokta arasında");
            Assert.That(distance, Is.GreaterThan(140_000).And.LessThan(180_000));
            Assert.That(duration, Is.EqualTo(distance / ManifestRouting.AverageSpeedMps).Within(2),
                "süre 40 km/h varsayımından türetilir");
        });
    }

    [Test]
    public void Ugranmis_duragin_kayitli_bacagi_yeniden_yazilmaz()
    {
        // Yoldaki sefere sipariş eklendiğinde rota yeniden hesaplanıyor. Uğranmış durak
        // yürütme kaydıdır: sürücünün fiilen gittiği mesafe, sonradan yapılan bir plan
        // değişikliğiyle değiştirilemez — ama toplamda sayılmaya devam etmeli.
        var manifestId = Guid.CreateVersion7();
        var visitedPlace = Guid.CreateVersion7();
        var pendingPlace = Guid.CreateVersion7();

        var visited = ManifestStop.Create(manifestId, 1, placeId: visitedPlace, distanceFromPrevMeters: 12_345);
        visited.MarkCompleted();

        var stops = new List<ManifestStop>
        {
            visited,
            ManifestStop.Create(manifestId, 2, placeId: pendingPlace),
        };

        var locations = new Dictionary<Guid, (double Lon, double Lat)>
        {
            [visitedPlace] = (29.0, 41.0),
            [pendingPlace] = (29.1, 41.0),
        };

        var (distance, _) = ManifestRouting.RecalculateLegs(stops, locations, origin: (28.0, 41.0));

        Assert.Multiple(() =>
        {
            Assert.That(stops[0].DistanceFromPrevMeters, Is.EqualTo(12_345),
                "uğranmış durağın kaydı korunmalı");
            Assert.That(stops[1].DistanceFromPrevMeters, Is.GreaterThan(0),
                "bekleyen durak yeniden hesaplanmalı");
            Assert.That(distance, Is.EqualTo(12_345 + stops[1].DistanceFromPrevMeters!.Value).Within(1),
                "toplam, geçmiş bacak ile yeni bacağın toplamı olmalı");
        });
    }

    [Test]
    public void Konumu_bilinmeyen_duragin_bacagi_bos_kalir_zincir_kopmusken_devam_eder()
    {
        var manifestId = Guid.CreateVersion7();
        var known = Guid.CreateVersion7();
        var unknown = Guid.CreateVersion7();

        var stops = new List<ManifestStop>
        {
            ManifestStop.Create(manifestId, 1, placeId: unknown),
            ManifestStop.Create(manifestId, 2, placeId: known),
        };

        var locations = new Dictionary<Guid, (double Lon, double Lat)> { [known] = (29.1, 41.0) };

        ManifestRouting.RecalculateLegs(stops, locations, origin: (29.0, 41.0));

        Assert.Multiple(() =>
        {
            Assert.That(stops[0].DistanceFromPrevMeters, Is.Null, "konumsuz durağa bacak yazılmaz");
            Assert.That(stops[1].DistanceFromPrevMeters, Is.GreaterThan(0),
                "zincir bilinen son konumdan (origin) sürer");
        });
    }
}
