using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Infrastructure.Telematics;

namespace Rota.Tests.Telematics;

/// <summary>
/// Telematik alım kanalı.
///
/// <para>Konum ve harita altyapısı hazırdı ama besleyecek kaynak yoktu. Türkiye'de
/// filolarda araç takip cihazı fiilen standart; cihazın veri bırakabileceği bir uç
/// olmadan altyapı boş çalışıyordu.</para>
/// </summary>
[TestFixture]
public sealed class TelematicsIngestTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => TelematicsIngestTests.Now;
    }

    private sealed class StubUser : ICurrentUserAccessor
    {
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Guid? UserId { get; } = Guid.Parse("11111111-1111-1111-1111-111111111111");
        public Guid? CompanyId { get; } = Guid.Parse("22222222-2222-2222-2222-222222222222");
    }

    /// <summary>
    /// Yayınlanan olayları biriktirir. Telematik konumu eskiden yalnızca veritabanına yazılıyordu;
    /// canlı harita araç katmanı bu yayına dayanıyor ve yayın sessizce düşerse harita, alım
    /// çalışıyor olsa bile boş kalır.
    /// </summary>
    private sealed class RecordingRealtime : IRealtimeNotifier
    {
        public List<VehicleLocationEvent> VehicleLocations { get; } = [];

        public Task VehicleLocationChangedAsync(
            Guid companyId, VehicleLocationEvent notification, CancellationToken cancellationToken = default)
        {
            VehicleLocations.Add(notification);
            return Task.CompletedTask;
        }

        public Task DriverLocationChangedAsync(
            Guid companyId, DriverLocationEvent notification, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task OrderActivityChangedAsync(
            Guid companyId, OrderActivityEvent notification, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task OrderAssignedAsync(
            Guid companyId, OrderActivityEvent notification, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task ChatMessageReceivedAsync(
            Guid companyId, ChatMessageEvent notification, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private TestApplicationDbContext _db = null!;
    private TelematicsService _service = null!;
    private RecordingRealtime _realtime = null!;

    [SetUp]
    public void SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _realtime = new RecordingRealtime();
        _service = new TelematicsService(_db, new StubUser(), new FixedClock(), _realtime);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private async Task<Vehicle> VehicleAsync(string plate = "34ABC123")
    {
        var vehicle = Vehicle.Create(plate, plateNumber: plate);
        _db.Vehicles.Add(vehicle);
        await _db.SaveChangesAsync();
        return vehicle;
    }

    // ── Konum ────────────────────────────────────────────────────────────────

    [Test]
    public async Task Konum_noktasi_kaydedilir()
    {
        var vehicle = await VehicleAsync();

        var result = await _service.IngestPositionsAsync(
            [new PositionPoint("34ABC123", 41.0, 29.0, Now)]);

        Assert.Multiple(async () =>
        {
            Assert.That(result.Accepted, Is.EqualTo(1));
            Assert.That(await _db.Positions.CountAsync(), Is.EqualTo(1));
            Assert.That((await _db.Vehicles.SingleAsync(v => v.Id == vehicle.Id)).LocationUpdatedAt,
                Is.EqualTo(Now));
        });
    }

    [Test]
    public async Task Plaka_bicimi_normallestirilerek_eslesir()
    {
        // Cihaz "34 ABC 123" de gönderebilir "34abc123" de.
        await VehicleAsync("34ABC123");

        var result = await _service.IngestPositionsAsync(
            [new PositionPoint("34 abc 123", 41.0, 29.0, Now)]);

        Assert.That(result.Accepted, Is.EqualTo(1));
    }

    [Test]
    public async Task Bilinmeyen_plaka_turu_durdurmaz()
    {
        // Kapsama dışından dönen aracın yüz noktasını bir bozuk kayıt yüzünden düşürmek
        // iz kaybı demektir.
        await VehicleAsync("34ABC123");

        var result = await _service.IngestPositionsAsync(
        [
            new PositionPoint("34ABC123", 41.0, 29.0, Now),
            new PositionPoint("06XYZ999", 41.1, 29.1, Now),
            new PositionPoint("34ABC123", 41.2, 29.2, Now.AddMinutes(1)),
        ]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Accepted, Is.EqualTo(2));
            Assert.That(result.Rejected, Is.EqualTo(1));
            Assert.That(result.Errors, Has.Some.Contains("06XYZ999"));
        });
    }

    [Test]
    public async Task Aralik_disi_koordinat_reddedilir()
    {
        await VehicleAsync();

        var result = await _service.IngestPositionsAsync(
            [new PositionPoint("34ABC123", 200.0, 29.0, Now)]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Accepted, Is.Zero);
            Assert.That(result.Errors, Has.Some.Contains("koordinat"));
        });
    }

    [Test]
    public async Task Gecikmeli_gelen_eski_nokta_canli_konumu_geri_cekmez()
    {
        // Cihaz biriktirdiği noktaları topluca gönderiyor; sıra karışabilir.
        var vehicle = await VehicleAsync();

        await _service.IngestPositionsAsync([new PositionPoint("34ABC123", 41.0, 29.0, Now)]);
        await _service.IngestPositionsAsync(
            [new PositionPoint("34ABC123", 40.0, 28.0, Now.AddHours(-2))]);

        Assert.Multiple(async () =>
        {
            Assert.That((await _db.Vehicles.SingleAsync(v => v.Id == vehicle.Id)).LocationUpdatedAt,
                Is.EqualTo(Now), "araç kartındaki son konum ileri gitmeli");
            Assert.That(await _db.Positions.CountAsync(), Is.EqualTo(2),
                "eski nokta yine de ize yazılmalı");
        });
    }

    [Test]
    public async Task Konum_alimi_canli_harita_olayi_yayinlar()
    {
        var vehicle = await VehicleAsync();

        await _service.IngestPositionsAsync([new PositionPoint("34ABC123", 41.0, 29.0, Now)]);

        Assert.That(_realtime.VehicleLocations, Has.Count.EqualTo(1));

        var evt = _realtime.VehicleLocations[0];

        Assert.Multiple(() =>
        {
            Assert.That(evt.VehicleId, Is.EqualTo(vehicle.Id));
            Assert.That(evt.Latitude, Is.EqualTo(41.0));
            Assert.That(evt.Longitude, Is.EqualTo(29.0));
            Assert.That(evt.PlateNumber, Is.EqualTo("34ABC123"));
            // Cihazın damgası taşınmalı; sunucunun aldığı an değil. Yoksa bir saat önce
            // kaydedilmiş bir nokta haritada taze görünürdü.
            Assert.That(evt.At, Is.EqualTo(Now));
        });
    }

    [Test]
    public async Task Ayni_arac_icin_toplu_veride_tek_olay_yayinlanir()
    {
        // Bin noktalık bir yığın bin olay üretseydi, haritanın gördüğü tek şey yine son
        // konum olurdu; aradaki 999 yayın boşuna gidip istemciyi meşgul ederdi.
        await VehicleAsync();

        await _service.IngestPositionsAsync([
            new PositionPoint("34ABC123", 41.0, 29.0, Now.AddMinutes(-2)),
            new PositionPoint("34ABC123", 41.1, 29.1, Now.AddMinutes(-1)),
            new PositionPoint("34ABC123", 41.2, 29.2, Now),
        ]);

        Assert.That(_realtime.VehicleLocations, Has.Count.EqualTo(1));
        Assert.That(_realtime.VehicleLocations[0].Latitude, Is.EqualTo(41.2), "son konum yayınlanmalı");
    }

    [Test]
    public async Task Canli_konumu_ilerletmeyen_nokta_yayin_uretmez()
    {
        await VehicleAsync();

        await _service.IngestPositionsAsync([new PositionPoint("34ABC123", 41.0, 29.0, Now)]);
        _realtime.VehicleLocations.Clear();

        // Gecikmeli gelen eski nokta ize yazılıyor ama araç kartını geri çekmiyor; yayınlamak
        // haritayı geriye sıçratırdı.
        await _service.IngestPositionsAsync(
            [new PositionPoint("34ABC123", 40.0, 28.0, Now.AddHours(-2))]);

        Assert.That(_realtime.VehicleLocations, Is.Empty);
    }

    [Test]
    public async Task Bos_toplu_istek_hata_uretmez()
    {
        Assert.That((await _service.IngestPositionsAsync([])).Accepted, Is.Zero);
    }

    [Test]
    public async Task Cok_buyuk_toplu_istek_reddedilir()
    {
        await VehicleAsync();

        var points = Enumerable.Range(0, 1_001)
            .Select(i => new PositionPoint("34ABC123", 41.0, 29.0, Now.AddSeconds(i)))
            .ToList();

        var result = await _service.IngestPositionsAsync(points);

        Assert.Multiple(() =>
        {
            Assert.That(result.Accepted, Is.Zero);
            Assert.That(result.Errors, Has.Some.Contains("en fazla"));
        });
    }

    // ── Sıcaklık ─────────────────────────────────────────────────────────────

    [Test]
    public async Task Sicaklik_olcumu_kaydedilir()
    {
        await VehicleAsync();

        var result = await _service.IngestTemperaturesAsync(
            [new TemperaturePoint("34ABC123", -18.5m, Now)]);

        var reading = await _db.TemperatureReadings.SingleAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.Accepted, Is.EqualTo(1));
            Assert.That(reading.TemperatureDeciC, Is.EqualTo(-185));
            Assert.That(reading.Celsius, Is.EqualTo(-18.5m));
            Assert.That(reading.Source, Is.EqualTo("telematics"));
        });
    }

    [Test]
    public async Task Ondalik_derece_kayipsiz_saklanir()
    {
        await VehicleAsync();

        foreach (var celsius in new[] { -18.5m, 0m, 4.2m, -0.3m, 25.7m })
        {
            Assert.That(TemperatureReading.ToDeci(celsius) / 10m, Is.EqualTo(celsius));
        }
    }

    [Test]
    public async Task Sinirsiz_olcum_aralik_disi_sayilmaz()
    {
        // Sefere bağlı olmayan ölçümde sınır yok; "ihlal" demek yanıltıcı olurdu.
        await VehicleAsync();

        await _service.IngestTemperaturesAsync([new TemperaturePoint("34ABC123", 25m, Now)]);

        Assert.That((await _db.TemperatureReadings.SingleAsync()).IsOutOfRange, Is.False);
    }

    [Test]
    public async Task Bilinmeyen_plakali_olcum_reddedilir()
    {
        var result = await _service.IngestTemperaturesAsync(
            [new TemperaturePoint("06XYZ999", -18m, Now)]);

        Assert.Multiple(() =>
        {
            Assert.That(result.Accepted, Is.Zero);
            Assert.That(result.Rejected, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Sefer_sicaklik_kaydi_zaman_sirasiyla_doner()
    {
        var vehicle = await VehicleAsync();

        var manifest = Manifest.Create(null, vehicle.Id);
        _db.Manifests.Add(manifest);
        await _db.SaveChangesAsync();

        _db.TemperatureReadings.AddRange(
            TemperatureReading.Create(vehicle.Id, -180, Now.AddMinutes(10), manifest.Id),
            TemperatureReading.Create(vehicle.Id, -185, Now, manifest.Id));

        await _db.SaveChangesAsync();

        var readings = await _service.ManifestReadingsAsync(manifest.Id);

        Assert.Multiple(() =>
        {
            Assert.That(readings, Has.Count.EqualTo(2));
            Assert.That(readings[0].RecordedAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public void Sinir_disi_olcum_isaretlenir()
    {
        // Sınırlar ölçüm anında kayda yazılıyor: sonradan değişen sınır geçmiş ölçümleri
        // yeniden yorumlamamalı.
        var warm = TemperatureReading.Create(
            Guid.CreateVersion7(), -100, Now, minAllowedDeciC: -220, maxAllowedDeciC: -180);

        var ok = TemperatureReading.Create(
            Guid.CreateVersion7(), -190, Now, minAllowedDeciC: -220, maxAllowedDeciC: -180);

        Assert.Multiple(() =>
        {
            Assert.That(warm.IsOutOfRange, Is.True, "−10 °C, −18 °C sınırının üstünde");
            Assert.That(ok.IsOutOfRange, Is.False);
        });
    }
}

/// <summary>
/// Km ve süre bazlı bakım planı.
///
/// <para>Bakım tekil iş emri düzeyindeydi; "30.000 km'de yağ bakımı" tetiği yoktu.
/// Periyodik bakımı takvimde tutmak atlanan bakım demektir.</para>
/// </summary>
[TestFixture]
public sealed class MaintenancePlanTests
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    [Test]
    public void Km_ve_sure_birlikte_calisir_once_dolan_belirler()
    {
        // Az çalışan araçta süre, çok çalışanda kilometre öne geçer; yalnızca birine
        // bakmak filonun yarısını ihmal etmek olurdu.
        var plan = MaintenancePlan.Create(
            Guid.CreateVersion7(), "Yağ ve filtre", intervalKm: 30_000, intervalDays: 365,
            lastServiceKm: 100_000, lastServiceOn: Today.AddDays(-370));

        Assert.That(plan.Evaluate(105_000, Today), Is.EqualTo(MaintenanceDue.Overdue),
            "km dolmadı ama süre doldu");
    }

    [Test]
    public void Km_dolunca_vadesi_gecer()
    {
        var plan = MaintenancePlan.Create(
            Guid.CreateVersion7(), "Yağ", intervalKm: 30_000,
            lastServiceKm: 100_000, lastServiceOn: Today);

        Assert.That(plan.Evaluate(131_000, Today), Is.EqualTo(MaintenanceDue.Overdue));
    }

    [Test]
    public void Yaklasan_bakim_uyari_verir()
    {
        var plan = MaintenancePlan.Create(
            Guid.CreateVersion7(), "Yağ", intervalKm: 30_000,
            lastServiceKm: 100_000, lastServiceOn: Today, warnBeforeKm: 1_000);

        Assert.Multiple(() =>
        {
            Assert.That(plan.Evaluate(129_500, Today), Is.EqualTo(MaintenanceDue.Soon));
            Assert.That(plan.Evaluate(120_000, Today), Is.EqualTo(MaintenanceDue.NotDue));
        });
    }

    [Test]
    public void Olcutsuz_plan_kurulamaz()
    {
        Assert.Throws<ArgumentException>(() =>
            MaintenancePlan.Create(Guid.CreateVersion7(), "Yağ"));
    }

    [Test]
    public void Bakim_yapilinca_sayac_sifirlanir()
    {
        var plan = MaintenancePlan.Create(
            Guid.CreateVersion7(), "Yağ", intervalKm: 30_000,
            lastServiceKm: 100_000, lastServiceOn: Today.AddDays(-400));

        plan.RecordService(131_000, Today);

        Assert.Multiple(() =>
        {
            Assert.That(plan.DueAtKm, Is.EqualTo(161_000));
            Assert.That(plan.Evaluate(131_000, Today), Is.EqualTo(MaintenanceDue.NotDue));
        });
    }

    [Test]
    public void Kilometre_geri_gitmez()
    {
        // Yanlış girilen düşük değer planı sonsuza kadar "vadesi geçmiş" gösterirdi.
        var plan = MaintenancePlan.Create(
            Guid.CreateVersion7(), "Yağ", intervalKm: 30_000, lastServiceKm: 100_000);

        plan.RecordService(90_000, Today);

        Assert.That(plan.LastServiceKm, Is.EqualTo(100_000));
    }

    [Test]
    public void Pasif_plan_uyari_uretmez()
    {
        var plan = MaintenancePlan.Create(
            Guid.CreateVersion7(), "Yağ", intervalKm: 30_000, lastServiceKm: 100_000);

        plan.SetActive(false);

        Assert.That(plan.Evaluate(200_000, Today), Is.EqualTo(MaintenanceDue.NotDue));
    }

    [Test]
    public void Sadece_sure_olcutlu_plan_km_beklemez()
    {
        var plan = MaintenancePlan.Create(
            Guid.CreateVersion7(), "Muayene hazırlığı", intervalDays: 180,
            lastServiceOn: Today.AddDays(-200));

        Assert.Multiple(() =>
        {
            Assert.That(plan.DueAtKm, Is.Null);
            Assert.That(plan.Evaluate(0, Today), Is.EqualTo(MaintenanceDue.Overdue));
        });
    }
}
