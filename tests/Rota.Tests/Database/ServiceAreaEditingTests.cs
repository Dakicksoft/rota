using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using Rota.Application.Features.ServiceAreas.DeleteServiceArea;
using Rota.Application.Features.ServiceAreas.UpdateServiceArea;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Hizmet alanı düzenleme ve silme kuralları.
///
/// <para><b>Asıl mesele sınır.</b> Sınır harita üzerinde çizilen bir çokgen; düzenleme
/// isteğine konsaydı adı düzelten bir kaydetme, gövdede sınır olmadığı için onu da
/// temizlerdi. Alan hiçbir noktayı kapsamaz hâle gelir, bölgeye göre çalışan fiyatlandırma
/// ve filo ataması sessizce boşa düşerdi.</para>
/// </summary>
[TestFixture]
public sealed class ServiceAreaEditingTests : DatabaseTestBase
{
    /// <summary>Kadıköy civarında kapalı bir kare — gerçek bir çokgen gerekiyor.</summary>
    private static MultiPolygon SquareBorder()
    {
        var ring = new LinearRing(
        [
            new Coordinate(29.00, 40.98), new Coordinate(29.06, 40.98),
            new Coordinate(29.06, 41.02), new Coordinate(29.00, 41.02),
            new Coordinate(29.00, 40.98),
        ]);

        return new MultiPolygon([new Polygon(ring)]) { SRID = 4326 };
    }

    private async Task<ServiceArea> SeedAreaAsync()
    {
        await using var db = NewContext();
        var area = ServiceArea.Create("Anadolu Yakası", "city", "TR");
        area.SetBorder(SquareBorder());
        db.ServiceAreas.Add(area);
        await db.SaveChangesAsync();
        return area;
    }

    [Test]
    public async Task Duzenleme_siniri_silmiyor()
    {
        var area = await SeedAreaAsync();

        await using (var db = NewContext())
        {
            var ok = await new UpdateServiceAreaHandler(db).Handle(
                new UpdateServiceAreaCommand(area.Id, "Anadolu Yakası (güncel)", "#0F6E56", null), default);

            Assert.That(ok, Is.True);
        }

        await using var check = NewContext();
        var after = await check.ServiceAreas.SingleAsync(a => a.Id == area.Id);

        Assert.Multiple(() =>
        {
            Assert.That(after.Name, Is.EqualTo("Anadolu Yakası (güncel)"));
            Assert.That(after.Color, Is.EqualTo("#0F6E56"));
            // Sınır temizlenseydi alan hiçbir noktayı kapsamazdı.
            Assert.That(after.Border, Is.Not.Null);
            Assert.That(after.Border!.Coordinates, Has.Length.GreaterThan(3));
        });
    }

    [Test]
    public async Task Alt_bolgesi_olan_alan_silinmez()
    {
        var area = await SeedAreaAsync();

        await using (var seed = NewContext())
        {
            seed.Zones.Add(Zone.Create(area.Id, "Kadıköy"));
            await seed.SaveChangesAsync();
        }

        await using var db = NewContext();
        var result = await new DeleteServiceAreaHandler(db).Handle(new DeleteServiceAreaCommand(area.Id), default);

        Assert.Multiple(() =>
        {
            Assert.That(result.Found, Is.True);
            Assert.That(result.Deleted, Is.False);
            Assert.That(result.Error, Does.Contain("alt bölgesi"));
        });
    }

    [Test]
    public async Task Silinen_alanin_filosu_bolgesiz_kalir()
    {
        var area = await SeedAreaAsync();

        Guid fleetId;
        await using (var seed = NewContext())
        {
            var fleet = Fleet.Create("Anadolu Filosu", serviceAreaId: area.Id);
            seed.Fleets.Add(fleet);
            await seed.SaveChangesAsync();
            fleetId = fleet.Id;
        }

        await using var db = NewContext();
        var result = await new DeleteServiceAreaHandler(db).Handle(new DeleteServiceAreaCommand(area.Id), default);
        Assert.That(result.Deleted, Is.True, "filo ataması güncel bir bağ, engel olmamalı");

        await using var check = NewContext();
        var fleetAfter = await check.Fleets.SingleAsync(f => f.Id == fleetId);

        // Bağ çözülmezse filo var olmayan bir bölgede çalışıyor görünürdü.
        Assert.That(fleetAfter.ServiceAreaId, Is.Null);
    }
}
