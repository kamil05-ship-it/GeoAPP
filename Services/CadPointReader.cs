using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ACadSharp.Entities;
using ACadSharp.IO;
using GeoAPP.Models;

namespace GeoAPP.Services;

public static class CadPointReader
{
    public static IReadOnlyList<DxfPointEntity> ReadPointEntities(Stream stream, bool isDwg)
    {
        ACadSharp.CadDocument document;
        try
        {
            document = isDwg
                ? DwgReader.Read(stream)
                : DxfReader.Read(stream);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            string format = isDwg ? "DWG" : "DXF";
            throw new InvalidDataException($"Nie można odczytać pliku {format}: {ex.Message}", ex);
        }

        var points = new List<DxfPointEntity>();
        foreach (Entity entity in document.Entities)
        {
            switch (entity)
            {
                case Point point:
                    points.Add(CreatePoint(entity.Layer.Name, point.Location.X, point.Location.Y,
                        point.Location.Z, "POINT"));
                    break;
                case Insert insert:
                    points.Add(CreatePoint(entity.Layer.Name, insert.InsertPoint.X, insert.InsertPoint.Y,
                        insert.InsertPoint.Z, "INSERT"));
                    break;
            }
        }

        if (points.Count == 0)
        {
            throw new InvalidDataException("Nie znaleziono encji POINT ani bloków INSERT w obszarze modelu pliku CAD.");
        }

        return points;
    }

    private static DxfPointEntity CreatePoint(string layerName, double x, double y, double z, string entityType)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z))
            throw new InvalidDataException($"Encja punktowa na warstwie „{layerName}” zawiera nieprawidłowe współrzędne.");

        return new DxfPointEntity(
            string.IsNullOrWhiteSpace(layerName) ? "0" : layerName,
            x.ToString("R", CultureInfo.InvariantCulture),
            y.ToString("R", CultureInfo.InvariantCulture),
            z.ToString("R", CultureInfo.InvariantCulture),
            entityType);
    }
}
