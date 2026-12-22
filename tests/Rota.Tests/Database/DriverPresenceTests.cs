using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Drivers;
using Rota.Application.Features.Drivers.FindClosestDrivers;
using Rota.Application.Features.Drivers.GetDrivers;
using Rota.Domain.Entities;
using Rota.Domain.Identities;

namespace Rota.Tests.Database;

/// <summary>
/// Sürücünün çevrimiçiliği.
///
/// <para>Önceden saklanan bir <c>Online</c> bayrağına bakılıyordu ve o bayrağı yalnızca seed
/// yazıyordu: hiçbir mobil uç ona dokunmuyordu. Sonuç, gerçek sürücülerin kalıcı olarak
/// "çevrimdışı", demo kayıtlarının kalıcı olarak "çevrimiçi" görünmesiydi — ve bu yalnızca
/// listedeki rozeti değil, adhoc atamayı (<c>FindClosestDrivers</c>) ve panodaki sayacı da
/// bozuyordu.</para>
///
/// <para>Buradaki testler yeni kuralı tutuyor: çevrimiçilik son isteğin zamanından türetiliyor
/// ve zamanla kendiliğinden sönüyor. İkisi de sessizce geri dönebilecek şeyler; rozet yeşil
/// kaldığı sürece kimse fark etmez.</para>
/// </summary>
[TestFixture]
public sealed class DriverPresenceTests : DatabaseTestBase
{
    private static readonly DateTime Now = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now { get; init; } = DriverPresenceTests.Now;
    }

    /// <summary>Sürücü yazar; <paramref name="lastSeenMinutesAgo"/> null ise hiç bağlanmamıştır.</summary>
    private async Task<Guid> SeedDriverAsync(string name, int? lastSeenMinutesAgo)
    {
        await using var db = NewContext();

        var driver = Driver.Create(name, null, null, null);
        driver.SetStatus("available");
        driver.UpdateLocation(29.0, 41.0, Now);

        if (lastSeenMinutesAgo is { } minutes)
            driver.Touch(Now.AddMinutes(-minutes));

        db.Drivers.Add(driver);
        await db.SaveChangesAsync();

        return driver.Id;
    }

    private async Task<DriverDto?> ReadAsync(Guid driverId)
    {
        await using var db = NewContext();

        var page = await new GetDriversHandler(db, new FixedClock())
            .Handle(new GetDriversQuery(1, 50), default);

        return page.Items.FirstOrDefault(d => d.Id == driverId);
    }

    [Test]
    public async Task Az_once_baglanan_surucu_cevrimici()
    {
        var id = await SeedDriverAsync("Taze Sürücü", lastSeenMinutesAgo: 1);

        var dto = await ReadAsync(id);

        Assert.Multiple(() =>
        {
            Assert.That(dto, Is.Not.Null);
            Assert.That(dto!.Online, Is.True);
            Assert.That(dto.LastSeenAt, Is.EqualTo(Now.AddMinutes(-1)));
        });
    }

    [Test]
    public async Task Pencere_disinda_kalan_surucu_cevrimdisi()
    {
        // Uygulama kapanınca ya da telefonun pili bitince kimse "çevrimdışı" yazmıyor;
        // sönmenin kendiliğinden olması bu yüzden şart.
        var id = await SeedDriverAsync("Eski Sürücü", lastSeenMinutesAgo: 10);

        var dto = await ReadAsync(id);

        Assert.Multiple(() =>
        {
            Assert.That(dto!.Online, Is.False);
            Assert.That(dto.LastSeenAt, Is.Not.Null, "ne zaman bağlandığı yine de bilinmeli");
        });
    }

    [Test]
    public async Task Hic_baglanmamis_surucu_cevrimdisi_ve_damgasiz()
    {
        // Ekran bunu "Henüz bağlanmadı" diye gösteriyor: hesabın hiç kullanılmamış olmasıyla
        // bir süredir kullanılmaması aynı şey değil.
        var id = await SeedDriverAsync("Yeni Sürücü", lastSeenMinutesAgo: null);

        var dto = await ReadAsync(id);

        Assert.Multiple(() =>
        {
            Assert.That(dto!.Online, Is.False);
            Assert.That(dto.LastSeenAt, Is.Null);
        });
    }

    [Test]
    public async Task Saklanan_online_bayragi_artik_okunmuyor()
    {
        // Eski kayıtlarda bu bayrak true kalmış olabilir. Okunsaydı, yıllar önce bir kez
        // bağlanmış bir sürücü kalıcı olarak çevrimiçi görünürdü.
        Guid id;

        await using (var db = NewContext())
        {
            var driver = Driver.Create("Bayraklı Sürücü", null, null, null);
            driver.SetOnline(true);
            db.Drivers.Add(driver);
            await db.SaveChangesAsync();
            id = driver.Id;
        }

        var dto = await ReadAsync(id);

        Assert.That(dto!.Online, Is.False);
    }

    [Test]
    public async Task Cevrimdisi_surucu_de_en_yakinlar_arasinda_donuyor()
    {
        // Atanabilirliğin ölçütü müsaitlik; telefonun o an kapalı olması sürücüyü dispeçin
        // gözünden kaybetmemeli. Bir dönem burada "online" şartı vardı ve vardiyadaki bir
        // sürücü, uygulamayı arka plana aldığı için listeden düşüyordu.
        var offline = await SeedDriverAsync("Kapalı Telefon", lastSeenMinutesAgo: 45);
        var online = await SeedDriverAsync("Açık Telefon", lastSeenMinutesAgo: 1);

        await using var db = NewContext();
        var closest = await new FindClosestDriversHandler(db, new FixedClock())
            .Handle(new FindClosestDriversQuery(29.0, 41.0, RadiusMeters: 50_000), default);

        var byId = closest.ToDictionary(d => d.Id);

        Assert.Multiple(() =>
        {
            Assert.That(byId.ContainsKey(offline), Is.True, "çevrimdışı sürücü de dönmeli");
            Assert.That(byId.ContainsKey(online), Is.True);

            // Süzülmüyor ama işaretleniyor: çağıran farkı görebilmeli.
            Assert.That(byId[offline].Online, Is.False);
            Assert.That(byId[online].Online, Is.True);
        });
    }

    [Test]
    public async Task Musait_olmayan_surucu_en_yakinlarda_donmuyor()
    {
        // Kaldırılan tek şart çevrimiçilikti; müsaitlik yerinde duruyor.
        var id = await SeedDriverAsync("Molada", lastSeenMinutesAgo: 1);

        await using (var db = NewContext())
        {
            var driver = await db.Drivers.SingleAsync(d => d.Id == id);
            driver.SetStatus("resting");
            await db.SaveChangesAsync();
        }

        await using var check = NewContext();
        var closest = await new FindClosestDriversHandler(check, new FixedClock())
            .Handle(new FindClosestDriversQuery(29.0, 41.0, RadiusMeters: 50_000), default);

        Assert.That(closest.Any(d => d.Id == id), Is.False);
    }

    [Test]
    public async Task Touch_damgayi_ileri_aliyor()
    {
        var id = await SeedDriverAsync("İlerleyen Sürücü", lastSeenMinutesAgo: 30);

        await using (var db = NewContext())
        {
            var driver = await db.Drivers.SingleAsync(d => d.Id == id);
            driver.Touch(Now);
            await db.SaveChangesAsync();
        }

        var dto = await ReadAsync(id);

        Assert.Multiple(() =>
        {
            Assert.That(dto!.Online, Is.True);
            Assert.That(dto.LastSeenAt, Is.EqualTo(Now));
        });
    }
}
