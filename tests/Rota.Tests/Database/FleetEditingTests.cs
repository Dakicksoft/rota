using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.Fleets.DeleteFleet;
using Rota.Application.Features.Fleets.UpdateFleet;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Filo düzenleme ve silme kuralları.
///
/// <para>Filo bir gruplama: ona operasyonel geçmiş bağlanmıyor, yalnızca üyelik satırları
/// ve alt filolar bakıyor. Bu yüzden buradaki kurallar geçmiş koruması değil, <b>ağaç
/// tutarlılığı</b>: kendi altına taşınan bir filo, ağacı gezen her sorguyu sonsuz döngüye
/// sokar; üstü silinen alt filo ise erişilemez kalır.</para>
/// </summary>
[TestFixture]
public sealed class FleetEditingTests : DatabaseTestBase
{
    private async Task<Fleet> SeedAsync(string name = "Ana Filo", Guid? parentId = null)
    {
        await using var db = NewContext();
        var fleet = Fleet.Create(name, parentFleetId: parentId);
        db.Fleets.Add(fleet);
        await db.SaveChangesAsync();
        return fleet;
    }

    [Test]
    public async Task Filo_kendisinin_ustu_yapilamaz()
    {
        var fleet = await SeedAsync();

        await using var db = NewContext();
        var result = await new UpdateFleetHandler(db).Handle(
            new UpdateFleetCommand(fleet.Id, "Ana Filo", null, null, null, null, null, fleet.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Updated, Is.False);
            Assert.That(result.Error, Does.Contain("kendisinin üst filosu"));
        });
    }

    [Test]
    public async Task Filo_kendi_alt_filosunun_altina_tasinamaz()
    {
        var parent = await SeedAsync("Ana Filo");
        var child = await SeedAsync("Alt Filo", parent.Id);

        // Ana filoyu kendi çocuğunun altına taşımak döngü kurar.
        await using var db = NewContext();
        var result = await new UpdateFleetHandler(db).Handle(
            new UpdateFleetCommand(parent.Id, "Ana Filo", null, null, null, null, null, child.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Updated, Is.False);
            Assert.That(result.Error, Does.Contain("alt filosunun altına"));
        });
    }

    [Test]
    public async Task Alt_filosu_olan_filo_silinmez()
    {
        var parent = await SeedAsync("Ana Filo");
        await SeedAsync("Alt Filo", parent.Id);

        await using var db = NewContext();
        var result = await new DeleteFleetHandler(db).Handle(new DeleteFleetCommand(parent.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Found, Is.True);
            Assert.That(result.Deleted, Is.False);
            Assert.That(result.Error, Does.Contain("alt filosu"));
        });
    }

    [Test]
    public async Task Silinen_filonun_uyelikleri_temizlenir()
    {
        var fleet = await SeedAsync();

        Guid driverId;
        await using (var seed = NewContext())
        {
            var driver = Driver.Create("Yıldız Sürücü");
            seed.Drivers.Add(driver);
            await seed.SaveChangesAsync();
            driverId = driver.Id;

            seed.FleetDrivers.Add(FleetDriver.Create(fleet.Id, driver.Id));
            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new DeleteFleetHandler(db).Handle(new DeleteFleetCommand(fleet.Id), default);
        Assert.That(result.Deleted, Is.True);

        await using var check = NewContext();

        // Üyelik kalsaydı sürücü hâlâ bir filoya bağlı görünür ama filo hiçbir listede çıkmazdı.
        Assert.That(await check.FleetDrivers.AnyAsync(f => f.FleetId == fleet.Id), Is.False);

        // Sürücünün kendisi silinmemeli — filo yalnızca bir gruplama.
        Assert.That(await check.Drivers.AnyAsync(d => d.Id == driverId), Is.True);
    }
}
