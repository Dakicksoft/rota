using NetTopologySuite.Geometries;

namespace Rota.Application.Common.Geo;

/// <summary>
/// NetTopologySuite geometrilerini API/JSON dostu koordinat dizilerine (<c>[boylam, enlem]</c>)
/// çevirir. Bellek-içi eşlemede kullanılır (SQL projeksiyonunda değil).
/// </summary>
internal static class GeoCoordinates
{
    /// <summary>Bir Polygon'un dış halkasını <c>[[lng,lat], …]</c> olarak döner; null → null.</summary>
    public static double[][]? Ring(Polygon? polygon) =>
        polygon?.ExteriorRing.Coordinates.Select(c => new[] { c.X, c.Y }).ToArray();

    /// <summary>Bir MultiPolygon'u <c>[[[lng,lat], …], …]</c> olarak döner; null → null.</summary>
    public static double[][][]? Rings(MultiPolygon? multiPolygon)
    {
        if (multiPolygon is null)
            return null;

        var result = new double[multiPolygon.NumGeometries][][];
        for (var i = 0; i < multiPolygon.NumGeometries; i++)
            result[i] = Ring((Polygon)multiPolygon.GetGeometryN(i))!;
        return result;
    }
}
