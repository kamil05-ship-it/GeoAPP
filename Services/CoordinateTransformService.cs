using System;
using System.Globalization;
using MaxRev.Gdal.Core;
using OSGeo.OSR;

namespace GeoAPP.Services;

public static class CoordinateTransformService
{
    private static bool _configured;

    public static void EnsureConfigured()
    {
        if (_configured) return;
        GdalBase.ConfigureAll();
        _configured = true;
    }

    /// <summary>
    /// Transforms Polish surveying coordinates X(northing)/Y(easting) from source EPSG to target EPSG.
    /// Returns X'/Y' in the same surveying convention for projected CRS, or latitude/longitude for geographic CRS.
    /// </summary>
    public static (double X, double Y, bool IsGeographic) Transform(
        double xNorthing,
        double yEasting,
        int sourceEpsg,
        int targetEpsg)
    {
        EnsureConfigured();
        if (sourceEpsg == targetEpsg)
            return (xNorthing, yEasting, IsGeographicEpsg(targetEpsg));

        using var source = CreateReference(sourceEpsg);
        using var target = CreateReference(targetEpsg);
        using var transform = new CoordinateTransformation(source, target);

        // Traditional GIS order: X=easting/longitude, Y=northing/latitude.
        double[] point = [yEasting, xNorthing, 0];
        transform.TransformPoint(point);

        if (IsGeographicEpsg(targetEpsg))
            return (point[1], point[0], true); // lat, lon

        return (point[1], point[0], false); // northing, easting
    }

    public static (string X, string Y) FormatTransformed(
        double x,
        double y,
        bool isGeographic)
    {
        string format = isGeographic ? "0.########" : "0.###";
        return (
            x.ToString(format, CultureInfo.InvariantCulture),
            y.ToString(format, CultureInfo.InvariantCulture));
    }

    private static SpatialReference CreateReference(int epsg)
    {
        var reference = new SpatialReference(null);
        if (reference.ImportFromEPSG(epsg) != 0)
            throw new InvalidOperationException($"Nie udało się wczytać układu EPSG:{epsg}.");

        reference.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);
        return reference;
    }

    private static bool IsGeographicEpsg(int epsg) => epsg is 4326 or 4258 or 4267;
}
