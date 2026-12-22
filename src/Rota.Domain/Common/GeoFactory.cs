using NetTopologySuite.Geometries;

namespace Rota.Domain.Common;

/// <summary>
/// Coğrafi geometri (spatial) yardımcısı. Tüm noktalar WGS84 (SRID 4326) referans sisteminde
/// üretilir — PostGIS/GeoJSON dünyasının standardı. Koordinat sırası <b>(boylam, enlem)</b> =
/// (X, Y)'dir.
/// </summary>
public static class GeoFactory
{
    /// <summary>WGS84 — dünya çapında GPS/harita standardı.</summary>
    public const int Srid = 4326;

    private static readonly GeometryFactory Factory =
        NetTopologySuite.NtsGeometryServices.Instance.CreateGeometryFactory(Srid);

    /// <summary>Boylam/enlemden SRID 4326 bir <see cref="Point"/> üretir.</summary>
    public static Point Point(double longitude, double latitude) =>
        Factory.CreatePoint(new Coordinate(longitude, latitude));

    /// <summary>
    /// Bir halkadan (<c>[boylam, enlem]</c> nokta dizisi) SRID 4326 <see cref="Polygon"/> üretir.
    /// Halka kapalı değilse (ilk ≠ son) otomatik kapatılır.
    /// </summary>
    public static Polygon Polygon(IReadOnlyList<double[]> ring)
    {
        ArgumentNullException.ThrowIfNull(ring);
        if (ring.Count < 3)
            throw new ArgumentException("Poligon en az 3 nokta içermeli.", nameof(ring));

        var coordinates = new List<Coordinate>(ring.Count + 1);
        foreach (var point in ring)
        {
            if (point is null || point.Length < 2)
                throw new ArgumentException("Her nokta [boylam, enlem] biçiminde olmalı.", nameof(ring));
            coordinates.Add(new Coordinate(point[0], point[1]));
        }

        if (!coordinates[0].Equals2D(coordinates[^1]))
            coordinates.Add(coordinates[0].Copy());

        return Factory.CreatePolygon(coordinates.ToArray());
    }

    /// <summary>
    /// Birden çok poligondan SRID 4326 <see cref="MultiPolygon"/> üretir. Her eleman bir poligonun
    /// dış halkasıdır (<c>[boylam, enlem]</c> nokta dizisi).
    /// </summary>
    public static MultiPolygon MultiPolygon(IReadOnlyList<double[][]> polygonRings)
    {
        ArgumentNullException.ThrowIfNull(polygonRings);
        if (polygonRings.Count == 0)
            throw new ArgumentException("En az bir poligon gerekli.", nameof(polygonRings));

        var polygons = new Polygon[polygonRings.Count];
        for (var i = 0; i < polygonRings.Count; i++)
            polygons[i] = Polygon(polygonRings[i]);

        return Factory.CreateMultiPolygon(polygons);
    }
}
