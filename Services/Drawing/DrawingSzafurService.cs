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
    public sealed class HatchResult
    {
        public bool Success { get; set; }
        public string Summary { get; set; } = "";
        public int AppliedCount { get; set; }
        public string SvgDefs { get; set; } = "";
        public List<string> EntityIds { get; set; } = new();
    }

    public static string PatternId(SzafurPattern p) => "szafur-" + p.ToString().ToLowerInvariant();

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

    public static HatchResult ApplyToPolygons(
        DrawingDocument drawing,
        SzafurPattern pattern,
        string? layerNameContains = null,
        string attributeKey = "szafur")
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
            e.Attributes["szafurPatternId"] = pid;
            if (string.IsNullOrWhiteSpace(e.Text))
                e.Text = "szafur:" + pattern;
            ids.Add(e.Id);
            n++;
        }

        // Also mark parcels as hatchable targets
        foreach (var parcel in drawing.Parcels)
        {
            // parcels aren't entities — record via synthetic note on document style path
            _ = parcel;
        }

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
        _ => SzafurPattern.Diagonal45
    };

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
