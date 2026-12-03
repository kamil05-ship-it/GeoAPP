using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Exchange;

/// <summary>
/// Wymiana TurboMAP-compatible: pikiety TXT/CSV (jak wczytanie pikiet w TurboMAP),
/// paczka <c>.tmx</c> (współrzędne + warstwy + obiekty/działki) oraz detekcja natywnego <c>.kcd</c>
/// (bez parsowania — format zamknięty).
/// </summary>
public static class TurboMapExchange
{
    public const string FormatVersion = "1.0";
    public const string RootElementName = "TurboMapExchange";

    public enum DetectedKind
    {
        Unknown,
        TurboMapXml,
        PikietyText,
        NativeKcdUnsupported
    }

    public sealed class ImportResult
    {
        public DetectedKind Kind { get; set; }
        public List<SurveyPoint> Points { get; } = [];
        public List<DrawingLayer> Layers { get; } = [];
        public List<DrawingEntity> Entities { get; } = [];
        public List<DrawingParcel> Parcels { get; } = [];
        public ExchangeLossReport Loss { get; init; } = new();
        public string CrsCode { get; set; } = "";
        public string FormatNote { get; set; } = "";
    }

    /// <summary>Rozpoznaje rodzaj pliku wymiany TurboMAP po rozszerzeniu i treści.</summary>
    public static DetectedKind Detect(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return DetectedKind.Unknown;

        string ext = Path.GetExtension(filePath);
        if (ext.Equals(".kcd", StringComparison.OrdinalIgnoreCase))
            return DetectedKind.NativeKcdUnsupported;
        if (ext.Equals(".tmx", StringComparison.OrdinalIgnoreCase))
            return DetectedKind.TurboMapXml;

        string head = ReadHead(filePath, 4096);
        if (head.Contains("<" + RootElementName, StringComparison.OrdinalIgnoreCase))
            return DetectedKind.TurboMapXml;

        string trimmed = head.TrimStart();
        if (trimmed.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) &&
            trimmed.Contains(RootElementName, StringComparison.OrdinalIgnoreCase))
            return DetectedKind.TurboMapXml;

        if (LooksLikePikietyText(head))
            return DetectedKind.PikietyText;

        if (ext is ".txt" or ".csv" or ".dat" or ".pkt" or ".xy" or ".xyz")
            return DetectedKind.PikietyText;

        return DetectedKind.Unknown;
    }

    public static ImportResult Import(string filePath)
    {
        var loss = new ExchangeLossReport();
        var result = new ImportResult { Loss = loss };
        if (!File.Exists(filePath))
            throw new FileNotFoundException(filePath);

        DetectedKind kind = Detect(filePath);
        result.Kind = kind;

        switch (kind)
        {
            case DetectedKind.NativeKcdUnsupported:
                loss.AddSkipped(
                    "Natywny plik TurboMAP (.kcd) nie jest obsługiwany (format zamknięty). " +
                    "Wyeksportuj z TurboMAP pikiety TXT, DXF lub paczkę .tmx / GML.");
                result.FormatNote = "KCD — tylko detekcja";
                return result;

            case DetectedKind.TurboMapXml:
                return ImportTmx(filePath, result);

            case DetectedKind.PikietyText:
                return ImportPikiety(filePath, result);

            default:
                // Ostatnia szansa: spróbuj pikiet, potem TMX XML.
                try
                {
                    if (File.ReadAllText(filePath, Encoding.UTF8)
                            .Contains("<" + RootElementName, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Kind = DetectedKind.TurboMapXml;
                        return ImportTmx(filePath, result);
                    }
                }
                catch { /* ignore */ }

                result.Kind = DetectedKind.PikietyText;
                var pikietyTry = ImportPikiety(filePath, result);
                if (pikietyTry.Points.Count > 0)
                    return pikietyTry;

                result.Kind = DetectedKind.Unknown;
                loss.AddSkipped("Nie rozpoznano formatu TurboMAP (oczekiwano .tmx / pikiety TXT / .kcd).");
                return result;
        }
    }

    public static void Export(
        string filePath,
        IReadOnlyList<SurveyPoint> points,
        DrawingDocument drawing,
        bool alsoWriteCompanionPikiety = true)
    {
        string ext = Path.GetExtension(filePath);
        if (ext.Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".csv", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".dat", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".pkt", StringComparison.OrdinalIgnoreCase))
        {
            ExportPikiety(filePath, points, decimalComma: false, separator: ' ');
            return;
        }

        ExportTmx(filePath, points, drawing);

        if (alsoWriteCompanionPikiety)
        {
            string companion = Path.ChangeExtension(filePath, ".txt");
            if (!string.Equals(companion, filePath, StringComparison.OrdinalIgnoreCase))
                ExportPikiety(companion, points, decimalComma: false, separator: ' ');
        }
    }

    /// <summary>
    /// Eksport pikiet w układzie typowym dla TurboMAP: Nr X Y H Kod (spacja, kropka dziesiętna;
    /// opcjonalnie przecinek PL).
    /// </summary>
    public static void ExportPikiety(
        string filePath,
        IReadOnlyList<SurveyPoint> points,
        bool decimalComma = false,
        char separator = ' ')
    {
        using var w = new StreamWriter(filePath, false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        w.WriteLine("# TurboMAP pikiety (GeoAPP) — Nr X Y H Kod");
        w.WriteLine($"# Data: {DateTime.Now:yyyy-MM-dd HH:mm}");
        foreach (SurveyPoint p in points)
        {
            string x = FmtCoord(p.X, decimalComma);
            string y = FmtCoord(p.Y, decimalComma);
            string h = string.IsNullOrWhiteSpace(p.H) ? "0" : FmtCoord(p.H, decimalComma);
            string kod = string.IsNullOrWhiteSpace(p.Code) ? "-" : SanitizeToken(p.Code);
            w.WriteLine(string.Join(separator, SanitizeToken(p.Number), x, y, h, kod));
        }
    }

    public static void ExportTmx(
        string filePath,
        IReadOnlyList<SurveyPoint> points,
        DrawingDocument drawing)
    {
        var layersEl = new XElement("Layers");
        foreach (DrawingLayer layer in drawing.Layers.Where(l => !l.IsProjectPointsLayer))
        {
            layersEl.Add(new XElement("Layer",
                new XAttribute("id", layer.Id),
                new XAttribute("name", layer.Name ?? ""),
                new XAttribute("visible", layer.IsVisible ? "1" : "0"),
                new XAttribute("order", layer.DrawOrder.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("geometry", layer.GeometryKind.ToString()),
                new XAttribute("group", layer.GroupName ?? "")));
        }

        var pointsEl = new XElement("Points");
        foreach (SurveyPoint p in points)
        {
            pointsEl.Add(new XElement("Point",
                new XAttribute("nr", p.Number ?? ""),
                new XAttribute("x", Normalize(p.X)),
                new XAttribute("y", Normalize(p.Y)),
                new XAttribute("h", Normalize(p.H)),
                new XAttribute("kod", p.Code ?? "")));
        }

        var objectsEl = new XElement("Objects");
        foreach (DrawingEntity e in drawing.Entities)
        {
            var obj = new XElement("Object",
                new XAttribute("id", e.Id),
                new XAttribute("layer", e.LayerId ?? ""),
                new XAttribute("kind", e.Kind.ToString()),
                new XAttribute("code", e.ObjectCode ?? ""),
                new XAttribute("text", e.Text ?? ""),
                new XAttribute("symbol", e.SymbolCode ?? ""));
            if (e.Radius is double r)
                obj.SetAttributeValue("radius", r.ToString("G17", CultureInfo.InvariantCulture));
            if (e.RotationDeg != 0)
                obj.SetAttributeValue("rotation", e.RotationDeg.ToString("G17", CultureInfo.InvariantCulture));
            foreach (MapVertex v in e.Vertices)
            {
                obj.Add(new XElement("V",
                    new XAttribute("x", v.X.ToString("G17", CultureInfo.InvariantCulture)),
                    new XAttribute("y", v.Y.ToString("G17", CultureInfo.InvariantCulture))));
            }
            objectsEl.Add(obj);
        }

        var parcelsEl = new XElement("Parcels");
        foreach (DrawingParcel par in drawing.Parcels)
        {
            var pel = new XElement("Parcel",
                new XAttribute("nr", par.Number ?? ""),
                new XAttribute("layer", par.LayerId ?? ""));
            foreach (MapVertex v in par.Vertices)
            {
                pel.Add(new XElement("V",
                    new XAttribute("x", v.X.ToString("G17", CultureInfo.InvariantCulture)),
                    new XAttribute("y", v.Y.ToString("G17", CultureInfo.InvariantCulture))));
            }
            parcelsEl.Add(pel);
        }

        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(RootElementName,
                new XAttribute("version", FormatVersion),
                new XAttribute("generator", "GeoAPP"),
                new XAttribute("crs", string.IsNullOrWhiteSpace(drawing.CrsCode) ? "EPSG:2180" : drawing.CrsCode),
                new XComment("Wymiana TurboMAP-compatible: współrzędne / warstwy / obiekty / działki"),
                new XElement("Meta",
                    new XElement("ExportedAt", DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss")),
                    new XElement("Note", "Importuj w GeoAPP jako TurboMAP; pikiety TXT towarzyszące → TurboMAP Dane/pikiety")),
                layersEl,
                pointsEl,
                objectsEl,
                parcelsEl));

        doc.Save(filePath);
    }

    private static ImportResult ImportTmx(string filePath, ImportResult seed)
    {
        var loss = seed.Loss;
        try
        {
            XDocument doc = XDocument.Load(filePath);
            XElement? root = doc.Root;
            if (root is null || !root.Name.LocalName.Equals(RootElementName, StringComparison.OrdinalIgnoreCase))
            {
                loss.AddSkipped("Brak korzenia TurboMapExchange w pliku .tmx");
                return seed;
            }

            seed.CrsCode = root.Attribute("crs")?.Value ?? "";
            seed.FormatNote = "TMX " + (root.Attribute("version")?.Value ?? FormatVersion);

            foreach (XElement layer in root.Element("Layers")?.Elements("Layer") ?? [])
            {
                string name = layer.Attribute("name")?.Value ?? "Warstwa";
                if (string.IsNullOrWhiteSpace(name)) continue;
                var dl = new DrawingLayer
                {
                    Id = layer.Attribute("id")?.Value ?? Guid.NewGuid().ToString("N"),
                    Name = name,
                    IsVisible = layer.Attribute("visible")?.Value is not ("0" or "false" or "False"),
                    DrawOrder = int.TryParse(layer.Attribute("order")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ord) ? ord : 10,
                    GeometryKind = ParseGeometryKind(layer.Attribute("geometry")?.Value),
                    GroupName = NullIfEmpty(layer.Attribute("group")?.Value),
                    AllowsFreeGeometry = true
                };
                seed.Layers.Add(dl);
            }

            foreach (XElement pt in root.Element("Points")?.Elements("Point") ?? [])
            {
                string nr = pt.Attribute("nr")?.Value ?? $"P{seed.Points.Count + 1}";
                string x = pt.Attribute("x")?.Value ?? "";
                string y = pt.Attribute("y")?.Value ?? "";
                if (string.IsNullOrWhiteSpace(x) || string.IsNullOrWhiteSpace(y))
                {
                    loss.AddSkipped($"Point {nr}: brak X/Y");
                    continue;
                }
                seed.Points.Add(new SurveyPoint(
                    nr,
                    Normalize(x),
                    Normalize(y),
                    Normalize(pt.Attribute("h")?.Value ?? ""),
                    pt.Attribute("kod")?.Value ?? "",
                    string.IsNullOrWhiteSpace(seed.CrsCode) ? "EPSG:2180" : seed.CrsCode));
            }
            loss.PointsImported = seed.Points.Count;

            foreach (XElement obj in root.Element("Objects")?.Elements("Object") ?? [])
            {
                var verts = ParseVertices(obj);
                if (verts.Count == 0)
                {
                    loss.AddSkipped($"Object {obj.Attribute("id")?.Value}: brak wierzchołków");
                    continue;
                }
                DrawingEntityKind kind = ParseEntityKind(obj.Attribute("kind")?.Value);
                if (kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle && verts.Count < 3)
                {
                    loss.AddSkipped($"Object {obj.Attribute("id")?.Value}: za mało wierzchołków dla {kind}");
                    continue;
                }
                var entity = new DrawingEntity
                {
                    Id = obj.Attribute("id")?.Value ?? Guid.NewGuid().ToString("N"),
                    LayerId = obj.Attribute("layer")?.Value ?? "",
                    Kind = kind,
                    ObjectCode = NullIfEmpty(obj.Attribute("code")?.Value),
                    Text = NullIfEmpty(obj.Attribute("text")?.Value),
                    SymbolCode = NullIfEmpty(obj.Attribute("symbol")?.Value),
                    Vertices = verts
                };
                if (double.TryParse(obj.Attribute("radius")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double radius))
                    entity.Radius = radius;
                if (double.TryParse(obj.Attribute("rotation")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double rot))
                    entity.RotationDeg = rot;
                seed.Entities.Add(entity);
            }
            loss.EntitiesImported = seed.Entities.Count;

            foreach (XElement par in root.Element("Parcels")?.Elements("Parcel") ?? [])
            {
                var verts = ParseVertices(par);
                if (verts.Count < 3)
                {
                    loss.AddSkipped($"Parcel {par.Attribute("nr")?.Value}: <3 wierzchołków");
                    continue;
                }
                seed.Parcels.Add(new DrawingParcel
                {
                    Number = par.Attribute("nr")?.Value ?? $"D{seed.Parcels.Count + 1}",
                    LayerId = par.Attribute("layer")?.Value ?? "",
                    Vertices = verts
                });
            }
            loss.ParcelsImported = seed.Parcels.Count;
        }
        catch (Exception ex)
        {
            loss.AddSkipped("Błąd odczytu TMX: " + ex.Message);
        }

        return seed;
    }

    private static ImportResult ImportPikiety(string filePath, ImportResult seed)
    {
        var loss = seed.Loss;
        seed.FormatNote = "Pikiety TXT/CSV (TurboMAP)";
        string[] lines;
        try
        {
            lines = File.ReadAllLines(filePath, DetectEncoding(filePath));
        }
        catch (Exception ex)
        {
            loss.AddSkipped("Nie można odczytać pikiet: " + ex.Message);
            return seed;
        }

        int lineNo = 0;
        foreach (string raw in lines)
        {
            lineNo++;
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#') || line.StartsWith('*') || line.StartsWith(';') ||
                line.StartsWith("//", StringComparison.Ordinal))
                continue;
            // Nagłówki typu Nr;X;Y
            if (IsHeaderLine(line)) continue;

            if (!TryParsePikietaLine(line, out string nr, out string x, out string y, out string h, out string kod))
            {
                loss.AddSkipped($"Wiersz {lineNo}: nieparsowalny");
                continue;
            }

            seed.Points.Add(new SurveyPoint(nr, x, y, h, kod));
        }

        loss.PointsImported = seed.Points.Count;
        if (seed.Points.Count == 0)
            loss.AddSkipped("Brak poprawnych wierszy pikiet (oczekiwano Nr X Y [H] [Kod]).");
        return seed;
    }

    internal static bool TryParsePikietaLine(
        string line,
        out string nr,
        out string x,
        out string y,
        out string h,
        out string kod)
    {
        nr = x = y = h = kod = "";
        char sep = DetectSeparator(line);
        string[] parts = SplitRespectingQuotes(line, sep)
            .Select(p => p.Trim().Trim('"'))
            .Where(p => p.Length > 0)
            .ToArray();
        if (parts.Length < 3) return false;

        // Warianty: Nr X Y [H] [Kod]  albo  X Y Nr  — wymuszamy Nr jako nie-liczbę lub pierwszą kolumnę.
        int iNr = 0, iX = 1, iY = 2, iH = 3, iKod = 4;
        if (parts.Length >= 3 && LooksNumeric(parts[0]) && LooksNumeric(parts[1]) && !LooksNumeric(parts[2]))
        {
            // X Y Nr
            iX = 0; iY = 1; iNr = 2; iH = 3; iKod = 4;
        }

        nr = parts[iNr];
        if (!TryNormalizeCoord(parts[iX], out x) || !TryNormalizeCoord(parts[iY], out y))
            return false;
        if (parts.Length > iH && TryNormalizeCoord(parts[iH], out string hh))
            h = hh;
        else
            h = "";
        if (parts.Length > iKod)
            kod = parts[iKod];
        else if (parts.Length > iH && !TryNormalizeCoord(parts[iH], out _))
            kod = parts[iH]; // Nr X Y Kod bez H
        return !string.IsNullOrWhiteSpace(nr);
    }

    private static bool LooksLikePikietyText(string head)
    {
        int ok = 0, lines = 0;
        foreach (string raw in head.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith('*') || line.StartsWith(';'))
                continue;
            if (line.StartsWith('<')) return false;
            lines++;
            if (IsHeaderLine(line)) continue;
            if (TryParsePikietaLine(line, out _, out _, out _, out _, out _))
                ok++;
            if (lines >= 8) break;
        }
        return ok >= 2 || (ok >= 1 && lines <= 3);
    }

    private static bool IsHeaderLine(string line)
    {
        string lower = line.ToLowerInvariant();
        return lower.Contains("nr") && (lower.Contains("x") && lower.Contains("y")) &&
               !LooksNumeric(SplitRespectingQuotes(line, DetectSeparator(line)).FirstOrDefault() ?? "");
    }

    private static char DetectSeparator(string line)
    {
        int semis = line.Count(c => c == ';');
        int commas = line.Count(c => c == ',');
        int tabs = line.Count(c => c == '\t');
        // Przecinek jako separator tylko gdy nie wygląda na PL decimal w współrzędnych (wiele pól).
        if (tabs > 0) return '\t';
        if (semis >= 2) return ';';
        if (commas >= 3 && !line.Contains(' ') && !line.Contains('\t')) return ',';
        return ' ';
    }

    private static IEnumerable<string> SplitRespectingQuotes(string line, char sep)
    {
        if (sep == ' ')
        {
            var sb = new StringBuilder();
            bool inQ = false;
            foreach (char c in line)
            {
                if (c == '"') { inQ = !inQ; continue; }
                if (!inQ && char.IsWhiteSpace(c))
                {
                    if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
                    continue;
                }
                sb.Append(c);
            }
            if (sb.Length > 0) yield return sb.ToString();
            yield break;
        }

        var cur = new StringBuilder();
        bool q = false;
        foreach (char c in line)
        {
            if (c == '"') { q = !q; continue; }
            if (!q && c == sep)
            {
                yield return cur.ToString();
                cur.Clear();
                continue;
            }
            cur.Append(c);
        }
        yield return cur.ToString();
    }

    private static List<MapVertex> ParseVertices(XElement parent)
    {
        var list = new List<MapVertex>();
        foreach (XElement v in parent.Elements("V"))
        {
            if (!double.TryParse(Normalize(v.Attribute("x")?.Value ?? ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double x))
                continue;
            if (!double.TryParse(Normalize(v.Attribute("y")?.Value ?? ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
                continue;
            list.Add(new MapVertex(x, y));
        }
        return list;
    }

    private static DrawingEntityKind ParseEntityKind(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return DrawingEntityKind.Polyline;
        return Enum.TryParse(raw, true, out DrawingEntityKind k) ? k : DrawingEntityKind.Polyline;
    }

    private static DrawingGeometryKind ParseGeometryKind(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return DrawingGeometryKind.Mixed;
        return Enum.TryParse(raw, true, out DrawingGeometryKind k) ? k : DrawingGeometryKind.Mixed;
    }

    private static bool TryNormalizeCoord(string raw, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim().Replace(',', '.');
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            return false;
        normalized = v.ToString("G17", CultureInfo.InvariantCulture);
        return true;
    }

    private static bool LooksNumeric(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        string t = s.Trim().Replace(',', '.');
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    }

    private static string Normalize(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return "";
        return v.Trim().Replace(',', '.');
    }

    private static string FmtCoord(string raw, bool decimalComma)
    {
        string n = Normalize(raw);
        if (!double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            n = "0";
        else
            n = v.ToString("0.###", CultureInfo.InvariantCulture);
        return decimalComma ? n.Replace('.', ',') : n;
    }

    private static string SanitizeToken(string s) =>
        string.IsNullOrWhiteSpace(s) ? "-" : s.Trim().Replace(' ', '_');

    private static string? NullIfEmpty(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s;

    private static string ReadHead(string path, int maxBytes)
    {
        try
        {
            using var fs = File.OpenRead(path);
            int len = (int)Math.Min(maxBytes, fs.Length);
            var buf = new byte[len];
            _ = fs.Read(buf, 0, len);
            // Skip UTF-8 BOM
            int start = buf.Length >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF ? 3 : 0;
            return Encoding.UTF8.GetString(buf, start, buf.Length - start);
        }
        catch
        {
            return "";
        }
    }

    private static Encoding DetectEncoding(string path)
    {
        try
        {
            byte[] bom = new byte[3];
            using var fs = File.OpenRead(path);
            int n = fs.Read(bom, 0, 3);
            if (n >= 3 && bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF)
                return new UTF8Encoding(true);
        }
        catch { /* fall through */ }
        // TurboMAP / Windows PL często CP1250 — próbuj UTF-8 bez BOM jako domyślny;
        // wiersze z błędnymi znakami i tak przejdą przez parser liczb.
        return new UTF8Encoding(false);
    }
}
