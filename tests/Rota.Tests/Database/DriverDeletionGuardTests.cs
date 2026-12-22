using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.Drivers.DeleteDriver;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Sürücü silmenin geçmiş koruması.
///
/// <para><b>Neden var:</b> sürücüye bir düzine tablo <c>DriverId</c> ile bakıyor ama bunlar
/// yabancı anahtar değil, gevşek Guid alanları. Veritabanı sert silmeyi engellemediği için
/// silinen sürücünün sefer planları ve masraf satırları elde kalıyor, ekranlarda "—" olarak
/// görünüyordu. Koruma bu yüzden uygulama katmanında; testin işi onun gerçekten tuttuğunu
/// göstermek.</para>
///
/// <para><b>Neden gerçek veritabanı:</b> koruma birden çok tabloyu sayarak karar veriyor ve
/// kiracı süzgeci altında çalışıyor; ikisi de yalnızca gerçek bağlamda sınanabilir.</para>
/// </summary>
[TestFixture]
public sealed class DriverDeletionGuardTests : DatabaseTestBase
{
    private async Task<Driver> SeedDriverAsync()
    {
        await using var db = NewContext();
        var driver = Driver.Create("Yıldız Sürücü", "0500 000 00 00", null, null, null, null);
        db.Drivers.Add(driver);
        await db.SaveChangesAsync();
        return driver;
    }

    [Test]
    public async Task Gecmisi_olmayan_surucu_silinir()
    {
        var driver = await SeedDriverAsync();

        await using var db = NewContext();
        var result = await new DeleteDriverHandler(db).Handle(new DeleteDriverCommand(driver.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Found, Is.True);
            Assert.That(result.Deleted, Is.True);
        });

        await using var check = NewContext();
        Assert.That(await check.Drivers.AnyAsync(d => d.Id == driver.Id), Is.False);
    }

    [Test]
    public async Task Yakit_raporu_olan_surucu_silinmez()
    {
        var driver = await SeedDriverAsync();

        await using (var seed = NewContext())
        {
            // İmza (vehicleId, driverId, …) — ilk parametre araç, ikincisi sürücü.
            seed.FuelReports.Add(FuelReport.Create(null, driver.Id, 120, "lt", 480_000));
            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new DeleteDriverHandler(db).Handle(new DeleteDriverCommand(driver.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Found, Is.True, "kayıt duruyor");
            Assert.That(result.Deleted, Is.False, "geçmişi olan sürücü silinmemeli");
            // Mesaj kullanıcının kararını yönlendiriyor: hangi kayıt engelliyor ve ne yapmalı.
            Assert.That(result.Error, Does.Contain("yakıt raporu"));
            Assert.That(result.Error, Does.Contain("pasife"));
        });

        // Asıl mesele: engellenince sürücü de yakıt raporu da yerinde kalmalı.
        await using var check = NewContext();
        var surucuDuruyor = await check.Drivers.AnyAsync(d => d.Id == driver.Id);
        var raporSayisi = await check.FuelReports.CountAsync(f => f.DriverId == driver.Id);

        Assert.Multiple(() =>
        {
            Assert.That(surucuDuruyor, Is.True);
            Assert.That(raporSayisi, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Olmayan_surucu_bulunamadi_doner()
    {
        await using var db = NewContext();
        var result = await new DeleteDriverHandler(db).Handle(new DeleteDriverCommand(Guid.NewGuid()), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Found, Is.False);
            Assert.That(result.Deleted, Is.False);
        });
    }
}
