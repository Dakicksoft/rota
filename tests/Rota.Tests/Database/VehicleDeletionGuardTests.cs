using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.Vehicles.DeleteVehicle;
using Rota.Domain.Common;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Tests.Database;

/// <summary>
/// Araç silmenin geçmiş koruması ve araca bağlı kalan bağların çözülmesi.
///
/// <para><b>Neden var:</b> araca on dörde yakın tablo <c>VehicleId</c> ile bakıyor, hiçbiri
/// yabancı anahtar değil. Silinen aracın bakım geçmişi ve yakıt kayıtları elde kalıyordu —
/// üstelik bunlar mali raporlara giren satırlar.</para>
/// </summary>
[TestFixture]
public sealed class VehicleDeletionGuardTests : DatabaseTestBase
{
    private async Task<Vehicle> SeedVehicleAsync()
    {
        await using var db = NewContext();
        var vehicle = Vehicle.Create("Tır 1", "34 ABC 123");
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        return vehicle;
    }

    [Test]
    public async Task Gecmisi_olmayan_arac_silinir()
    {
        var vehicle = await SeedVehicleAsync();

        await using var db = NewContext();
        var result = await new DeleteVehicleHandler(db).Handle(new DeleteVehicleCommand(vehicle.Id), default);

        Assert.That(result.Deleted, Is.True);

        await using var check = NewContext();
        Assert.That(await check.Vehicles.AnyAsync(v => v.Id == vehicle.Id), Is.False);
    }

    [Test]
    public async Task Bakim_kaydi_olan_arac_silinmez()
    {
        var vehicle = await SeedVehicleAsync();

        await using (var seed = NewContext())
        {
            seed.FuelReports.Add(FuelReport.Create(vehicle.Id, null, 300, "lt", 1_200_000));
            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new DeleteVehicleHandler(db).Handle(new DeleteVehicleCommand(vehicle.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Found, Is.True);
            Assert.That(result.Deleted, Is.False);
            Assert.That(result.Error, Does.Contain("yakıt raporu"));
            Assert.That(result.Error, Does.Contain("kullanımdan"));
        });

        await using var check = NewContext();
        Assert.That(await check.Vehicles.AnyAsync(v => v.Id == vehicle.Id), Is.True);
    }

    [Test]
    public async Task Silinen_aracin_surucusu_bosta_kalir()
    {
        var vehicle = await SeedVehicleAsync();

        Guid driverId;
        await using (var seed = NewContext())
        {
            var driver = Driver.Create("Yıldız Sürücü", vehicleId: vehicle.Id);
            seed.Drivers.Add(driver);
            await seed.SaveChangesAsync();
            driverId = driver.Id;
        }

        await using var db = NewContext();
        var result = await new DeleteVehicleHandler(db).Handle(new DeleteVehicleCommand(vehicle.Id), default);
        Assert.That(result.Deleted, Is.True);

        // Bağ çözülmezse sürücü artık var olmayan bir araca bağlı kalır ve ekranlarda
        // "araç atanmış" görünür — ama araç yok.
        await using var check = NewContext();
        var driverAfter = await check.Drivers.SingleAsync(d => d.Id == driverId);
        Assert.That(driverAfter.VehicleId, Is.Null);
    }
}

/// <summary>
/// Araç durumunun Türkçe karşılıkları.
///
/// <para><b>Bulunan sorun:</b> sözlükteki anahtarlar (<c>in-transit</c>,
/// <c>out-of-service</c>) enum'un ürettiği dizelerle uyuşmuyordu. DTO durumu
/// <c>Status.ToString()</c> ile taşıdığı için <c>EnRoute</c> ve <c>OffDuty</c> hiç
/// eşleşmiyor, ekranda ham İngilizce adıyla görünüyordu.</para>
/// </summary>
[TestFixture]
public sealed class VehicleStatusLabelTests
{
    [Test]
    public void Her_enum_degerinin_turkce_karsiligi_var()
    {
        foreach (var status in Enum.GetValues<VehicleStatus>())
        {
            var ham = status.ToString();
            var etiket = StatusLabels.Vehicle(ham);

            // Map eşleşme bulamazsa gelen değeri olduğu gibi geri veriyor; yani
            // "etiket == ham" tam olarak "karşılığı yok" demek.
            Assert.That(etiket, Is.Not.EqualTo(ham),
                $"{ham} için Türkçe karşılık yok — ekranda ham enum adı görünür.");
        }
    }

    [TestCase(VehicleStatus.Available, "Müsait")]
    [TestCase(VehicleStatus.EnRoute, "Yolda")]
    [TestCase(VehicleStatus.OffDuty, "Görev dışı")]
    [TestCase(VehicleStatus.Retired, "Kullanımdan kalktı")]
    public void Beklenen_karsiliklar(VehicleStatus status, string expected) =>
        Assert.That(StatusLabels.Vehicle(status.ToString()), Is.EqualTo(expected));
}
