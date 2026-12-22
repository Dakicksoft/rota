using System.Security.Claims;
using Microsoft.Extensions.Logging.Abstractions;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Reporting;
using Rota.Application.Common.Security;
using Rota.Application.Common.Services;
using Rota.Domain.Entities;
using Rota.Infrastructure.Reporting;
using Rota.Infrastructure.Persistence;
using Rota.Infrastructure.Services;

namespace Rota.Tests.Database;

/// <summary>
/// Anlamsal katmanın gerçek veritabanına karşı sınanması.
///
/// <para><b>Neden gerçek PostgreSQL:</b> bu katmanın işi çalışma zamanında ifade ağacı kurup
/// EF'e çevirtmek. Sorunun çıkacağı yer tam olarak çeviri: bir toplama fonksiyonu SQL'e
/// dönmezse EF ya istisna atar ya da sorguyu istemciye çeker. Bellek içi bir sağlayıcıda
/// ikisi de görünmez ve yeşil bir test, üretimde patlayan bir sorguyu örter.</para>
///
/// <para>Senaryo yöneticinin asıl sorusu üzerine kurulu: <i>"bu hafta kaç aracım
/// İngiltere'ye mal götürdü?"</i></para>
/// </summary>
[TestFixture]
public sealed class AiReportEngineTests : DatabaseTestBase
{
    /// <summary>Yetkisi tam kullanıcı — izin süzgeci ayrı testte sınanıyor.</summary>
    private sealed class TestUser(params string[] permissions) : ICurrentUserAccessor
    {
        public ClaimsPrincipal? User { get; } = new(new ClaimsIdentity(
            permissions.Select(p => new Claim(Permissions.ClaimType, p)), "test"));

        public Guid? UserId => Guid.Empty;
        public Guid? CompanyId => null;
        public string? UserName => "test";
    }

    /// <summary>Sabit +03 — Türkiye'de yaz saati yok, gün sınırı bu sapmadan çıkıyor.</summary>
    private sealed class IstanbulClock : ICompanyClock
    {
        public TimeZoneInfo TimeZone { get; } =
            TimeZoneInfo.CreateCustomTimeZone("Test/TR", TimeSpan.FromHours(3), "Türkiye", "+03");

        public DateTime ToCompanyTime(DateTime utc) =>
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZone);

        public string? Format(DateTime? utc, string format) =>
            utc is { } value ? ToCompanyTime(value).ToString(format) : null;
    }

    private ReportEngine EngineFor(ApplicationDbContext db, params string[] permissions) =>
        new(db, new ReportCatalog(), new TestUser(permissions.Length == 0 ? [Permissions.All] : permissions),
            new IstanbulClock(), new UtcDateTime(), NullLogger<ReportEngine>.Instance);

    // ── Senaryo ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Bu haftaya iki araçla üç İngiltere teslimi, bir de Almanya teslimi yazar.
    ///
    /// <para>Adres ülkesi ISO kodu olarak saklanıyor (<c>GB</c>, <c>DE</c>); yönetici ise
    /// "İngiltere" diye soruyor. Testin sınadığı şeylerden biri bu köprü.</para>
    /// </summary>
    private async Task SeedAsync()
    {
        await using var db = NewContext();

        var truck1 = Vehicle.Create("Tır 1", "34 ABC 001");
        var truck2 = Vehicle.Create("Tır 2", "34 ABC 002");
        var truck3 = Vehicle.Create("Tır 3", "34 ABC 003");
        db.Vehicles.AddRange(truck1, truck2, truck3);

        var driver = Driver.Create("Ali Vural");
        db.Drivers.Add(driver);

        var london = Place.Create("Londra Depo", new PlaceAddress(City: "London", Country: "GB"));
        var manchester = Place.Create("Manchester Depo", new PlaceAddress(City: "Manchester", Country: "GB"));
        var berlin = Place.Create("Berlin Depo", new PlaceAddress(City: "Berlin", Country: "DE"));
        db.Places.AddRange(london, manchester, berlin);
        await db.SaveChangesAsync();

        // Hafta başı + 1 gün: aralık sınırına oturmasın, hafta içinde kalsın.
        var midweek = StartOfThisWeekUtc().AddDays(1).AddHours(9);

        await AddDeliveryAsync(db, london, truck1, driver, midweek);
        await AddDeliveryAsync(db, manchester, truck2, driver, midweek.AddHours(4));
        await AddDeliveryAsync(db, london, truck1, driver, midweek.AddDays(1));   // aynı araç ikinci kez
        await AddDeliveryAsync(db, berlin, truck3, driver, midweek.AddDays(1));   // başka ülke

        // Geçen haftaya bir İngiltere teslimi: tarih aralığı bunu dışarıda bırakmalı.
        await AddDeliveryAsync(db, london, truck3, driver, midweek.AddDays(-7));
    }

    private static async Task AddDeliveryAsync(
        ApplicationDbContext db, Place place, Vehicle vehicle, Driver driver, DateTime arrivedAtUtc)
    {
        var payload = Payload.Create(dropoffId: place.Id);
        db.Payloads.Add(payload);
        await db.SaveChangesAsync();

        var order = Order.Create(payload.Id);
        order.Assign(driver.Id, vehicle.Id);
        order.Complete();
        db.Orders.Add(order);

        var waypoint = Waypoint.Create(payload.Id, place.Id, sequence: 1, type: "dropoff");
        waypoint.MarkArrived(arrivedAtUtc);
        db.Waypoints.Add(waypoint);

        await db.SaveChangesAsync();
    }

    /// <summary>Pazartesi 00:00 (şirket saati) karşılığı UTC an.</summary>
    private static DateTime StartOfThisWeekUtc()
    {
        var istanbulNow = DateTime.UtcNow.AddHours(3);
        var monday = istanbulNow.Date.AddDays(-(((int)istanbulNow.DayOfWeek + 6) % 7));
        return monday.AddHours(-3);
    }

    // ── Testler ─────────────────────────────────────────────────────────────

    [Test]
    public async Task Bu_hafta_Ingiltereye_giden_arac_sayisi_tekil_sayilir()
    {
        await SeedAsync();
        await using var db = NewContext();

        var result = await EngineFor(db).RunAsync(new ReportSpec(
            Dataset: "stops",
            Filters:
            [
                new ReportFilter("country", ReportOperators.Equal, "İngiltere"),
                new ReportFilter("stopType", ReportOperators.Equal, "Teslim"),
            ],
            DateField: "arrivedAt",
            Range: ReportRanges.ThisWeek,
            Measures: ["vehicleCount"]));

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True, result.ErrorMessage);
            Assert.That(result.SafeRows, Has.Count.EqualTo(1), "kırılımsız sorgu tek satır döndürmeli");
        });

        // İki farklı araç: aynı aracın iki teslimi tek araç sayılmaz ve "İngiltere"
        // sorusu GB kodlu adresleri bulmalı.
        Assert.That(result.SafeRows[0][0], Is.EqualTo(2m),
            "tekil araç sayımı ya da ülke kodu genişletmesi çalışmıyor");
    }

    [Test]
    public async Task Ulke_kirilimi_teslim_sayisini_dagitir()
    {
        await SeedAsync();
        await using var db = NewContext();

        var result = await EngineFor(db).RunAsync(new ReportSpec(
            Dataset: "stops",
            DateField: "arrivedAt",
            Range: ReportRanges.ThisWeek,
            GroupBy: ["country"],
            Measures: ["stopCount"],
            SortBy: "stopCount"));

        Assert.That(result.Success, Is.True, result.ErrorMessage);

        var rows = result.SafeRows.ToDictionary(r => (string)r[0]!, r => (decimal)r[1]!);

        Assert.Multiple(() =>
        {
            Assert.That(rows.Values.Sum(), Is.EqualTo(4m), "bu haftaki teslim sayısı");
            // Kırılım ham kodla yapılır, etiket sonradan basılır: eksende GB değil
            // "İngiltere" görünmeli.
            Assert.That(rows.GetValueOrDefault("İngiltere"), Is.EqualTo(3m));
            Assert.That(rows.GetValueOrDefault("Almanya"), Is.EqualTo(1m));
        });
    }

    [Test]
    public async Task Zaman_kirilimi_gun_kutusu_uretir()
    {
        await SeedAsync();
        await using var db = NewContext();

        var result = await EngineFor(db).RunAsync(new ReportSpec(
            Dataset: "stops",
            DateField: "arrivedAt",
            Range: ReportRanges.ThisWeek,
            Bucket: ReportBuckets.Day,
            Measures: ["stopCount"]));

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True, result.ErrorMessage);
            Assert.That(result.SafeColumns[0].Kind, Is.EqualTo(ReportValueKind.Date));
            Assert.That(result.SafeRows, Has.Count.EqualTo(2), "teslimatlar iki güne yayılmıştı");
        });
    }

    [Test]
    public async Task Iki_boyutlu_kirilim_calisir()
    {
        await SeedAsync();
        await using var db = NewContext();

        var result = await EngineFor(db).RunAsync(new ReportSpec(
            Dataset: "stops",
            DateField: "arrivedAt",
            Range: ReportRanges.ThisWeek,
            GroupBy: ["country", "vehiclePlate"],
            Measures: ["stopCount", "vehicleCount"]));

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True, result.ErrorMessage);
            Assert.That(result.SafeColumns, Has.Count.EqualTo(4), "iki boyut + iki ölçü");
            Assert.That(result.SafeRows, Is.Not.Empty);
        });
    }

    [Test]
    public async Task Haftalik_kirilim_gunluk_sonuctan_katlanir()
    {
        await SeedAsync();
        await using var db = NewContext();
        var monday = DateOnly.FromDateTime(StartOfThisWeekUtc().AddHours(3));

        var result = await EngineFor(db).RunAsync(new ReportSpec(
            Dataset: "stops",
            DateField: "arrivedAt",
            // Tohum hafta ortasına yazar; "son 30 gün" bugün bittiği için pazartesi ve salı
            // günleri o teslimleri dışarıda bırakırdı. Aralık bu yüzden haftaya sabitlenir.
            Range: ReportRanges.Custom,
            From: monday.AddDays(-7),
            To: monday.AddDays(6),
            Bucket: ReportBuckets.Week,
            Measures: ["stopCount"]));

        Assert.That(result.Success, Is.True, result.ErrorMessage);

        // Bu hafta 4, geçen hafta 1 teslim. Katlama sayımları toplamalı, satır çoğaltmamalı.
        Assert.That(result.SafeRows.Select(r => (decimal)r[1]!).Sum(), Is.EqualTo(5m));
        Assert.That(result.SafeRows, Has.Count.LessThanOrEqualTo(5), "günler haftalara katlanmalıydı");
    }

    [Test]
    public async Task Yetkisiz_kume_calistirilmaz()
    {
        await using var db = NewContext();

        var result = await EngineFor(db, Permissions.FleetOpsListVehicle).RunAsync(
            new ReportSpec("invoices", Measures: ["revenue"]));

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.ErrorMessage, Does.Contain("yetkiniz yok"));
        });
    }

    [Test]
    public async Task Bilinmeyen_alan_sorguyu_bozmaz()
    {
        await SeedAsync();
        await using var db = NewContext();

        // Model olmayan bir alan uydurabilir; tarif düşmemeli, o süzgeç yok sayılmalı.
        var result = await EngineFor(db).RunAsync(new ReportSpec(
            Dataset: "stops",
            Filters: [new ReportFilter("uydurma_alan", ReportOperators.Equal, "x")],
            DateField: "arrivedAt",
            Range: ReportRanges.ThisWeek,
            Measures: ["stopCount"]));

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.True, result.ErrorMessage);
            Assert.That(result.SafeRows[0][0], Is.EqualTo(4m));
        });
    }

    [Test]
    public async Task Bilinmeyen_kume_reddedilir()
    {
        await using var db = NewContext();

        var result = await EngineFor(db).RunAsync(new ReportSpec("olmayan_kume"));

        Assert.That(result.Success, Is.False);
        Assert.That(result.ErrorMessage, Does.Contain("Bilinmeyen veri kümesi"));
    }

    /// <summary>
    /// Katalogdaki her küme çalışabilmeli. Boş veritabanında bile sorgu SQL'e çevrilmeli —
    /// çevrilemeyen bir küme ancak kullanıcı onu sorduğunda ortaya çıkardı.
    /// </summary>
    [Test]
    public async Task Katalogdaki_butun_kumeler_ceviriliyor()
    {
        await using var db = NewContext();
        var engine = EngineFor(db);
        var catalog = new ReportCatalog();

        foreach (var dataset in catalog.All)
        {
            var result = await engine.RunAsync(new ReportSpec(
                dataset.Key,
                DateField: dataset.DefaultDateField,
                Range: ReportRanges.Last12Months,
                Measures: dataset.DefaultMeasure is null ? null : [dataset.DefaultMeasure]));

            Assert.That(result.Success, Is.True, $"{dataset.Key}: {result.ErrorMessage}");
        }
    }

    /// <summary>Her kümenin her boyutu kırılım olarak da çevrilebilmeli.</summary>
    [Test]
    public async Task Butun_boyutlar_kirilim_olarak_ceviriliyor()
    {
        await using var db = NewContext();
        var engine = EngineFor(db);
        var catalog = new ReportCatalog();

        foreach (var dataset in catalog.All)
        {
            foreach (var dimension in dataset.Dimensions)
            {
                var result = await engine.RunAsync(new ReportSpec(
                    dataset.Key,
                    GroupBy: [dimension.Key],
                    Measures: dataset.DefaultMeasure is null ? null : [dataset.DefaultMeasure]));

                Assert.That(result.Success, Is.True, $"{dataset.Key}.{dimension.Key}: {result.ErrorMessage}");
            }
        }
    }

    /// <summary>Her ölçü toplanabilmeli — özellikle tekil sayım ve ortalama.</summary>
    [Test]
    public async Task Butun_olculer_toplanabiliyor()
    {
        await using var db = NewContext();
        var engine = EngineFor(db);
        var catalog = new ReportCatalog();

        foreach (var dataset in catalog.All)
        {
            var result = await engine.RunAsync(new ReportSpec(
                dataset.Key, Measures: dataset.Measures.Select(m => m.Key).Take(4).ToList()));

            Assert.That(result.Success, Is.True, $"{dataset.Key}: {result.ErrorMessage}");
        }
    }
}
