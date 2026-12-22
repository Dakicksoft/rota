using Microsoft.EntityFrameworkCore;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Silme yerine damgalama (soft delete) davranışı.
///
/// <para><b>Bu testler neden var:</b> silme koruması testleri "kayıt artık listede yok"
/// diyordu ve bu iddia hem gerçek silmede hem damgalamada geçiyordu — yani kaydın
/// korunduğunu doğrulayan hiçbir şey yoktu. Üstelik test altyapısı denetim
/// interceptor'ını kaydetmediği için testler gerçekten siliyor, üretim damgalıyordu:
/// iki farklı davranış, tek bir yeşil suite.</para>
///
/// <para>Buradaki iddialar global süzgeci <b>atlayarak</b> ham SQL ile tabloya bakıyor.
/// Süzgeç üzerinden bakmak, sorunun kendisini soruya dahil etmek olurdu.</para>
/// </summary>
[TestFixture]
public sealed class SoftDeleteTests : DatabaseTestBase
{
    private async Task<(DateTime? Deleted, DateTime? Created, int RowCount)> RawRowAsync(Guid id)
    {
        await using var db = NewContext();
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "select deleted, created from vehicles where id = @id";
        var p = cmd.CreateParameter();
        p.ParameterName = "id";
        p.Value = id;
        cmd.Parameters.Add(p);

        await using var reader = await cmd.ExecuteReaderAsync();

        if (!await reader.ReadAsync()) return (null, null, 0);

        var deleted = reader.IsDBNull(0) ? (DateTime?)null : reader.GetDateTime(0);
        var created = reader.IsDBNull(1) ? (DateTime?)null : reader.GetDateTime(1);
        return (deleted, created, 1);
    }

    [Test]
    public async Task Silinen_kayit_tabloda_duruyor_sadece_damgalaniyor()
    {
        Guid id;
        await using (var seed = NewContext())
        {
            var vehicle = Vehicle.Create("Damga Testi", "34 SD 001");
            seed.Vehicles.Add(vehicle);
            await seed.SaveChangesAsync();
            id = vehicle.Id;
        }

        await using (var db = NewContext())
        {
            db.Vehicles.Remove(await db.Vehicles.SingleAsync(v => v.Id == id));
            await db.SaveChangesAsync();
        }

        var row = await RawRowAsync(id);

        Assert.Multiple(() =>
        {
            // Satır fiziksel olarak duruyor: silinen aracın yakıt raporu, bakım geçmişi ve
            // sefer masrafı gibi kayıtları hâlâ ona bakıyor.
            Assert.That(row.RowCount, Is.EqualTo(1), "kayıt tablodan gerçekten silinmiş");
            Assert.That(row.Deleted, Is.Not.Null, "deleted damgalanmamış");
        });

        // Süzgeç üzerinden bakınca yok görünmeli — ekranlarda beklenen davranış bu.
        await using var check = NewContext();
        Assert.That(await check.Vehicles.AnyAsync(v => v.Id == id), Is.False);
    }

    [Test]
    public async Task Damgalama_aradaki_guncellemeyi_ezmiyor()
    {
        // Damgalama, okuduğu satırın tamamını geri yazarsa arada başka birinin yaptığı
        // değişikliği sessizce siler. Vehicle IVersioned değil, yani iyimser kilit de
        // devrede değil — bunu durduran tek şey UPDATE'in dar tutulması.
        //
        // Senaryo: A aracı açar, B adını değiştirir, A silme işlemini tamamlar.
        // Doğru sonuç: araç damgalanmış ve adı B'nin yazdığı ad.
        Guid id;
        await using (var seed = NewContext())
        {
            var vehicle = Vehicle.Create("İlk Ad", "34 SD 004");
            seed.Vehicles.Add(vehicle);
            await seed.SaveChangesAsync();
            id = vehicle.Id;
        }

        await using var a = NewContext();
        var fromA = await a.Vehicles.SingleAsync(v => v.Id == id);   // A eski hâli okudu

        await using (var b = NewContext())
        {
            var fromB = await b.Vehicles.SingleAsync(v => v.Id == id);
            fromB.Update("Güncellenmiş Ad", fromB.PlateNumber, fromB.Make, fromB.Model, fromB.Year, fromB.Vin, fromB.VendorId);
            await b.SaveChangesAsync();
        }

        a.Vehicles.Remove(fromA);
        await a.SaveChangesAsync();

        await using var check = PostgresFixture.CreateSystemContext();
        var conn = check.Database.GetDbConnection();
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "select name, deleted from vehicles where id = @id";
        var p = cmd.CreateParameter();
        p.ParameterName = "id";
        p.Value = id;
        cmd.Parameters.Add(p);

        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.That(await reader.ReadAsync(), Is.True, "kayıt tablodan silinmiş");

        var name = reader.GetString(0);
        var deleted = reader.IsDBNull(1) ? (DateTime?)null : reader.GetDateTime(1);

        Assert.Multiple(() =>
        {
            Assert.That(deleted, Is.Not.Null, "deleted damgalanmamış");
            Assert.That(name, Is.EqualTo("Güncellenmiş Ad"),
                "silme işlemi aradaki güncellemeyi ezdi — UPDATE gereğinden fazla sütun içeriyor");
        });
    }

    [Test]
    public async Task Damgalanan_kayit_kiracisiz_baglamda_da_gizli()
    {
        Guid id;
        await using (var seed = NewContext())
        {
            var vehicle = Vehicle.Create("Kiracısız Testi", "34 SD 003");
            seed.Vehicles.Add(vehicle);
            await seed.SaveChangesAsync();
            id = vehicle.Id;

            seed.Vehicles.Remove(await seed.Vehicles.SingleAsync(v => v.Id == id));
            await seed.SaveChangesAsync();
        }

        // Süzgeç kiracıdan bağımsız çalışmalı: gece bakımı gibi işler damgalanmış kaydı
        // canlı sanıp işleme almamalı.
        await using var system = Rota.Tests.Database.PostgresFixture.CreateSystemContext();
        Assert.That(await system.Vehicles.AnyAsync(v => v.Id == id), Is.False);
    }
}
