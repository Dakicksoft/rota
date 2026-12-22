using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.Vendors.DeleteVendor;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Tedarikçi silmenin ticari geçmiş koruması ve güncel bağların çözülmesi.
///
/// <para><b>Neden var:</b> silme yumuşak, satır duruyor — ama süzgeç gizlediği için satın
/// alma siparişleri, taşıyıcı hakedişleri ve çek/senet kayıtları tedarikçi adını kaybeder.
/// Hakedişte taşıyıcının kim olduğunun görünmemesi, ödemenin kime yapıldığını
/// belirsizleştirir.</para>
///
/// <para>Testler ayrıca <b>bağ ile geçmiş ayrımını</b> sınıyor: araçtaki tedarikçi alanı
/// güncel bir atama, engel değil — çözülmesi gerekiyor, yoksa araç var olmayan bir firmayı
/// gösterirdi.</para>
/// </summary>
[TestFixture]
public sealed class VendorDeletionGuardTests : DatabaseTestBase
{
    private async Task<Vendor> SeedVendorAsync()
    {
        await using var db = NewContext();
        var vendor = Vendor.Create("Demir Taşımacılık");
        db.Vendors.Add(vendor);
        await db.SaveChangesAsync();
        return vendor;
    }

    [Test]
    public async Task Gecmisi_olmayan_tedarikci_silinir()
    {
        var vendor = await SeedVendorAsync();

        await using var db = NewContext();
        var result = await new DeleteVendorHandler(db).Handle(new DeleteVendorCommand(vendor.Id), default);

        Assert.That(result.Deleted, Is.True);

        await using var check = NewContext();
        Assert.That(await check.Vendors.AnyAsync(v => v.Id == vendor.Id), Is.False);
    }

    [Test]
    public async Task Satin_alma_siparisi_olan_tedarikci_silinmez()
    {
        var vendor = await SeedVendorAsync();

        await using (var seed = NewContext())
        {
            var warehouse = Warehouse.Create("MRK", "Merkez Depo");
            seed.Warehouses.Add(warehouse);
            await seed.SaveChangesAsync();

            seed.PurchaseOrders.Add(PurchaseOrder.Create(
                "SAS-2026-0001", vendor.Id, "Demir Taşımacılık", warehouse.Id, new DateOnly(2026, 4, 1)));
            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new DeleteVendorHandler(db).Handle(new DeleteVendorCommand(vendor.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Found, Is.True);
            Assert.That(result.Deleted, Is.False);
            Assert.That(result.Error, Does.Contain("satın alma siparişi"));
            Assert.That(result.Error, Does.Contain("pasife"));
        });
    }

    [Test]
    public async Task Silinen_tedarikcinin_araci_bagsiz_kalir()
    {
        var vendor = await SeedVendorAsync();

        Guid vehicleId;
        await using (var seed = NewContext())
        {
            var vehicle = Vehicle.Create("Tır 1", "34 ABC 123", vendorId: vendor.Id);
            seed.Vehicles.Add(vehicle);
            await seed.SaveChangesAsync();
            vehicleId = vehicle.Id;
        }

        await using var db = NewContext();
        var result = await new DeleteVendorHandler(db).Handle(new DeleteVendorCommand(vendor.Id), default);
        Assert.That(result.Deleted, Is.True, "araç ataması geçmiş değil, engel olmamalı");

        await using var check = NewContext();
        var vehicleAfter = await check.Vehicles.SingleAsync(v => v.Id == vehicleId);

        // Bağ çözülmezse araç ekranda var olmayan bir firmayı gösterir.
        Assert.That(vehicleAfter.VendorId, Is.Null);
    }
}
