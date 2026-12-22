using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.Drivers.Mobile;
using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Identities;

namespace Rota.Tests.Database;

/// <summary>
/// Mobil sürücü uygulamasının kapsam sınırları.
///
/// <para>Uygulamanın yetkisi konsol izinlerinden gelmiyor: kullanıcının bir sürücü kaydı
/// olması ve işin ona atanmış olması gerekiyor. Bu iki kural olmadan sürücü, kimliğini
/// öğrendiği herhangi bir siparişi teslim edilmiş işaretleyebilir, teslim kanıtı
/// yükleyebilir ya da parçalarını okutabilirdi.</para>
/// </summary>
[TestFixture]
public sealed class DriverMobileScopeTests : DatabaseTestBase
{

    /// <summary>Sabit saat — çevrimiçilik penceresi artık zamana bağlı.</summary>
    private sealed class FixedClock : IDateTime
    {
        public DateTime Now { get; init; } = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);
    }
    /// <summary>
    /// Sürücü + ona bağlı giriş hesabı. Kullanıcı kaydı da yazılıyor çünkü üretimde
    /// <c>Driver.UserId</c> daima var olan bir hesabı gösteriyor ve çözümleme o hesabın
    /// durumuna (askıya alınmış mı, geçici parolada mı) bakıyor.
    /// </summary>
    private async Task<(Guid DriverId, Guid UserId)> SeedDriverAsync(
        string name, bool isActive = true, bool mustChangePassword = false)
    {
        await using var db = NewContext();

        var email = $"{Guid.NewGuid():N}@ornek.test";
        var user = new ApplicationUser
        {
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            FirstName = name,
            LastName = name,
            SecurityStamp = Guid.NewGuid().ToString("N"),
        };

        if (!isActive) user.Deactivate();
        if (mustChangePassword) user.RequirePasswordChange();

        db.Users.Add(user);
        await db.SaveChangesAsync();

        var driver = Driver.Create(name, phone: "05001234567", userId: user.Id);
        db.Drivers.Add(driver);
        await db.SaveChangesAsync();

        return (driver.Id, user.Id);
    }

    private async Task<Guid> SeedOrderAsync(Guid? driverId, string status = "created")
    {
        await using var db = NewContext();

        var payload = Payload.Create();
        db.Payloads.Add(payload);
        await db.SaveChangesAsync();

        var order = Order.Create(payload.Id);
        if (driverId is { } id) order.Assign(id, null);
        if (status != "created") order.SetStatus(status);

        db.Orders.Add(order);
        await db.SaveChangesAsync();

        return order.Id;
    }

    // ── Sürücü çözümlemesi ──────────────────────────────────────────────────

    [Test]
    public async Task Surucu_kaydi_olmayan_kullanici_cozulmuyor()
    {
        // Konsol yöneticisi de olsa, sürücü kaydı yoksa mobil uygulamaya giremiyor.
        await using var db = NewContext();

        var profile = await new GetDriverByUserHandler(db, new FixedClock())
            .Handle(new GetDriverByUserQuery(Guid.CreateVersion7()), default);

        Assert.That(profile, Is.Null);
    }

    [Test]
    public async Task Kullanici_kendi_surucu_kaydini_buluyor()
    {
        var (driverId, userId) = await SeedDriverAsync("Mobil Sürücü");

        await using var db = NewContext();
        var profile = await new GetDriverByUserHandler(db, new FixedClock())
            .Handle(new GetDriverByUserQuery(userId), default);

        Assert.Multiple(() =>
        {
            Assert.That(profile, Is.Not.Null);
            Assert.That(profile!.Id, Is.EqualTo(driverId));
            Assert.That(profile.Name, Is.EqualTo("Mobil Sürücü"));
            // Ham "available" yerine Türkçe etiket: sürücü ekranında kod görmemeli.
            Assert.That(profile.StatusLabel, Is.Not.EqualTo(profile.Status));
            // Kendi parolasını kurmuş sürücü doğrudan görev listesine gidiyor.
            Assert.That(profile.MustChangePassword, Is.False);
        });
    }

    [Test]
    public async Task Askiya_alinan_hesap_surucu_sayilmiyor()
    {
        // Konsoldan hesabı askıya alan yönetici, sürücünün telefonunun da kapandığını
        // varsayıyor. Çözümleme hesabın durumuna bakmasaydı sürücü, jetonu geçerli
        // olduğu sürece teslimat yapmaya devam ederdi.
        var (_, userId) = await SeedDriverAsync("Askıdaki Sürücü", isActive: false);

        await using var db = NewContext();
        var profile = await new GetDriverByUserHandler(db, new FixedClock())
            .Handle(new GetDriverByUserQuery(userId), default);

        Assert.That(profile, Is.Null);
    }

    [Test]
    public async Task Gecici_parolali_hesap_isaretli_geliyor()
    {
        // Bayrak profille taşınıyor: uygulama parola ekranını buna bakarak açıyor,
        // sunucu da görev uçlarını buna bakarak reddediyor.
        var (_, userId) = await SeedDriverAsync("Geçici Parolalı", mustChangePassword: true);

        await using var db = NewContext();
        var profile = await new GetDriverByUserHandler(db, new FixedClock())
            .Handle(new GetDriverByUserQuery(userId), default);

        Assert.That(profile?.MustChangePassword, Is.True);
    }

    // ── Görev listesi ───────────────────────────────────────────────────────

    [Test]
    public async Task Surucu_yalnizca_kendine_atanan_isleri_goruyor()
    {
        var (birinci, _) = await SeedDriverAsync("Görev Birinci");
        var (ikinci, _) = await SeedDriverAsync("Görev İkinci");

        var kendi = await SeedOrderAsync(birinci);
        var digeri = await SeedOrderAsync(ikinci);

        await using var db = NewContext();
        var handler = new GetDriverTasksHandler(db);

        var listem = await handler.Handle(new GetDriverTasksQuery(birinci), default);

        Assert.Multiple(() =>
        {
            Assert.That(listem.Select(t => t.Id), Does.Contain(kendi));
            Assert.That(listem.Select(t => t.Id), Does.Not.Contain(digeri),
                "başka sürücünün işi listede çıktı");
        });
    }

    [Test]
    public async Task Bitmis_isler_varsayilan_olarak_gelmiyor()
    {
        var (driverId, _) = await SeedDriverAsync("Bitmiş İş Sürücüsü");
        var acik = await SeedOrderAsync(driverId);
        var bitmis = await SeedOrderAsync(driverId, "completed");
        var iptal = await SeedOrderAsync(driverId, "canceled");

        await using var db = NewContext();
        var handler = new GetDriverTasksHandler(db);

        // Sürücünün sorusu "şimdi ne yapacağım", geçen haftanın listesi değil.
        var acikIsler = await handler.Handle(new GetDriverTasksQuery(driverId), default);
        var hepsi = await handler.Handle(new GetDriverTasksQuery(driverId, IncludeFinished: true), default);

        Assert.Multiple(() =>
        {
            Assert.That(acikIsler.Select(t => t.Id), Does.Contain(acik));
            Assert.That(acikIsler.Select(t => t.Id), Does.Not.Contain(bitmis));
            Assert.That(acikIsler.Select(t => t.Id), Does.Not.Contain(iptal));

            Assert.That(hepsi.Select(t => t.Id), Does.Contain(bitmis));
            Assert.That(hepsi.Select(t => t.Id), Does.Contain(iptal));
        });
    }

    [Test]
    public async Task Sonraki_adimlar_sunucuda_hesaplaniyor()
    {
        // Telefon akış JSON'unu bilmiyor. Geçersiz bir düğme gösterip sunucuya
        // reddettirmek, sürücüyü teslimat kapısında hata mesajıyla bırakırdı.
        var (driverId, _) = await SeedDriverAsync("Akış Sürücüsü");
        await SeedOrderAsync(driverId);

        await using var db = NewContext();
        var task = (await new GetDriverTasksHandler(db)
            .Handle(new GetDriverTasksQuery(driverId), default)).Single();

        Assert.Multiple(() =>
        {
            Assert.That(task.NextActivities, Is.Not.Empty, "sonraki adım üretilmedi");
            Assert.That(task.NextActivities, Does.Contain("dispatched"));
            // "completed" doğrudan gelmiyor: created'dan tek adımda teslim edilemiyor.
            Assert.That(task.NextActivities, Does.Not.Contain("completed"));
        });
    }

    // ── Atama doğrulaması ───────────────────────────────────────────────────

    [Test]
    public async Task Baskasinin_isine_dokunulamiyor()
    {
        var (birinci, _) = await SeedDriverAsync("Atama Birinci");
        var (ikinci, _) = await SeedDriverAsync("Atama İkinci");
        var baskasininIsi = await SeedOrderAsync(ikinci);

        await using var db = NewContext();
        var handler = new IsOrderAssignedToDriverHandler(db);

        Assert.Multiple(async () =>
        {
            Assert.That(await handler.Handle(
                new IsOrderAssignedToDriverQuery(baskasininIsi, ikinci), default), Is.True);

            // Durum değiştirme, teslim kanıtı ve barkod uçlarının tamamı bunun
            // arkasında duruyor.
            Assert.That(await handler.Handle(
                new IsOrderAssignedToDriverQuery(baskasininIsi, birinci), default), Is.False,
                "başka sürücünün işi kendi işi sayıldı");
        });
    }

    [Test]
    public async Task Atanmamis_is_hicbir_surucuye_ait_degil()
    {
        var (driverId, _) = await SeedDriverAsync("Atanmamış Testi");
        var atanmamis = await SeedOrderAsync(null);

        await using var db = NewContext();

        Assert.That(await new IsOrderAssignedToDriverHandler(db)
            .Handle(new IsOrderAssignedToDriverQuery(atanmamis, driverId), default), Is.False);
    }
}
