using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Services;
using Rota.Domain.Compliance;
using Rota.Domain.Entities;
using Rota.Infrastructure.Compliance;
using Rota.Infrastructure.Configurations;

namespace Rota.Tests.Compliance;

/// <summary>
/// Kayıt yönetimi. Kritik nokta açık kaydın (devam eden sürüş) değerlendirmeye
/// katılması: katılmazsa süren ihlal görünmez.
/// </summary>
[TestFixture]
public sealed class DrivingHoursServiceTests
{
    private static readonly DateTime Now = new(2026, 6, 10, 14, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => DrivingHoursServiceTests.Now;
    }

    private TestApplicationDbContext _db = null!;
    private DrivingHoursService _service = null!;
    private Driver _driver = null!;

    /// <summary>Varsayılan ayar: hafta UTC'de başlar.</summary>
    private static DrivingHoursService Create(TestApplicationDbContext db, double weekOffsetHours = 0) =>
        new(db, new FixedClock(),
            Options.Create(new DrivingHoursSettings { WeekStartOffsetHours = weekOffsetHours }));

    [SetUp]
    public async Task SetUp()
    {
        _db = TestApplicationDbContext.CreateInMemory();
        _service = Create(_db);

        _driver = Driver.Create("Ahmet Yılmaz");
        _db.Drivers.Add(_driver);
        await _db.SaveChangesAsync();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task Kayitsiz_surucu_tam_haklarla_baslar()
    {
        var status = await _service.EvaluateAsync(_driver.Id);

        Assert.That(status, Is.Not.Null);
        Assert.That(status!.CanDrive, Is.True);
    }

    [Test]
    public async Task Olmayan_surucu_null_doner()
    {
        Assert.That(await _service.EvaluateAsync(Guid.NewGuid()), Is.Null);
    }

    [Test]
    public async Task Acik_kayit_degerlendirmeye_katilir()
    {
        // Beş saat önce başlayan ve hâlâ süren sürüş molayı zorunlu kılmalı.
        await _service.StartActivityAsync(
            _driver.Id, DutyActivity.Driving, Now.AddHours(-5));

        var status = await _service.EvaluateAsync(_driver.Id);

        Assert.Multiple(() =>
        {
            Assert.That(status!.ContinuousDrivingMinutes, Is.EqualTo(300));
            Assert.That(status.BreakDue, Is.True);
        });
    }

    [Test]
    public async Task Yeni_faaliyet_oncekini_kapatir()
    {
        // İki faaliyet aynı anda süremez.
        await _service.StartActivityAsync(_driver.Id, DutyActivity.Driving, Now.AddHours(-3));
        await _service.StartActivityAsync(_driver.Id, DutyActivity.Rest, Now.AddHours(-1));

        var records = await _db.DutyRecords.OrderBy(r => r.StartedAt).ToListAsync();

        Assert.That(records, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(records[0].EndedAt, Is.EqualTo(Now.AddHours(-1)));
            Assert.That(records[1].IsOpen, Is.True);
        });
    }

    [Test]
    public async Task Mola_baslatmak_sayaci_hemen_sifirlamaz()
    {
        // 45 dakika dolmadan mola tamamlanmış sayılmaz.
        await _service.StartActivityAsync(_driver.Id, DutyActivity.Driving, Now.AddMinutes(-300));
        await _service.StartActivityAsync(_driver.Id, DutyActivity.Rest, Now.AddMinutes(-20));

        var status = await _service.EvaluateAsync(_driver.Id);

        Assert.That(status!.ContinuousDrivingMinutes, Is.EqualTo(280),
            "20 dakikalık mola 45'i tamamlamadı");
    }

    [Test]
    public async Task Tamamlanan_mola_sayaci_sifirlar()
    {
        await _service.RecordAsync(_driver.Id, DutyActivity.Driving,
            Now.AddMinutes(-360), Now.AddMinutes(-90));

        await _service.RecordAsync(_driver.Id, DutyActivity.Rest,
            Now.AddMinutes(-90), Now.AddMinutes(-45));

        await _service.RecordAsync(_driver.Id, DutyActivity.Driving,
            Now.AddMinutes(-45), Now);

        var status = await _service.EvaluateAsync(_driver.Id);

        Assert.Multiple(() =>
        {
            Assert.That(status!.ContinuousDrivingMinutes, Is.EqualTo(45));
            Assert.That(status.ShiftDrivingMinutes, Is.EqualTo(315));
        });
    }

    [Test]
    public async Task Acik_faaliyet_kapatilabilir()
    {
        await _service.StartActivityAsync(_driver.Id, DutyActivity.Driving, Now.AddHours(-2));

        Assert.That(await _service.CloseActivityAsync(_driver.Id), Is.True);
        Assert.That(await _service.CloseActivityAsync(_driver.Id), Is.False, "kapatılacak kayıt yok");
    }

    [Test]
    public async Task Ayni_faaliyet_tekrar_baslatilinca_kayit_bolunmez()
    {
        // Sürücü "molada" derken uygulama durumu birkaç kez gönderebilir; her seferinde
        // yeni kayıt açılsaydı 45 dakikalık mola parçalara bölünür ve hiçbir parça 45
        // dakika olmadığı için mola verilmemiş sayılırdı.
        await _service.StartActivityAsync(_driver.Id, DutyActivity.Driving, Now.AddMinutes(-300));
        await _service.StartActivityAsync(_driver.Id, DutyActivity.Rest, Now.AddMinutes(-50));
        await _service.StartActivityAsync(_driver.Id, DutyActivity.Rest, Now.AddMinutes(-20));

        var records = await _db.DutyRecords.OrderBy(r => r.StartedAt).ToListAsync();
        var status = await _service.EvaluateAsync(_driver.Id);

        Assert.That(records, Has.Count.EqualTo(2), "ikinci mola isteği yeni kayıt açmamalı");
        Assert.Multiple(() =>
        {
            Assert.That(records[1].StartedAt, Is.EqualTo(Now.AddMinutes(-50)));
            Assert.That(status!.ContinuousDrivingMinutes, Is.Zero, "50 dakikalık mola sayacı sıfırlar");
        });
    }

    [Test]
    public async Task Sefere_bagli_kapatma_molayi_bozmaz()
    {
        var manifestId = Guid.NewGuid();

        // Sefer sürüşü açılıyor, ardından sürücü molaya geçiyor: mola artık sefere bağlı
        // değil. Sefer tamamlandığında molanın kapatılmaması gerekir.
        await _service.StartActivityAsync(
            _driver.Id, DutyActivity.Driving, Now.AddHours(-4), manifestId: manifestId);

        await _service.StartActivityAsync(_driver.Id, DutyActivity.Rest, Now.AddMinutes(-30));

        var closed = await _service.CloseActivityAsync(_driver.Id, Now, manifestId);

        var open = await _db.DutyRecords.Where(r => r.EndedAt == null).ToListAsync();

        Assert.That(closed, Is.False, "sefere bağlı açık kayıt kalmamıştı");
        Assert.That(open, Has.Count.EqualTo(1));
        Assert.That(open[0].Activity, Is.EqualTo(DutyActivity.Rest), "mola açık kalmalı");
    }

    [Test]
    public async Task Sefere_bagli_kapatma_o_seferin_surusunu_kapatir()
    {
        var manifestId = Guid.NewGuid();

        await _service.StartActivityAsync(
            _driver.Id, DutyActivity.Driving, Now.AddHours(-4), manifestId: manifestId);

        Assert.That(await _service.CloseActivityAsync(_driver.Id, Now, manifestId), Is.True);

        var record = await _db.DutyRecords.SingleAsync();
        Assert.That(record.EndedAt, Is.EqualTo(Now));
    }

    [Test]
    public async Task Cakisan_kayit_reddedilir()
    {
        await _service.RecordAsync(_driver.Id, DutyActivity.Driving,
            Now.AddHours(-6), Now.AddHours(-2));

        // Araya giren aralık aynı saatleri ikinci kez yazardı: sürüş çift sayılır.
        var overlap = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _service.RecordAsync(_driver.Id, DutyActivity.OtherWork,
                Now.AddHours(-3), Now.AddHours(-1)));

        Assert.That(overlap!.Result!.Message, Does.Contain("çakışıyor"));
        Assert.That(await _db.DutyRecords.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task Cakismayan_kayit_kabul_edilir()
    {
        await _service.RecordAsync(_driver.Id, DutyActivity.Driving,
            Now.AddHours(-6), Now.AddHours(-2));

        await _service.RecordAsync(_driver.Id, DutyActivity.Rest,
            Now.AddHours(-2), Now.AddHours(-1));

        Assert.That(await _db.DutyRecords.CountAsync(), Is.EqualTo(2));
    }

    [Test]
    public async Task Acik_kayitla_cakisan_aralik_reddedilir()
    {
        await _service.StartActivityAsync(_driver.Id, DutyActivity.Driving, Now.AddHours(-4));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _service.RecordAsync(_driver.Id, DutyActivity.Rest,
                Now.AddHours(-2), Now.AddHours(-1)));

        await Task.CompletedTask;
    }

    [Test]
    public async Task Molada_olan_surucu_gorevde_sayilmaz()
    {
        await _service.StartActivityAsync(_driver.Id, DutyActivity.Rest, Now.AddMinutes(-30));

        var fleet = await _service.FleetAsync();
        var summary = fleet.Single(s => s.DriverId == _driver.Id);

        Assert.Multiple(() =>
        {
            Assert.That(summary.HasOpenRecord, Is.True, "açık kaydı var");
            Assert.That(summary.OnDuty, Is.False, "ama görevde değil");
            Assert.That(summary.CurrentActivity, Is.EqualTo(DutyActivity.Rest));
        });
    }

    [Test]
    public async Task Direksiyondaki_surucu_gorevde_sayilir()
    {
        await _service.StartActivityAsync(_driver.Id, DutyActivity.Driving, Now.AddMinutes(-30));

        var summary = (await _service.FleetAsync()).Single(s => s.DriverId == _driver.Id);

        Assert.That(summary.OnDuty, Is.True);
        Assert.That(summary.CurrentActivity, Is.EqualTo(DutyActivity.Driving));
    }

    [Test]
    public async Task Kaydi_olmayan_surucunun_suren_faaliyeti_yoktur()
    {
        var summary = (await _service.FleetAsync()).Single(s => s.DriverId == _driver.Id);

        Assert.That(summary.CurrentActivity, Is.Null);
        Assert.That(summary.HasOpenRecord, Is.False);
    }

    [Test]
    public async Task Hafta_basi_ayari_haftalik_toplami_degistirir()
    {
        // Pazar 22:00 UTC = yerel saatle (+3) pazartesi 01:00. Aynı sürüş, haftayı
        // UTC'ye göre sayan filoda geçen haftaya, yerele göre sayanda bu haftaya girer.
        // Sınıra dayanmış sürücüde bu iki saat, sefere çıkabilmekle çıkamamak demek.
        var sundayNight = new DateTime(2026, 6, 7, 22, 0, 0, DateTimeKind.Utc);

        await _service.RecordAsync(
            _driver.Id, DutyActivity.Driving, sundayNight, sundayNight.AddHours(2));

        var utcWeek = await Create(_db).EvaluateAsync(_driver.Id);
        var localWeek = await Create(_db, weekOffsetHours: 3).EvaluateAsync(_driver.Id);

        Assert.Multiple(() =>
        {
            Assert.That(utcWeek!.WeeklyDrivingMinutes, Is.Zero,
                "UTC haftası pazartesi 00:00'da başlar; sürüş ondan önce bitti");
            Assert.That(localWeek!.WeeklyDrivingMinutes, Is.EqualTo(120),
                "yerel hafta pazar 21:00 UTC'de başlamıştı");
        });
    }

    [Test]
    public async Task Filo_listesi_ihlalli_surucuyu_basa_alir()
    {
        var clean = Driver.Create("Temiz Sürücü");
        _db.Drivers.Add(clean);
        await _db.SaveChangesAsync();

        // İhlalli sürücü: kesintisiz 6 saat.
        await _service.RecordAsync(_driver.Id, DutyActivity.Driving, Now.AddHours(-6), Now);

        var fleet = await _service.FleetAsync();

        Assert.That(fleet, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(fleet[0].DriverId, Is.EqualTo(_driver.Id));
            Assert.That(fleet[0].Status.Violations, Is.Not.Empty);
            Assert.That(fleet[1].Status.CanDrive, Is.True);
        });
    }

    [Test]
    public async Task Cizelge_aralikla_sinirlanir()
    {
        await _service.RecordAsync(_driver.Id, DutyActivity.Driving,
            Now.AddDays(-10), Now.AddDays(-10).AddHours(4));

        await _service.RecordAsync(_driver.Id, DutyActivity.Driving,
            Now.AddDays(-1), Now.AddDays(-1).AddHours(4));

        var recent = await _service.ListAsync(_driver.Id, Now.AddDays(-7), Now);

        Assert.That(recent, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Bitisi_baslangictan_once_olan_kayit_reddedilir()
    {
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await _service.RecordAsync(_driver.Id, DutyActivity.Driving, Now, Now.AddHours(-1)));

        await Task.CompletedTask;
    }

    [TestCase("driving", DutyActivity.Driving)]
    [TestCase("resting", DutyActivity.Rest)]
    [TestCase("off-duty", DutyActivity.Rest)]
    [TestCase("available", DutyActivity.Availability)]
    public void Surucu_durumu_faaliyete_donusur(string status, DutyActivity expected)
    {
        Assert.That(DutyRecord.ActivityForDriverStatus(status), Is.EqualTo(expected));
    }

    [TestCase("assigned", Description = "atama dispeç işi; süren sürüşü kapatmamalı")]
    [TestCase("inactive", Description = "pasife alma faaliyet değil")]
    [TestCase("bilinmeyen")]
    [TestCase(null)]
    public void Faaliyet_uretmeyen_durumlar_null_doner(string? status)
    {
        Assert.That(DutyRecord.ActivityForDriverStatus(status), Is.Null);
    }

    [Test]
    public async Task Gunluk_dinlenme_yeni_vardiya_baslatir()
    {
        await _service.RecordAsync(_driver.Id, DutyActivity.Driving,
            Now.AddHours(-20), Now.AddHours(-16));

        await _service.RecordAsync(_driver.Id, DutyActivity.Rest,
            Now.AddHours(-16), Now.AddHours(-6));

        await _service.RecordAsync(_driver.Id, DutyActivity.Driving,
            Now.AddHours(-6), Now.AddHours(-4));

        var status = await _service.EvaluateAsync(_driver.Id);

        Assert.Multiple(() =>
        {
            Assert.That(status!.ShiftDrivingMinutes, Is.EqualTo(120), "dinlenme günü kapattı");
            Assert.That(status.WeeklyDrivingMinutes, Is.EqualTo(360), "hafta ikisini de sayar");
        });
    }
}
