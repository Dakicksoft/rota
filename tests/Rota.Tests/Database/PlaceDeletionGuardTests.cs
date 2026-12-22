using Microsoft.EntityFrameworkCore;
using Rota.Application.Features.Places.DeletePlace;
using Rota.Application.Features.Places.UpdatePlace;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Adres silmenin kullanım koruması ve koordinatın korunması.
///
/// <para><b>Diğer varlıklardan farkı:</b> adres <i>ileriye dönük</i> de tehlikeli. Silinen bir
/// kişi geçmiş belgede adını kaybediyordu; silinen bir adres ise henüz teslim edilmemiş bir
/// siparişin bırakma noktasını görünmez yapar — sürücü nereye gideceğini bilemez.</para>
///
/// <para>Adreste durum alanı yok, dolayısıyla "pasife alma" da yok: kullanılmayan adres
/// siliniyor, kullanılan adres zaten silinemiyor.</para>
/// </summary>
[TestFixture]
public sealed class PlaceDeletionGuardTests : DatabaseTestBase
{
    private async Task<Place> SeedPlaceAsync()
    {
        await using var db = NewContext();
        var place = Place.Create("Kadıköy Depo", new PlaceAddress(District: "Kadıköy", Province: "İstanbul"));
        place.SetLocation(29.0270, 40.9900);
        db.Places.Add(place);
        await db.SaveChangesAsync();
        return place;
    }

    [Test]
    public async Task Kullanilmayan_adres_silinir()
    {
        var place = await SeedPlaceAsync();

        await using var db = NewContext();
        var result = await new DeletePlaceHandler(db).Handle(new DeletePlaceCommand(place.Id), default);

        Assert.That(result.Deleted, Is.True);

        await using var check = NewContext();
        Assert.That(await check.Places.AnyAsync(p => p.Id == place.Id), Is.False);
    }

    [Test]
    public async Task Siparis_teslim_noktasi_olan_adres_silinmez()
    {
        var place = await SeedPlaceAsync();

        await using (var seed = NewContext())
        {
            seed.Payloads.Add(Payload.Create(dropoffId: place.Id));
            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new DeletePlaceHandler(db).Handle(new DeletePlaceCommand(place.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Found, Is.True);
            Assert.That(result.Deleted, Is.False);
            Assert.That(result.Error, Does.Contain("sipariş yükü"));
        });

        await using var check = NewContext();
        Assert.That(await check.Places.AnyAsync(p => p.Id == place.Id), Is.True);
    }

    [Test]
    public async Task Depo_adresi_olan_adres_silinmez()
    {
        var place = await SeedPlaceAsync();

        await using (var seed = NewContext())
        {
            seed.Warehouses.Add(Warehouse.Create("MRK", "Merkez Depo", placeId: place.Id));
            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new DeletePlaceHandler(db).Handle(new DeletePlaceCommand(place.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Deleted, Is.False);
            Assert.That(result.Error, Does.Contain("depo"));
        });
    }

    [Test]
    public async Task Koordinat_gonderilmezse_mevcut_konum_korunur()
    {
        var place = await SeedPlaceAsync();

        await using (var db = NewContext())
        {
            // Yalnızca ilçe düzeltiliyor; koordinat alanları boş.
            var ok = await new UpdatePlaceHandler(db).Handle(
                new UpdatePlaceCommand(
                    place.Id, "Kadıköy Depo", null, null, "Moda", "İstanbul",
                    "İstanbul", null, "TR", null, null),
                default);

            Assert.That(ok, Is.True);
        }

        await using var check = NewContext();
        var after = await check.Places.SingleAsync(p => p.Id == place.Id);

        // Konum sıfırlansaydı sipariş bu adrese rota çizemezdi.
        Assert.That(after.Location, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(after.Location!.X, Is.EqualTo(29.0270).Within(0.0001));
            Assert.That(after.Location.Y, Is.EqualTo(40.9900).Within(0.0001));
            // PlaceAddress bir taşıyıcı; varlıkta alanlar düz olarak duruyor.
            Assert.That(after.District, Is.EqualTo("Moda"));
        });
    }
}
