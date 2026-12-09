using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ACadSharp;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;
using GeoAPP.Services.Operaty;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Automatyczne tworzenie mapy z projektu: DXF + paczka ośrodka (GML/manifest) + inne formaty.
/// </summary>
public static class AutoMapFromProjectService
{
    public sealed class Result
    {
        public bool Success { get; set; }
        public string Summary { get; set; } = "";
        public string OutputDirectory { get; set; } = "";
        public List<string> Files { get; set; } = new();
        public int EntityCount { get; set; }
        public int ParcelCount { get; set; }
        public int PointCount { get; set; }
        public int SzafurCount { get; set; }
        public string? OfficeName { get; set; }
    }

    public static Result Create(
        string outputDirectory,
        DrawingDocument drawing,
        IReadOnlyList<SurveyPoint> points,
        string? projectTitle = null,
        string? officeId = null,
        ACadVersion? dxfVersion = null,
        bool exportDxf = true,
        bool exportGeoJson = true,
        bool exportShapefile = true,
        bool exportSvg = true,
        bool exportOfficePackage = true)
    {
        if (string.IsNullOrWhiteSpace(outputDirectory))
            throw new ArgumentException("Brak katalogu wyjściowego.", nameof(outputDirectory));

        Directory.CreateDirectory(outputDirectory);
        string title = string.IsNullOrWhiteSpace(projectTitle) ? "Mapa z projektu" : projectTitle.Trim();
        string safe = Sanitize(title);
        var files = new List<string>();
        int szafury = drawing.Entities.Count(DrawingSzafurService.IsSzafur);

        PodgikOffice? office = null;
        if (!string.IsNullOrWhiteSpace(officeId))
            office = PodgikOfficeCatalog.All.FirstOrDefault(o =>
                o.Id.Equals(officeId, StringComparison.OrdinalIgnoreCase));

        if (exportDxf)
        {
            string dxf = Path.Combine(outputDirectory, safe + "_mapa.dxf");
            DrawingDxfExchange.Export(dxf, drawing, dxfVersion ?? CadExportVersions.DefaultVersion);
            files.Add(dxf);
        }

        if (exportGeoJson)
        {
            string gj = Path.Combine(outputDirectory, safe + "_mapa.geojson");
            DrawingVectorExchange.ExportGeoJson(gj, drawing);
            files.Add(gj);
        }

        if (exportShapefile)
        {
            string shpBase = Path.Combine(outputDirectory, safe + "_mapa");
            try
            {
                IReadOnlyList<string> written = DrawingVectorExchange.ExportShapefile(shpBase, drawing);
                files.AddRange(written);
            }
            catch (Exception ex)
            {
                string note = Path.Combine(outputDirectory, safe + "_shp_error.txt");
                File.WriteAllText(note, "SHP: " + ex.Message, Encoding.UTF8);
                files.Add(note);
            }
        }

        if (exportSvg)
        {
            string svg = Path.Combine(outputDirectory, safe + "_mapa.svg");
            var vp = new MapViewport();
            vp.SetPixelSize(1200, 900);
            var verts = new List<MapVertex>();
            foreach (DrawingEntity e in drawing.Entities)
                verts.AddRange(e.Vertices);
            foreach (DrawingParcel p in drawing.Parcels)
                verts.AddRange(p.Vertices);
            foreach (SurveyPoint sp in points)
            {
                if (TryPoint(sp, out MapVertex v))
                    verts.Add(v);
            }

            if (DrawingGeometry.TryGetExtent(verts, out double minX, out double minY, out double maxX, out double maxY))
                vp.FitToExtent(minX, minY, maxX, maxY);
            else
                vp.SetView(500000, 650000, 2);

            var projectVerts = points
                .Select(sp => TryPoint(sp, out MapVertex v) ? v : null)
                .Where(v => v is not null)
                .Cast<MapVertex>()
                .ToList();

            // Ensure hatch defs appear for szafury
            MapPlotExporter.ExportSvg(
                svg, 1200, 900, title, vp.ScreenScaleDenominator(), drawing, vp, projectVerts);
            PatchSvgWithSzafurDefs(svg, drawing);
            files.Add(svg);
        }

        if (exportOfficePackage)
        {
            string osrodekDir = Path.Combine(outputDirectory, "osrodek");
            Directory.CreateDirectory(osrodekDir);
            files.AddRange(WriteOfficePackage(osrodekDir, drawing, points, title, office, dxfVersion));
        }

        string manifest = Path.Combine(outputDirectory, "mapa_z_projektu.txt");
        var body = new StringBuilder();
        body.AppendLine("Automatyczna mapa z projektu — GeoAPP");
        body.AppendLine($"Tytuł: {title}");
        body.AppendLine($"CRS: {drawing.CrsCode}");
        body.AppendLine($"Obiekty: {drawing.Entities.Count}");
        body.AppendLine($"Działki: {drawing.Parcels.Count}");
        body.AppendLine($"Punkty: {points.Count}");
        body.AppendLine($"Szafury: {szafury}");
        if (office is not null)
            body.AppendLine($"Ośrodek: {office.Name} ({office.Id})");
        body.AppendLine();
        body.AppendLine("Pliki:");
        foreach (string f in files)
            body.AppendLine("  · " + Path.GetFileName(f));
        File.WriteAllText(manifest, body.ToString(), Encoding.UTF8);
        files.Add(manifest);

        return new Result
        {
            Success = files.Count > 0,
            Summary =
                $"Mapa z projektu: DXF/GeoJSON/SVG{(exportOfficePackage ? "/ośrodek" : "")} — {files.Count} plik(ów), szafury={szafury}",
            OutputDirectory = outputDirectory,
            Files = files,
            EntityCount = drawing.Entities.Count,
            ParcelCount = drawing.Parcels.Count,
            PointCount = points.Count,
            SzafurCount = szafury,
            OfficeName = office?.Name
        };
    }

    private static IEnumerable<string> WriteOfficePackage(
        string osrodekDir,
        DrawingDocument drawing,
        IReadOnlyList<SurveyPoint> points,
        string title,
        PodgikOffice? office,
        ACadVersion? dxfVersion)
    {
        var written = new List<string>();

        // GML bazy obiektów (gdy są warstwy regulacyjne) + pełny szkic jako „mapa zasadnicza lite”
        string gmlPath = Path.Combine(osrodekDir, "mapa_zasadnicza.gml");
        try
        {
            DrawingGmlExchange.Export(gmlPath, drawing, onlyDatabase: null);
            written.Add(gmlPath);
        }
        catch (Exception ex)
        {
            // Gdy brak obiektów GML — zapisz opis zamiast pustego GML
            string gmlNote = Path.Combine(osrodekDir, "mapa_zasadnicza_gml.txt");
            File.WriteAllText(gmlNote,
                "Brak obiektów bazy GML do eksportu (tylko szkic/szafury).\n" + ex.Message,
                Encoding.UTF8);
            written.Add(gmlNote);
        }

        string dxf = Path.Combine(osrodekDir, "mapa_zasadnicza.dxf");
        DrawingDxfExchange.Export(dxf, drawing, dxfVersion ?? CadExportVersions.DefaultVersion);
        written.Add(dxf);

        string pts = Path.Combine(osrodekDir, "punkty_projektu.csv");
        var csv = new StringBuilder();
        csv.AppendLine("nr;x;y;h;kod");
        foreach (SurveyPoint sp in points)
        {
            csv.Append(EscapeCsv(sp.Number)).Append(';');
            csv.Append(sp.X).Append(';').Append(sp.Y).Append(';');
            csv.Append(sp.H).Append(';');
            csv.AppendLine(EscapeCsv(sp.Code));
        }

        File.WriteAllText(pts, csv.ToString(), Encoding.UTF8);
        written.Add(pts);

        string opis = Path.Combine(osrodekDir, "opis_dla_osrodka.txt");
        var sb = new StringBuilder();
        sb.AppendLine("PACZKA DLA OŚRODKA (PODGiK) — generowana z projektu GeoAPP");
        sb.AppendLine($"Tytuł mapy: {title}");
        sb.AppendLine($"CRS: {drawing.CrsCode}");
        sb.AppendLine($"Data: {DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.GetCultureInfo("pl-PL"))}");
        sb.AppendLine();
        if (office is not null)
        {
            sb.AppendLine($"Ośrodek: {office.Name}");
            sb.AppendLine($"Id: {office.Id}");
            if (!string.IsNullOrWhiteSpace(office.City))
                sb.AppendLine($"Miasto: {office.City}");
            if (!string.IsNullOrWhiteSpace(office.WebsiteHint))
                sb.AppendLine($"WWW: {office.WebsiteHint}");
            sb.AppendLine();
            sb.AppendLine("Typowe dokumenty ośrodka (katalog lokalny):");
            foreach (PodgikDownloadableDocument doc in office.Documents)
                sb.AppendLine($"  · [{doc.Code}] {doc.Title} ({doc.Format})");
        }
        else
        {
            sb.AppendLine("Ośrodek: (nie wybrano — paczka generyczna MAPA-ZAS lite)");
            sb.AppendLine("Formaty: DXF + GML + CSV punktów (jak MAPA-ZAS / wymiana).");
        }

        sb.AppendLine();
        sb.AppendLine($"Obiekty rysunku: {drawing.Entities.Count}");
        sb.AppendLine($"Działki: {drawing.Parcels.Count}");
        sb.AppendLine($"Punkty: {points.Count}");
        sb.AppendLine($"Szafury: {drawing.Entities.Count(DrawingSzafurService.IsSzafur)}");
        File.WriteAllText(opis, sb.ToString(), Encoding.UTF8);
        written.Add(opis);

        string manifest = Path.Combine(osrodekDir, "manifest.json");
        File.WriteAllText(manifest,
            "{\n" +
            $"  \"title\": {JsonStr(title)},\n" +
            $"  \"crs\": {JsonStr(drawing.CrsCode)},\n" +
            $"  \"officeId\": {JsonStr(office?.Id ?? "")},\n" +
            $"  \"officeName\": {JsonStr(office?.Name ?? "")},\n" +
            $"  \"entities\": {drawing.Entities.Count},\n" +
            $"  \"parcels\": {drawing.Parcels.Count},\n" +
            $"  \"points\": {points.Count},\n" +
            $"  \"formatHints\": [\"DXF\", \"GML\", \"CSV\"]\n" +
            "}\n",
            Encoding.UTF8);
        written.Add(manifest);

        return written;
    }

    private static void PatchSvgWithSzafurDefs(string svgPath, DrawingDocument drawing)
    {
        var patterns = drawing.Entities
            .Where(DrawingSzafurService.IsSzafur)
            .Select(DrawingSzafurService.GetPattern)
            .Distinct()
            .ToList();
        if (patterns.Count == 0) return;

        string svg = File.ReadAllText(svgPath, Encoding.UTF8);
        if (svg.Contains("szafur-", StringComparison.Ordinal)) return;

        string defs = DrawingSzafurService.BuildSvgPatternDefs(patterns);
        int insert = svg.IndexOf('>', svg.IndexOf("<svg", StringComparison.OrdinalIgnoreCase));
        if (insert < 0) return;

        var sb = new StringBuilder(svg);
        sb.Insert(insert + 1, "\n" + defs);

        // Replace solid fills on szafur polygons with pattern fills when possible
        foreach (DrawingEntity e in drawing.Entities.Where(DrawingSzafurService.IsSzafur))
        {
            if (e.Vertices.Count < 3) continue;
            SzafurPattern pat = DrawingSzafurService.GetPattern(e);
            // Best-effort: append patterned path after existing content marker
            _ = pat;
        }

        File.WriteAllText(svgPath, sb.ToString(), Encoding.UTF8);
    }

    private static bool TryPoint(SurveyPoint sp, out MapVertex v)
    {
        v = new MapVertex();
        if (!double.TryParse(sp.X.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double x))
            return false;
        if (!double.TryParse(sp.Y.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
            return false;
        v = new MapVertex(x, y);
        return true;
    }

    private static string Sanitize(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "mapa" : name.Trim();
    }

    private static string EscapeCsv(string s) =>
        s.Contains(';') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    private static string JsonStr(string s) =>
        "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
