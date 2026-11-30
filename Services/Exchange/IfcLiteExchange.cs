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

/// <summary>IFC-lite XML (IfcSite/Building/Storey/CartesianPoint) → encje rysunku.</summary>
public static class IfcLiteExchange
{
    public sealed class ImportResult
    {
        public List<DrawingEntity> Entities { get; init; } = [];
        public List<SurveyPoint> Points { get; init; } = [];
        public ExchangeLossReport Loss { get; init; } = new();
        public string CrsAnchorNote { get; set; } = "";
    }

    public static ImportResult Import(string filePath)
    {
        var loss = new ExchangeLossReport();
        var result = new ImportResult { Loss = loss };
        XDocument doc = XDocument.Load(filePath);
        XElement? root = doc.Root;
        if (root is null) return result;

        var crsComment = root.Nodes().OfType<XComment>()
            .FirstOrDefault(c => c.Value.Contains("CRS", StringComparison.OrdinalIgnoreCase));
        if (crsComment is not null)
            result.CrsAnchorNote = crsComment.Value.Trim();

        foreach (XElement site in root.Descendants().Where(e => e.Name.LocalName.Equals("IfcSite", StringComparison.OrdinalIgnoreCase)))
        {
            string name = site.Attribute("Name")?.Value ?? site.Element("Name")?.Value ?? "Site";
            if (TryFootprint(site, out var verts))
            {
                result.Entities.Add(new DrawingEntity
                {
                    Kind = DrawingEntityKind.Polygon,
                    Text = name,
                    Vertices = verts,
                    ObjectCode = "IFC_SITE"
                });
            }
        }

        foreach (XElement bld in root.Descendants().Where(e => e.Name.LocalName.Equals("IfcBuilding", StringComparison.OrdinalIgnoreCase)))
        {
            string name = bld.Attribute("Name")?.Value ?? bld.Element("Name")?.Value ?? "Building";
            if (TryFootprint(bld, out var verts))
            {
                result.Entities.Add(new DrawingEntity
                {
                    Kind = DrawingEntityKind.Polygon,
                    Text = name,
                    Vertices = verts,
                    ObjectCode = "IFC_BUILDING"
                });
            }
            else
            {
                loss.AddSkipped($"IfcBuilding {name}: brak footprint");
            }
        }

        foreach (XElement pt in root.Descendants().Where(e => e.Name.LocalName.Equals("IfcCartesianPoint", StringComparison.OrdinalIgnoreCase)))
        {
            if (!TryCoords(pt, out double x, out double y, out double z))
            {
                loss.AddSkipped("IfcCartesianPoint: parse error");
                continue;
            }
            string id = pt.Attribute("id")?.Value ?? $"IFC_{result.Points.Count + 1}";
            result.Points.Add(new SurveyPoint(id, F(x), F(y), F(z), "IFC_PT"));
            result.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Point,
                Vertices = [new MapVertex(x, y)],
                Text = id,
                LinkedPointNumber = id
            });
        }

        loss.PointsImported = result.Points.Count;
        loss.EntitiesImported = result.Entities.Count;
        return result;
    }

    /// <summary>Eksport punktów jako IfcBuildingElementProxy (P2 stub).</summary>
    public static void ExportPoints(string filePath, IReadOnlyList<SurveyPoint> points, string crsNote = "EPSG:2180")
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine($"<!-- CRS anchor: {Esc(crsNote)} -->");
        sb.AppendLine("<IfcLiteExchange geoappVersion=\"0.7.0\">");
        sb.AppendLine("  <IfcSite Name=\"GeoAPP_Export\">");
        foreach (SurveyPoint p in points)
        {
            double.TryParse(N(p.X), NumberStyles.Float, CultureInfo.InvariantCulture, out double x);
            double.TryParse(N(p.Y), NumberStyles.Float, CultureInfo.InvariantCulture, out double y);
            double.TryParse(N(p.H), NumberStyles.Float, CultureInfo.InvariantCulture, out double z);
            sb.AppendLine("    <IfcBuildingElementProxy Name=\"Survey_" + Esc(p.Number) + "\">");
            sb.AppendLine("      <IfcCartesianPoint>" + F(x) + " " + F(y) + " " + F(z) + "</IfcCartesianPoint>");
            sb.AppendLine("      <Pset_GeoAPP.SurveyCode>" + Esc(p.Code ?? "") + "</Pset_GeoAPP.SurveyCode>");
            sb.AppendLine("    </IfcBuildingElementProxy>");
        }
        sb.AppendLine("  </IfcSite>");
        sb.AppendLine("</IfcLiteExchange>");
        File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
    }

    private static bool TryFootprint(XElement el, out List<MapVertex> verts)
    {
        verts = [];
        XElement? poly = el.Descendants().FirstOrDefault(e =>
            e.Name.LocalName.Contains("FootPrint", StringComparison.OrdinalIgnoreCase) ||
            e.Name.LocalName.Equals("Outline", StringComparison.OrdinalIgnoreCase));
        if (poly is null) return false;
        foreach (XElement c in poly.Descendants().Where(e => e.Name.LocalName.Contains("CartesianPoint", StringComparison.OrdinalIgnoreCase)))
        {
            if (TryCoords(c, out double x, out double y, out _))
                verts.Add(new MapVertex(x, y));
        }
        return verts.Count >= 3;
    }

    private static bool TryCoords(XElement pt, out double x, out double y, out double z)
    {
        x = y = z = 0;
        string raw = pt.Value.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            var coords = pt.Elements().FirstOrDefault(e => e.Name.LocalName.Contains("Coordinates", StringComparison.OrdinalIgnoreCase));
            raw = coords?.Value.Trim() ?? "";
        }
        var parts = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        bool ok = double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                  double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y);
        if (parts.Length >= 3)
            double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z);
        return ok;
    }

    private static string N(string? s) => (s ?? "0").Trim().Replace(',', '.');
    private static string F(double d) => d.ToString("G17", CultureInfo.InvariantCulture);
    private static string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? s;
}