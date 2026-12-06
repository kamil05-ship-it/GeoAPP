using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using GeoAPP.Models;
using GeoAPP.Services.Platform;
using OSGeo.OGR;

namespace GeoAPP.Services;

public static class DgnPointReader
{
    public static IReadOnlyList<SurveyPoint> ReadPoints(string path)
    {
        GdalRuntime.Ensure();
        using DataSource? source = Ogr.Open(path, 0);
        if (source is null)
        {
            string error = OSGeo.GDAL.Gdal.GetLastErrorMsg();
            throw new InvalidDataException(
                string.IsNullOrWhiteSpace(error)
                    ? "Nie można otworzyć pliku DGN. Obsługiwany jest format MicroStation DGN V7."
                    : $"Nie można otworzyć pliku DGN: {error}");
        }

        var points = new List<SurveyPoint>();
        long fallbackNumber = 1;
        for (int layerIndex = 0; layerIndex < source.GetLayerCount(); layerIndex++)
        {
            using Layer? layer = source.GetLayerByIndex(layerIndex);
            if (layer is null) continue;
            layer.ResetReading();
            Feature? feature;
            while ((feature = layer.GetNextFeature()) is not null)
            {
                using (feature)
                {
                    Geometry? geometry = feature.GetGeometryRef();
                    if (geometry is null) continue;
                    AddGeometryPoints(geometry, feature, points, ref fallbackNumber);
                }
            }
        }

        if (points.Count == 0)
            throw new InvalidDataException("W pliku DGN nie znaleziono elementów punktowych.");

        return points;
    }

    private static void AddGeometryPoints(
        Geometry geometry,
        Feature feature,
        ICollection<SurveyPoint> points,
        ref long fallbackNumber)
    {
        wkbGeometryType type = geometry.GetGeometryType();
        if (type is wkbGeometryType.wkbPoint or wkbGeometryType.wkbPoint25D or wkbGeometryType.wkbPointM or
            wkbGeometryType.wkbPointZM)
        {
            AddPoint(geometry, feature, points, ref fallbackNumber);
            return;
        }

        if (type is wkbGeometryType.wkbLineString or wkbGeometryType.wkbLineString25D or
                wkbGeometryType.wkbLineStringM or wkbGeometryType.wkbLineStringZM &&
            geometry.GetPointCount() == 2 &&
            geometry.GetX(0) == geometry.GetX(1) &&
            geometry.GetY(0) == geometry.GetY(1) &&
            geometry.GetZ(0) == geometry.GetZ(1))
        {
            AddPoint(geometry, feature, points, ref fallbackNumber);
            return;
        }

        if (type is not (wkbGeometryType.wkbMultiPoint or wkbGeometryType.wkbMultiPoint25D or
            wkbGeometryType.wkbMultiPointM or wkbGeometryType.wkbMultiPointZM))
            return;

        for (int index = 0; index < geometry.GetGeometryCount(); index++)
        {
            Geometry? pointGeometry = geometry.GetGeometryRef(index);
            if (pointGeometry is not null)
                AddPoint(pointGeometry, feature, points, ref fallbackNumber);
        }
    }

    private static void AddPoint(
        Geometry geometry,
        Feature feature,
        ICollection<SurveyPoint> points,
        ref long fallbackNumber)
    {
        double x = geometry.GetX(0);
        double y = geometry.GetY(0);
        double h = geometry.GetCoordinateDimension() > 2 ? geometry.GetZ(0) : 0;
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(h))
            throw new InvalidDataException("Plik DGN zawiera punkt z nieprawidłowymi współrzędnymi.");

        string number = GetField(feature, "EntityNum");
        if (string.IsNullOrWhiteSpace(number))
        {
            number = fallbackNumber.ToString(CultureInfo.InvariantCulture);
            if (fallbackNumber < long.MaxValue) fallbackNumber++;
        }

        string code = GetField(feature, "Level");
        points.Add(new SurveyPoint(
            number,
            x.ToString("R", CultureInfo.InvariantCulture),
            y.ToString("R", CultureInfo.InvariantCulture),
            h == 0 ? "" : h.ToString("R", CultureInfo.InvariantCulture),
            code));
    }

    private static string GetField(Feature feature, string name)
    {
        int index = feature.GetFieldIndex(name);
        return index < 0 ? "" : feature.GetFieldAsString(index);
    }
}
