using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Szafury / kreskowania ewMAPA-like lite na poligonach Rysowania
/// (SVG pattern + atrybuty encji — nie pełny AutoCAD HATCH).
/// </summary>
public static class DrawingSzafurService
{
    public const string AttrPattern = "szafur";
    public const string AttrPatternId = "szafurPatternId";

    public sealed class HatchResult
    {
        public bool Success { get; set; }
        public string Summary { get; set; } = "";
        public int AppliedCount { get; set; }
        public string SvgDefs { get; set; } = "";
        public List<string> EntityIds { get; set; } = new();
    }

    public sealed class PatternOption
    {
        public SzafurPattern Pattern { get; init; }
        public string Code { get; init; } = "";
        public string Label { get; init; } = "";
        public override string ToString() => Label;
    }

    public static IReadOnlyList<PatternOption> PatternOptions { get; } =
    [
        new() { Pattern = SzafurPattern.Solid, Code = "solid", Label = "Pełne" },
        new() { Pattern = SzafurPattern.Diagonal45, Code = "diagonal45", Label = "Ukośne 45°" },
        new() { Pattern = SzafurPattern.Diagonal135, Code = "diagonal135", Label = "Ukośne 135°" },
        new() { Pattern = SzafurPattern.CrossHatch, Code = "cross", Label = "Krzyżowe" },
        new() { Pattern = SzafurPattern.Dots, Code = "dots", Label = "Punktowe" },
        new() { Pattern = SzafurPattern.Horizontal, Code = "horizontal", Label = "Poziome" },
        new() { Pattern = SzafurPattern.Vertical, Code = "vertical", Label = "Pionowe" },
        new() { Pattern = SzafurPattern.Building, Code = "building", Label = "Budynek" },
        new() { Pattern = SzafurPattern.Pavement, Code = "pavement", Label = "Nawierzchnia" },
        new() { Pattern = SzafurPattern.Water, Code = "water", Label = "Woda" }
    ];

    public static string PatternId(SzafurPattern p) => "szafur-" + p.ToString().ToLowerInvariant();

    public static string DisplayLabel(SzafurPattern p) =>
        PatternOptions.FirstOrDefault(o => o.Pattern == p)?.Label ?? p.ToString();

    /// <summary>
    /// SHP/GeoJSON field names that carry pattern (DBF ≤10 znaków → <c>szafur_id</c>).
    /// </summary>
    public const string ShpFieldPattern = "szafur";
    public const string ShpFieldPatternId = "szafur_id";

    /// <summary>
    /// Fragmenty nazw warstw/plików typowe dla EWMAPA szrafur, EWS oraz GeoAPP „Szafury/Szafurami”.
    /// </summary>
    private static readonly string[] SourceNameFragments =
    [
        "SZAFURAMI", "SZRAFURAMI", "SZRAFUR", "SZAFUR", "SZRAF",
        "HATCHING", "HATCH", "KRESKOW", "WYPELN", "WYPEŁN", "WYPELNIE", "WYPEŁNIEN"
    ];

    private static readonly string[] PatternFieldNames =
    [
        AttrPattern, ShpFieldPattern, "szrafura", "szrafury", "wzor", "wzór", "pattern", "hatch",
        "typ_szraf", "typszraf", "typ_szafur"
    ];

    private static readonly string[] PatternIdFieldNames =
    [
        AttrPatternId, ShpFieldPatternId, "szafurpat", "szfr_patid", "pattern_id", "wzor_id"
    ];

    public static bool IsSzafur(DrawingEntity entity) =>
        entity.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle &&
        (entity.Attributes.ContainsKey(AttrPattern) || entity.Attributes.ContainsKey(AttrPatternId));

    /// <summary>
    /// Czy nazwa warstwy / pliku SHP wygląda na szrafurę (EWMAPA/EWS/GeoAPP).
    /// </summary>
    public static bool LooksLikeSzafurLayer(string? layerOrFileName)
    {
        if (string.IsNullOrWhiteSpace(layerOrFileName)) return false;
        string n = NormalizeToken(layerOrFileName);
        if (n is "SZAFURY" or "SZRAFURY" or "SZAFURA" or "SZRAFURA" or "SZAFURAMI" or "SZRAFURAMI")
            return true;
        foreach (string frag in SourceNameFragments)
        {
            if (n.Contains(NormalizeToken(frag), StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Detekcja szafury przy imporcie wektorowym: jawne pola, tekst, albo heurystyka warstwy/pliku.
    /// Nie traktuje <c>kind=Parcel</c> jako szafury.
    /// </summary>
    public static bool TryDetectSzafurFromImport(
        string? sourceLayer,
        string? sourcePathOrBaseName,
        IReadOnlyDictionary<string, string>? fields,
        string? featureNameOrText,
        out SzafurPattern pattern)
    {
        pattern = SzafurPattern.Diagonal45;
        if (fields is not null &&
            TryGetField(fields, "kind", out string? kind) &&
            string.Equals(kind, "Parcel", StringComparison.OrdinalIgnoreCase))
            return false;

        if (fields is not null && TryReadPatternFromFields(fields, out pattern))
            return true;

        if (!string.IsNullOrWhiteSpace(featureNameOrText))
        {
            string t = featureNameOrText.Trim();
            if (t.StartsWith("szafur:", StringComparison.OrdinalIgnoreCase))
            {
                pattern = ParsePattern(t["szafur:".Length..]);
                return true;
            }
        }

        // EWMAPA/EWS: często sama nazwa warstwy/pliku SHP (Szrafury, Szafurami, …) bez pól wzoru.
        if (LooksLikeSzafurLayer(sourceLayer) ||
            LooksLikeSzafurLayer(sourcePathOrBaseName) ||
            LooksLikeSzafurLayer(PathFileBase(sourcePathOrBaseName)))
        {
            pattern = SzafurPattern.Diagonal45;
            if (IsKnownPatternToken(featureNameOrText))
                pattern = ParsePattern(featureNameOrText!);
            return true;
        }

        return false;
    }

    private static bool TryReadPatternFromFields(
        IReadOnlyDictionary<string, string> fields, out SzafurPattern pattern)
    {
        pattern = SzafurPattern.Diagonal45;
        foreach (string key in PatternFieldNames)
        {
            if (!TryGetField(fields, key, out string? raw) || string.IsNullOrWhiteSpace(raw))
                continue;
            if (LooksLikeSzafurLayer(raw) && !IsKnownPatternToken(raw))
            {
                pattern = SzafurPattern.Diagonal45;
                return true;
            }

            pattern = ParsePattern(raw);
            return true;
        }

        foreach (string key in PatternIdFieldNames)
        {
            if (!TryGetField(fields, key, out string? raw) || string.IsNullOrWhiteSpace(raw))
                continue;
            string token = raw.Trim();
            if (token.StartsWith("szafur-", StringComparison.OrdinalIgnoreCase))
                token = token["szafur-".Length..];
            pattern = ParsePattern(token);
            return true;
        }

        return false;
    }

    private static bool IsKnownPatternToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        string t = token.Trim();
        if (t.StartsWith("szafur:", StringComparison.OrdinalIgnoreCase))
            t = t["szafur:".Length..];
        if (t.StartsWith("szafur-", StringComparison.OrdinalIgnoreCase))
            t = t["szafur-".Length..];
        return PatternOptions.Any(o =>
            o.Code.Equals(t, StringComparison.OrdinalIgnoreCase) ||
            o.Label.Equals(t, StringComparison.OrdinalIgnoreCase) ||
            o.Pattern.ToString().Equals(t, StringComparison.OrdinalIgnoreCase));
    }

    private static bool TryGetField(
        IReadOnlyDictionary<string, string> fields, string name, out string? value)
    {
        foreach (var kv in fields)
        {
            if (kv.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = kv.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static string NormalizeToken(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.Trim().ToUpperInvariant())
        {
            sb.Append(c switch
            {
                'Ą' => 'A',
                'Ć' => 'C',
                'Ę' => 'E',
                'Ł' => 'L',
                'Ń' => 'N',
                'Ó' => 'O',
                'Ś' => 'S',
                'Ź' or 'Ż' => 'Z',
                _ => c
            });
        }

        return sb.ToString();
    }

    private static string? PathFileBase(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName)) return null;
        try
        {
            string name = System.IO.Path.GetFileNameWithoutExtension(pathOrName);
            return string.IsNullOrWhiteSpace(name) ? pathOrName : name;
        }
        catch
        {
            return pathOrName;
        }
    }

    public static SzafurPattern GetPattern(DrawingEntity entity)
    {
        if (entity.Attributes.TryGetValue(AttrPattern, out string? name))
            return ParsePattern(name);
        if (entity.Attributes.TryGetValue(AttrPatternId, out string? pid) &&
            pid.StartsWith("szafur-", StringComparison.OrdinalIgnoreCase))
            return ParsePattern(pid["szafur-".Length..]);
        return SzafurPattern.Diagonal45;
    }

    public static void SetPattern(DrawingEntity entity, SzafurPattern pattern)
    {
        entity.Attributes[AttrPattern] = pattern.ToString();
        entity.Attributes[AttrPatternId] = PatternId(pattern);
        if (string.IsNullOrWhiteSpace(entity.Text) ||
            entity.Text.StartsWith("szafur:", StringComparison.OrdinalIgnoreCase))
            entity.Text = "szafur:" + pattern;
    }

    public static void ClearPattern(DrawingEntity entity)
    {
        entity.Attributes.Remove(AttrPattern);
        entity.Attributes.Remove(AttrPatternId);
        if (entity.Text is not null &&
            entity.Text.StartsWith("szafur:", StringComparison.OrdinalIgnoreCase))
            entity.Text = null;
    }

    public static DrawingEntity CreateEntity(
        string layerId,
        IReadOnlyList<MapVertex> vertices,
        SzafurPattern pattern)
    {
        var entity = new DrawingEntity
        {
            LayerId = layerId,
            Kind = DrawingEntityKind.Polygon,
            Vertices = vertices.Select(v => v.Clone()).ToList()
        };
        SetPattern(entity, pattern);
        return entity;
    }

    public static HatchResult ApplyToPolygons(
        DrawingDocument drawing,
        SzafurPattern pattern,
        string? layerNameContains = null,
        string attributeKey = AttrPattern)
    {
        string pid = PatternId(pattern);
        int n = 0;
        var ids = new List<string>();
        foreach (var e in drawing.Entities.Where(x =>
                     x.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle &&
                     x.Vertices.Count >= 3))
        {
            if (!string.IsNullOrWhiteSpace(layerNameContains))
            {
                string layer = drawing.Layers.FirstOrDefault(l => l.Id == e.LayerId)?.Name ?? "";
                if (!layer.Contains(layerNameContains, StringComparison.OrdinalIgnoreCase))
                    continue;
            }

            e.Attributes[attributeKey] = pattern.ToString();
            e.Attributes[AttrPatternId] = pid;
            if (string.IsNullOrWhiteSpace(e.Text) ||
                e.Text.StartsWith("szafur:", StringComparison.OrdinalIgnoreCase))
                e.Text = "szafur:" + pattern;
            ids.Add(e.Id);
            n++;
        }

        foreach (var parcel in drawing.Parcels)
            _ = parcel;

        return new HatchResult
        {
            Success = n > 0 || drawing.Parcels.Count > 0,
            Summary = n > 0
                ? $"Szafury {pattern}: {n} poligon(ów)"
                : $"Szafury {pattern}: brak poligonów (parcels={drawing.Parcels.Count})",
            AppliedCount = n,
            SvgDefs = BuildSvgPatternDefs([pattern]),
            EntityIds = ids
        };
    }

    public static HatchResult ApplyToSelected(DrawingDocument drawing, SzafurPattern pattern)
    {
        int n = 0;
        var ids = new List<string>();
        foreach (DrawingEntity e in drawing.Entities.Where(x =>
                     x.IsSelected &&
                     x.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle &&
                     x.Vertices.Count >= 3))
        {
            SetPattern(e, pattern);
            ids.Add(e.Id);
            n++;
        }

        return new HatchResult
        {
            Success = n > 0,
            Summary = n > 0
                ? $"Edycja szafury → {DisplayLabel(pattern)}: {n} obiekt(ów)"
                : "Zaznacz poligon/prostokąt, aby edytować szafurę.",
            AppliedCount = n,
            SvgDefs = BuildSvgPatternDefs([pattern]),
            EntityIds = ids
        };
    }

    public static int ClearSelected(DrawingDocument drawing)
    {
        int n = 0;
        foreach (DrawingEntity e in drawing.Entities.Where(x => x.IsSelected && IsSzafur(x)))
        {
            ClearPattern(e);
            n++;
        }

        return n;
    }

    public static bool TryFindNearestVertex(
        DrawingEntity entity,
        MapVertex world,
        double tolerance,
        out int index,
        out MapVertex vertex)
    {
        index = -1;
        vertex = new MapVertex();
        if (entity.Vertices.Count == 0) return false;
        double best = tolerance;
        for (int i = 0; i < entity.Vertices.Count; i++)
        {
            double d = DrawingGeometry.Distance(world, entity.Vertices[i]);
            if (d <= best)
            {
                best = d;
                index = i;
                vertex = entity.Vertices[i];
            }
        }

        return index >= 0;
    }

    public static bool MoveVertex(DrawingEntity entity, int index, MapVertex world)
    {
        if (index < 0 || index >= entity.Vertices.Count) return false;
        entity.Vertices[index].X = world.X;
        entity.Vertices[index].Y = world.Y;
        return true;
    }

    /// <summary>Linie kreskowania w układzie świata (do canvas / clip).</summary>
    public static IEnumerable<(MapVertex A, MapVertex B)> EnumerateHatchSegments(
        IReadOnlyList<MapVertex> ring,
        SzafurPattern pattern,
        double spacing = 2.5)
    {
        if (ring.Count < 3 || pattern == SzafurPattern.Solid)
            yield break;

        double minX = ring.Min(v => v.X), maxX = ring.Max(v => v.X);
        double minY = ring.Min(v => v.Y), maxY = ring.Max(v => v.Y);
        double pad = spacing * 2;
        minX -= pad; maxX += pad; minY -= pad; maxY += pad;
        spacing = Math.Max(0.4, spacing);

        switch (pattern)
        {
            case SzafurPattern.Diagonal45:
            case SzafurPattern.Building:
                foreach (var seg in DiagonalSegments(minX, minY, maxX, maxY, spacing, ascending: false))
                foreach (var clipped in ClipSegmentToPolygon(seg.A, seg.B, ring))
                    yield return clipped;
                break;
            case SzafurPattern.Diagonal135:
                foreach (var seg in DiagonalSegments(minX, minY, maxX, maxY, spacing, ascending: true))
                foreach (var clipped in ClipSegmentToPolygon(seg.A, seg.B, ring))
                    yield return clipped;
                break;
            case SzafurPattern.CrossHatch:
            case SzafurPattern.Pavement:
                foreach (var seg in DiagonalSegments(minX, minY, maxX, maxY, spacing, ascending: false))
                foreach (var clipped in ClipSegmentToPolygon(seg.A, seg.B, ring))
                    yield return clipped;
                foreach (var seg in DiagonalSegments(minX, minY, maxX, maxY, spacing, ascending: true))
                foreach (var clipped in ClipSegmentToPolygon(seg.A, seg.B, ring))
                    yield return clipped;
                break;
            case SzafurPattern.Horizontal:
            case SzafurPattern.Water:
                for (double y = minY; y <= maxY + 1e-9; y += spacing)
                foreach (var clipped in ClipSegmentToPolygon(new MapVertex(minX, y), new MapVertex(maxX, y), ring))
                    yield return clipped;
                break;
            case SzafurPattern.Vertical:
                for (double x = minX; x <= maxX + 1e-9; x += spacing)
                foreach (var clipped in ClipSegmentToPolygon(new MapVertex(x, minY), new MapVertex(x, maxY), ring))
                    yield return clipped;
                break;
            case SzafurPattern.Dots:
                for (double y = minY; y <= maxY + 1e-9; y += spacing)
                for (double x = minX; x <= maxX + 1e-9; x += spacing)
                {
                    if (!PointInPolygon(new MapVertex(x, y), ring)) continue;
                    yield return (new MapVertex(x - spacing * 0.15, y), new MapVertex(x + spacing * 0.15, y));
                }
                break;
        }
    }

    public static string BuildSvgPatternDefs(IEnumerable<SzafurPattern>? patterns = null)
    {
        var list = (patterns ?? Enum.GetValues<SzafurPattern>()).Distinct().ToList();
        var sb = new StringBuilder();
        sb.AppendLine("<defs>");
        foreach (var p in list)
            sb.AppendLine(SvgPattern(p));
        sb.AppendLine("</defs>");
        return sb.ToString();
    }

    /// <summary>Renderuje wypełnienie SVG dla pierścienia z wybraną szafurą.</summary>
    public static string PolygonFillSvg(
        IReadOnlyList<MapVertex> ring,
        SzafurPattern pattern,
        Func<double, double> tx,
        Func<double, double> ty,
        string stroke = "#333",
        double strokeWidth = 1.2)
    {
        if (ring.Count < 3) return "";
        var d = new StringBuilder("M");
        for (int i = 0; i < ring.Count; i++)
        {
            d.Append(i == 0 ? "" : " L");
            d.Append(Inv(tx(ring[i].X))).Append(' ').Append(Inv(ty(ring[i].Y)));
        }
        d.Append(" Z");
        string fill = $"url(#{PatternId(pattern)})";
        return $"<path d=\"{d}\" fill=\"{fill}\" stroke=\"{stroke}\" stroke-width=\"{strokeWidth.ToString(CultureInfo.InvariantCulture)}\"/>";
    }

    public static SzafurPattern ParsePattern(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "solid" => SzafurPattern.Solid,
        "diagonal45" or "diag45" or "ansi31" => SzafurPattern.Diagonal45,
        "diagonal135" or "diag135" => SzafurPattern.Diagonal135,
        "cross" or "crosshatch" => SzafurPattern.CrossHatch,
        "dots" or "punkt" => SzafurPattern.Dots,
        "horizontal" or "poziome" => SzafurPattern.Horizontal,
        "vertical" or "pionowe" => SzafurPattern.Vertical,
        "building" or "budynek" => SzafurPattern.Building,
        "pavement" or "nawierzchnia" => SzafurPattern.Pavement,
        "water" or "woda" => SzafurPattern.Water,
        _ => Enum.TryParse(name, true, out SzafurPattern p) ? p : SzafurPattern.Diagonal45
    };

    public static bool PointInPolygon(MapVertex p, IReadOnlyList<MapVertex> ring)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            MapVertex a = ring[i], b = ring[j];
            bool intersect = ((a.Y > p.Y) != (b.Y > p.Y)) &&
                             (p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y + 1e-18) + a.X);
            if (intersect) inside = !inside;
        }

        return inside;
    }

    private static IEnumerable<(MapVertex A, MapVertex B)> DiagonalSegments(
        double minX, double minY, double maxX, double maxY, double spacing, bool ascending)
    {
        // Parametrize by x+y or x-y
        double minP = ascending ? minX + minY : minX - maxY;
        double maxP = ascending ? maxX + maxY : maxX - minY;
        double span = Math.Max(maxX - minX, maxY - minY) * 2 + spacing;
        for (double p = minP - spacing; p <= maxP + spacing; p += spacing)
        {
            if (ascending)
            {
                // y = p - x
                yield return (new MapVertex(minX - span, p - (minX - span)),
                    new MapVertex(maxX + span, p - (maxX + span)));
            }
            else
            {
                // y = x - p  (from x - y = p)
                yield return (new MapVertex(minX - span, (minX - span) - p),
                    new MapVertex(maxX + span, (maxX + span) - p));
            }
        }
    }

    private static IEnumerable<(MapVertex A, MapVertex B)> ClipSegmentToPolygon(
        MapVertex a, MapVertex b, IReadOnlyList<MapVertex> ring)
    {
        // Sample the segment; emit contiguous inside runs as short segments
        const int samples = 48;
        MapVertex? runStart = null;
        MapVertex? prev = null;
        for (int i = 0; i <= samples; i++)
        {
            double t = i / (double)samples;
            var pt = new MapVertex(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
            bool inside = PointInPolygon(pt, ring);
            if (inside)
            {
                runStart ??= pt;
                prev = pt;
            }
            else if (runStart is MapVertex rs && prev is MapVertex pe)
            {
                if (DrawingGeometry.Distance(rs, pe) > 1e-6)
                    yield return (rs, pe);
                runStart = null;
                prev = null;
            }
        }

        if (runStart is MapVertex rs2 && prev is MapVertex pe2 &&
            DrawingGeometry.Distance(rs2, pe2) > 1e-6)
            yield return (rs2, pe2);
    }

    private static string SvgPattern(SzafurPattern p) => p switch
    {
        SzafurPattern.Solid =>
            $"<pattern id=\"{PatternId(p)}\" patternUnits=\"userSpaceOnUse\" width=\"8\" height=\"8\"><rect width=\"8\" height=\"8\" fill=\"#cfd8dc\"/></pattern>",
        SzafurPattern.Diagonal45 =>
            $"<pattern id=\"{PatternId(p)}\" patternUnits=\"userSpaceOnUse\" width=\"8\" height=\"8\"><path d=\"M0,8 L8,0\" stroke=\"#455a64\" stroke-width=\"1\"/></pattern>",
        SzafurPattern.Diagonal135 =>
            $"<pattern id=\"{PatternId(p)}\" patternUnits=\"userSpaceOnUse\" width=\"8\" height=\"8\"><path d=\"M0,0 L8,8\" stroke=\"#455a64\" stroke-width=\"1\"/></pattern>",
        SzafurPattern.CrossHatch =>
            $"<pattern id=\"{PatternId(p)}\" patternUnits=\"userSpaceOnUse\" width=\"8\" height=\"8\"><path d=\"M0,8 L8,0 M0,0 L8,8\" stroke=\"#546e7a\" stroke-width=\"1\"/></pattern>",
        SzafurPattern.Dots =>
            $"<pattern id=\"{PatternId(p)}\" patternUnits=\"userSpaceOnUse\" width=\"6\" height=\"6\"><circle cx=\"2\" cy=\"2\" r=\"1\" fill=\"#607d8b\"/></pattern>",
        SzafurPattern.Horizontal =>
            $"<pattern id=\"{PatternId(p)}\" patternUnits=\"userSpaceOnUse\" width=\"8\" height=\"6\"><path d=\"M0,3 H8\" stroke=\"#455a64\" stroke-width=\"1\"/></pattern>",
        SzafurPattern.Vertical =>
            $"<pattern id=\"{PatternId(p)}\" patternUnits=\"userSpaceOnUse\" width=\"6\" height=\"8\"><path d=\"M3,0 V8\" stroke=\"#455a64\" stroke-width=\"1\"/></pattern>",
        SzafurPattern.Building =>
            $"<pattern id=\"{PatternId(p)}\" patternUnits=\"userSpaceOnUse\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\" fill=\"#eceff1\"/><path d=\"M0,10 L10,0\" stroke=\"#37474f\" stroke-width=\"1.2\"/></pattern>",
        SzafurPattern.Pavement =>
            $"<pattern id=\"{PatternId(p)}\" patternUnits=\"userSpaceOnUse\" width=\"12\" height=\"6\"><path d=\"M0,3 H12 M6,0 V6\" stroke=\"#78909c\" stroke-width=\"0.8\"/></pattern>",
        SzafurPattern.Water =>
            $"<pattern id=\"{PatternId(p)}\" patternUnits=\"userSpaceOnUse\" width=\"12\" height=\"8\"><path d=\"M0,4 Q3,1 6,4 T12,4\" fill=\"none\" stroke=\"#0288d1\" stroke-width=\"1\"/></pattern>",
        _ => $"<pattern id=\"{PatternId(p)}\" patternUnits=\"userSpaceOnUse\" width=\"8\" height=\"8\"><rect width=\"8\" height=\"8\" fill=\"#eee\"/></pattern>"
    };

    private static string Inv(double v) => v.ToString("F2", CultureInfo.InvariantCulture);
}
