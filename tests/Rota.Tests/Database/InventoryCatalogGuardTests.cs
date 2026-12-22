using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.Inventory;
using Rota.Domain.Entities;
using Rota.Domain.Inventory;

namespace Rota.Tests.Database;

/// <summary>
/// Depo ve stok kartı silmenin engelleri.
///
/// <para><b>Buradaki silme yumuşak</b> — iki varlık da <c>ISoftDelete</c>, kayıt duruyor,
/// yalnızca global süzgeçle gizleniyor. Yani sürücü/araçtaki yetim referans sorunu yok.
/// Engellerin sebebi operasyonel: içinde mal duran depo gizlenirse o mal raporlardan
/// düşer ve kimse nerede olduğunu bilemez.</para>
///
/// <para><b>Neden gerçek veritabanı:</b> engel kararı bakiye tablosunu toplayarak veriliyor;
/// bellek içi sağlayıcıda toplama ve kiracı süzgeci birlikte sınanamaz.</para>
///
/// <para><b>Kapsam dışı:</b> yumuşak silmeye çeviren şey <c>AuditableEntityInterceptor</c> ve
/// o üretimde kayıtlı, bu fixture'da değil — dolayısıyla buradaki testler silmenin
/// <i>engellendiğini</i> gösteriyor, silinenin arkada durduğunu değil. Fixture'a interceptor'ı
/// eklemek denetim izi yazımını da devreye sokup bütün veritabanı testlerini etkilerdi.</para>
/// </summary>
[TestFixture]
public sealed class InventoryCatalogGuardTests : DatabaseTestBase
{
    private async Task<(Warehouse Warehouse, StockItem Item)> SeedAsync(long quantity)
    {
        await using var db = NewContext();

        var warehouse = Warehouse.Create("MRK", "Merkez Depo");
        var item = StockItem.Create("YP-001", "Fren balatası", StockCategory.SparePart);
        db.Warehouses.Add(warehouse);
        db.StockItems.Add(item);
        await db.SaveChangesAsync();

        if (quantity != 0)
        {
            db.StockBalances.Add(StockBalance.Create(item.Id, warehouse.Id, quantity));
            await db.SaveChangesAsync();
        }

        return (warehouse, item);
    }

    [Test]
    public async Task Bos_depo_silinir()
    {
        var (warehouse, _) = await SeedAsync(quantity: 0);

        await using var db = NewContext();
        var result = await new DeleteWarehouseHandler(db).Handle(new DeleteWarehouseCommand(warehouse.Id), default);

        Assert.That(result.Done, Is.True);

        await using var check = NewContext();
        Assert.That(await check.Warehouses.AnyAsync(w => w.Id == warehouse.Id), Is.False);
    }

    [Test]
    public async Task Icinde_mal_duran_depo_silinmez()
    {
        // 5 birim = 5.000 binde
        var (warehouse, _) = await SeedAsync(quantity: 5_000);

        await using var db = NewContext();
        var result = await new DeleteWarehouseHandler(db).Handle(new DeleteWarehouseCommand(warehouse.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Found, Is.True);
            Assert.That(result.Done, Is.False);
            Assert.That(result.Error, Does.Contain("kalem mal duruyor"));
        });

        await using var check = NewContext();
        Assert.That(await check.Warehouses.AnyAsync(w => w.Id == warehouse.Id), Is.True);
    }

    [Test]
    public async Task Alt_bolmesi_olan_depo_silinmez()
    {
        var (warehouse, _) = await SeedAsync(quantity: 0);

        await using (var seed = NewContext())
        {
            seed.Warehouses.Add(Warehouse.Create("MRK-A01", "A Rafı", warehouse.Id));
            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new DeleteWarehouseHandler(db).Handle(new DeleteWarehouseCommand(warehouse.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Done, Is.False);
            Assert.That(result.Error, Does.Contain("alt bölmesi"));
        });
    }

    [Test]
    public async Task Bakiyesi_sifir_olmayan_stok_karti_silinmez()
    {
        var (_, item) = await SeedAsync(quantity: 2_500);

        await using var db = NewContext();
        var result = await new DeleteStockItemHandler(db).Handle(new DeleteStockItemCommand(item.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Done, Is.False);
            // Miktar binde saklanıyor; mesaj birime çevrilmiş olmalı — 2.500 değil 2,5.
            Assert.That(result.Error, Does.Contain("2,5").Or.Contain("2.5"));
            Assert.That(result.Error, Does.Not.Contain("2500"));
        });
    }

    [Test]
    public async Task Bakiyesiz_stok_karti_silinir()
    {
        var (_, item) = await SeedAsync(quantity: 0);

        await using var db = NewContext();
        var result = await new DeleteStockItemHandler(db).Handle(new DeleteStockItemCommand(item.Id), default);

        Assert.That(result.Done, Is.True);
    }
}
