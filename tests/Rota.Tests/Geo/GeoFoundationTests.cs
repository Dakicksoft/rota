using Rota.Domain.Common;
using Rota.Domain.Entities;

namespace Rota.Tests.Geo;

[TestFixture]
public sealed class GeoFactoryTests
{
    // İstanbul çevresinde küçük bir üçgen (kapatılmamış — factory kapatmalı).
    private static readonly double[][] Triangle =
    [
        [28.9, 41.0], [29.1, 41.0], [29.0, 41.2],
    ];

    [Test]
    public void Point_uses_srid_4326_and_lng_lat_order()
    {
        var p = GeoFactory.Point(28.9784, 41.0082);
        Assert.Multiple(() =>
        {
            Assert.That(p.SRID, Is.EqualTo(4326));
            Assert.That(p.X, Is.EqualTo(28.9784));  // boylam
            Assert.That(p.Y, Is.EqualTo(41.0082));  // enlem
        });
    }

    [Test]
    public void Polygon_closes_ring_and_is_valid()
    {
        var polygon = GeoFactory.Polygon(Triangle);
        Assert.Multiple(() =>
        {
            Assert.That(polygon.SRID, Is.EqualTo(4326));
            Assert.That(polygon.IsValid, Is.True);
            Assert.That(polygon.Shell.Coordinates.Length, Is.EqualTo(4)); // 3 nokta + kapanış
            Assert.That(polygon.Area, Is.GreaterThan(0));
        });
    }

    [Test]
    public void Polygon_rejects_too_few_points()
    {
        Assert.Throws<ArgumentException>(() => GeoFactory.Polygon([[0, 0], [1, 1]]));
    }

    [Test]
    public void MultiPolygon_builds_from_multiple_rings()
    {
        var multi = GeoFactory.MultiPolygon([Triangle, [[0, 0], [1, 0], [1, 1], [0, 1]]]);
        Assert.Multiple(() =>
        {
            Assert.That(multi.SRID, Is.EqualTo(4326));
            Assert.That(multi.NumGeometries, Is.EqualTo(2));
        });
    }
}

[TestFixture]
public sealed class PublicIdGeneratorTests
{
    [Test]
    public void New_has_prefix_and_expected_length()
    {
        var id = PublicIdGenerator.New("place");
        Assert.Multiple(() =>
        {
            Assert.That(id, Does.StartWith("place_"));
            Assert.That(id.Length, Is.EqualTo("place_".Length + 8));
        });
    }

    [Test]
    public void New_ids_are_unique()
    {
        Assert.That(PublicIdGenerator.New("z"), Is.Not.EqualTo(PublicIdGenerator.New("z")));
    }
}

[TestFixture]
public sealed class GeoEntityTests
{
    [Test]
    public void Place_create_assigns_public_id_and_sets_location()
    {
        var place = Place.Create("Depo", new PlaceAddress(City: "İstanbul", Province: "İstanbul"), type: "warehouse");
        place.SetLocation(28.9784, 41.0082);

        Assert.Multiple(() =>
        {
            Assert.That(place.PublicId, Does.StartWith("place_"));
            Assert.That(place.City, Is.EqualTo("İstanbul"));
            Assert.That(place.Type, Is.EqualTo("warehouse"));
            Assert.That(place.Location, Is.Not.Null);
            Assert.That(place.Location!.Y, Is.EqualTo(41.0082));
        });
    }

    [Test]
    public void ServiceArea_and_zone_hold_borders()
    {
        var sa = ServiceArea.Create("Avrupa Yakası", country: "TR");
        sa.SetBorder(GeoFactory.MultiPolygon([[[28.9, 41.0], [29.1, 41.0], [29.0, 41.2]]]));

        var zone = Zone.Create(sa.Id, "Kadıköy");
        zone.SetBorder(GeoFactory.Polygon([[29.0, 40.9], [29.1, 40.9], [29.05, 41.0]]));

        Assert.Multiple(() =>
        {
            Assert.That(sa.PublicId, Does.StartWith("sa_"));
            Assert.That(sa.Border, Is.Not.Null);
            Assert.That(zone.PublicId, Does.StartWith("zone_"));
            Assert.That(zone.ServiceAreaId, Is.EqualTo(sa.Id));
            Assert.That(zone.Border, Is.Not.Null);
        });
    }

    [Test]
    public void Zone_requires_service_area()
    {
        Assert.Throws<ArgumentException>(() => Zone.Create(Guid.Empty, "Geçersiz"));
    }
}
