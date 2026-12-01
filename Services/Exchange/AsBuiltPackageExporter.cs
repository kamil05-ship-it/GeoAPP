using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Exchange;
using GeoAPP.Models.Modeling;

namespace GeoAPP.Services.Exchange;

/// <summary>Paczka dokumentacji as-built: IFC-lite + LandXML + DXF model + schedule + CRS.</summary>
public static class AsBuiltPackageExporter
{
    public sealed class PackageResult
    {
        public string FolderPath { get; init; } = "";
        public string? ZipPath { get; set; }
        public List<string> Files { get; } = [];
    }

    public static PackageResult Export(
        string outputDir,
        BimLiteDocument bim,
        IReadOnlyList<SurveyPoint> points,
        DrawingDocument? drawing,
        IReadOnlyList<SurfaceModel>? surfaces,
        bool zip = true,
        string profile = "building")
    {
        Directory.CreateDirectory(outputDir);
        var result = new PackageResult { FolderPath = outputDir };

        string crsNote = bim.Anchors.CrsCode;
        string ifcPath = Path.Combine(outputDir, "asbuilt_ifc-lite.xml");
        IfcLiteExchange.ExportModel(ifcPath, bim, points, crsNote);
        result.Files.Add(ifcPath);

        string lxPath = Path.Combine(outputDir, "asbuilt_landxml.xml");
        LandXmlExchange.Export(lxPath, points, drawing, surfaces, profile, bim.Anchors);
        result.Files.Add(lxPath);

        if (surfaces is { Count: > 0 })
        {
            string dxfTin = Path.Combine(outputDir, "asbuilt_tin.dxf");
            DxfModelBridge.ExportTin(dxfTin, surfaces[0]);
            result.Files.Add(dxfTin);
        }

        if (bim.Solids.Count > 0)
        {
            string dxfSolids = Path.Combine(outputDir, "asbuilt_solids.dxf");
            DxfModelBridge.ExportSolids(dxfSolids, bim.Solids);
            result.Files.Add(dxfSolids);
        }

        var rows = QuantityScheduleService.Build(bim);
        string csv = Path.Combine(outputDir, "asbuilt_quantity.csv");
        File.WriteAllText(csv, QuantityScheduleService.ToCsv(rows), Encoding.UTF8);
        result.Files.Add(csv);

        string report = Path.Combine(outputDir, "asbuilt_report.txt");
        File.WriteAllText(report, QuantityScheduleService.ToTextReport(bim, rows), Encoding.UTF8);
        result.Files.Add(report);

        string crs = Path.Combine(outputDir, "asbuilt_crs_anchors.txt");
        File.WriteAllText(crs, FormatCrsAnchors(bim), Encoding.UTF8);
        result.Files.Add(crs);

        string levels = Path.Combine(outputDir, "asbuilt_levels.csv");
        File.WriteAllText(levels, FormatLevelsCsv(bim), Encoding.UTF8);
        result.Files.Add(levels);

        if (zip)
        {
            string zipPath = Path.Combine(
                Path.GetDirectoryName(outputDir) ?? outputDir,
                Path.GetFileName(outputDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) + ".zip");
            if (File.Exists(zipPath)) File.Delete(zipPath);
            ZipFile.CreateFromDirectory(outputDir, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
            result.ZipPath = zipPath;
        }

        return result;
    }

    private static string FormatCrsAnchors(BimLiteDocument bim)
    {
        var a = bim.Anchors;
        var sb = new StringBuilder();
        sb.AppendLine("GeoAPP CRS anchors (BIM-lite)");
        sb.AppendLine($"CRS={a.CrsCode}");
        sb.AppendLine($"HeightSystem={a.HeightSystem}");
        sb.AppendLine($"SurveyPoint.enabled={a.HasSurveyPoint}");
        sb.AppendLine($"SurveyPoint.E={a.SurveyEast}");
        sb.AppendLine($"SurveyPoint.N={a.SurveyNorth}");
        sb.AppendLine($"SurveyPoint.H={a.SurveyHeight}");
        sb.AppendLine($"ProjectBase.enabled={a.HasProjectBase}");
        sb.AppendLine($"ProjectBase.E={a.ProjectBaseEast}");
        sb.AppendLine($"ProjectBase.N={a.ProjectBaseNorth}");
        sb.AppendLine($"ProjectBase.H={a.ProjectBaseHeight}");
        sb.AppendLine($"ProjectBase.AngleDeg={a.ProjectBaseAngleDeg}");
        return sb.ToString();
    }

    private static string FormatLevelsCsv(BimLiteDocument bim)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id;Name;Elevation;IfcGlobalId");
        foreach (BimLevel l in bim.Levels.OrderBy(x => x.Elevation))
            sb.Append(l.Id).Append(';')
              .Append(l.Name.Replace(';', ',')).Append(';')
              .Append(l.Elevation.ToString("G17", System.Globalization.CultureInfo.InvariantCulture)).Append(';')
              .Append(l.IfcGlobalId ?? "").AppendLine();
        return sb.ToString();
    }
}
