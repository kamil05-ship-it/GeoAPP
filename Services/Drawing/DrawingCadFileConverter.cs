using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ACadSharp;
using ACadSharp.IO;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Konwersja plików CAD: DWG↔DXF (ACadSharp, cross-platform) oraz DWG/DXF → GeoJSON/SHP
/// (przez podzbiór geometrii obsługiwany przez moduł Rysowanie).
/// Nie wymaga zewnętrznego AutoCAD / ODA — ACadSharp czyta i zapisuje DWG natywnie.
/// </summary>
public static class DrawingCadFileConverter
{
    public static readonly HashSet<string> CadSourceExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".dxf", ".dwg" };

    public static readonly HashSet<string> TargetExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".dxf", ".dwg", ".geojson", ".json", ".shp" };

    public sealed record ConversionResult(
        string SourcePath,
        string TargetPath,
        string FormatLabel,
        int EntityCount,
        string Notes);

    public static ConversionResult Convert(
        string sourcePath,
        string targetPath,
        ACadVersion? targetCadVersion = null)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            throw new FileNotFoundException("Nie znaleziono pliku źródłowego.", sourcePath);
        if (string.IsNullOrWhiteSpace(targetPath))
            throw new ArgumentException("Brak ścieżki docelowej.", nameof(targetPath));

        string srcExt = Path.GetExtension(sourcePath);
        string dstExt = Path.GetExtension(targetPath);
        if (!CadSourceExtensions.Contains(srcExt))
            throw new NotSupportedException("Źródło musi być plikiem .dxf lub .dwg.");
        if (!TargetExtensions.Contains(dstExt))
            throw new NotSupportedException("Cel: .dxf, .dwg, .geojson/.json lub .shp.");

        ACadVersion version = targetCadVersion ?? CadExportVersions.DefaultVersion;
        EnsureDwgVersionSupported(dstExt, version);

        string? dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        bool srcDwg = srcExt.Equals(".dwg", StringComparison.OrdinalIgnoreCase);
        bool dstCad = dstExt.Equals(".dxf", StringComparison.OrdinalIgnoreCase) ||
                      dstExt.Equals(".dwg", StringComparison.OrdinalIgnoreCase);

        if (dstCad)
            return ConvertCadToCad(sourcePath, targetPath, srcDwg, version);

        return ConvertCadToVector(sourcePath, targetPath, srcDwg);
    }

    private static ConversionResult ConvertCadToCad(
        string sourcePath,
        string targetPath,
        bool sourceIsDwg,
        ACadVersion version)
    {
        using var fs = File.OpenRead(sourcePath);
        CadDocument document = sourceIsDwg ? DwgReader.Read(fs) : DxfReader.Read(fs);
        document.Header.Version = version;

        string dstExt = Path.GetExtension(targetPath);
        if (dstExt.Equals(".dwg", StringComparison.OrdinalIgnoreCase))
            DwgWriter.Write(targetPath, document);
        else
            DxfWriter.Write(targetPath, document, binary: false);

        int count = document.Entities.Count;
        string label = dstExt.Equals(".dwg", StringComparison.OrdinalIgnoreCase) ? "DWG" : "DXF";
        return new ConversionResult(
            sourcePath,
            targetPath,
            label,
            count,
            $"Wersja AutoCAD: {version} (ACadSharp, bez zewnętrznego CAD).");
    }

    private static ConversionResult ConvertCadToVector(
        string sourcePath,
        string targetPath,
        bool sourceIsDwg)
    {
        using var fs = File.OpenRead(sourcePath);
        (List<DrawingEntity> entities, List<string> layers) =
            DrawingDxfExchange.Import(fs, sourceIsDwg, mappings: null);

        var drawing = DrawingDocument.CreateDefault();
        foreach (string layerName in layers)
        {
            if (drawing.Layers.Any(l => l.Name.Equals(layerName, StringComparison.OrdinalIgnoreCase)))
                continue;
            drawing.Layers.Add(new DrawingLayer
            {
                Name = layerName,
                DrawOrder = drawing.Layers.Count + 1,
                GeometryKind = DrawingGeometryKind.Mixed
            });
        }

        foreach (DrawingEntity entity in entities)
        {
            DrawingLayer? byName = drawing.Layers.FirstOrDefault(l =>
                l.Name.Equals(entity.LayerId, StringComparison.OrdinalIgnoreCase) ||
                (entity.Attributes.TryGetValue("sourceLayer", out string? src) &&
                 l.Name.Equals(src, StringComparison.OrdinalIgnoreCase)));
            if (byName is not null)
                entity.LayerId = byName.Id;
            else if (drawing.Layers.Count > 0)
                entity.LayerId = drawing.Layers[0].Id;
        }

        drawing.Entities.AddRange(entities);

        string dstExt = Path.GetExtension(targetPath);
        if (dstExt.Equals(".shp", StringComparison.OrdinalIgnoreCase))
        {
            IReadOnlyList<string> written = DrawingVectorExchange.ExportShapefile(targetPath, drawing);
            return new ConversionResult(
                sourcePath, targetPath, "SHP", entities.Count,
                "Podzbiór Rysowania; SHP rozdzielone na typy: " +
                string.Join(", ", written.Select(Path.GetFileName)) + ".");
        }

        DrawingVectorExchange.ExportGeoJson(targetPath, drawing);
        return new ConversionResult(
            sourcePath, targetPath, "GeoJSON", entities.Count,
            "Geometria z podzbioru Rysowania (linie, polilinie, okręgi, teksty, punkty).");
    }

    public static void EnsureDwgVersionSupported(string extension, ACadVersion version)
    {
        if (!extension.Equals(".dwg", StringComparison.OrdinalIgnoreCase))
            return;

        bool supported = CadExportVersions.All.Any(o => o.Version == version && o.SupportsDwg);
        if (!supported)
        {
            throw new NotSupportedException(
                $"Zapis DWG w wersji {version} nie jest wspierany przez ACadSharp. " +
                "Wybierz DXF albo wersję 2000 / 2004 / 2010 / 2015 / 2018 / 2020.");
        }
    }
}
