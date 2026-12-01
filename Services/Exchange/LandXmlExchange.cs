using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Exchange;
using GeoAPP.Models.Modeling;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Exchange;

/// <summary>LandXML lite: punkty, działki, osie, TIN — import/export z raportem strat.</summary>
public static class LandXmlExchange
{
    public sealed class ImportResult
    {
        public List<SurveyPoint> Points { get; init; } = [];
        public List<DrawingParcel> Parcels { get; init; } = [];
        public List<DrawingEntity> Alignments { get; init; } = [];
        public List<SurfaceModel> Surfaces { get; init; } = [];
        public ExchangeLossReport Loss { get; init; } = new();
        public string CrsNote { get; set; } = "";
        public CrsAnchorSet Anchors { get; init; } = new();
    }

    public static ImportResult Import(string filePath)
    {
        var loss = new ExchangeLossReport();
        var result = new ImportResult { Loss = loss };
        if (!File.Exists(filePath))
            throw new FileNotFoundException(filePath);

        XDocument doc;
        try { doc = XDocument.Load(filePath); }
        catch (Exception ex)
        {
            loss.AddSkipped("Nie można wczytać XML: " + ex.Message);
            return result;
        }

        XElement? root = doc.Root;
        if (root is null) return result;
        XNamespace ns = root.Name.Namespace;

        foreach (XElement pt in root.Descendants(ns + "CgPoint"))
        {
            string name = pt.Attribute("name")?.Value ?? $"P{result.Points.Count + 1}";
            string code = pt.Attribute("code")?.Value ?? "";
            if (!TryParseTriplet(pt.Value, out double x, out double y, out double z))
            {
                loss.AddSkipped($"CgPoint {name}: błędne współrzędne");
                continue;
            }
            if (code.Equals("CRS_SURVEY", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("SURVEY_POINT", StringComparison.OrdinalIgnoreCase))
            {
                result.Anchors.HasSurveyPoint = true;
                result.Anchors.SurveyEast = x;
                result.Anchors.SurveyNorth = y;
                result.Anchors.SurveyHeight = z;
            }
            else if (code.Equals("CRS_PBP", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("PROJECT_BASE", StringComparison.OrdinalIgnoreCase))
            {
                result.Anchors.HasProjectBase = true;
                result.Anchors.ProjectBaseEast = x;
                result.Anchors.ProjectBaseNorth = y;
                result.Anchors.ProjectBaseHeight = z;
            }
            result.Points.Add(new SurveyPoint(name, Fmt(x), Fmt(y), Fmt(z), code));
        }
        loss.PointsImported = result.Points.Count;

        foreach (XElement parcel in root.Descendants(ns + "Parcel"))
        {
            string nr = parcel.Attribute("name")?.Value ?? $"D{result.Parcels.Count + 1}";
            var verts = new List<MapVertex>();
            foreach (XElement coord in parcel.Descendants(ns + "CoordGeom").Concat(parcel.Descendants(ns + "Boundary")))
            {
                foreach (XElement p in coord.Descendants(ns + "P"))
                {
                    if (TryParsePair(p.Value, out double px, out double py))
                        verts.Add(new MapVertex(px, py));
                }
            }
            if (verts.Count < 3)
            {
                loss.AddSkipped($"Parcel {nr}: <3 wierzchołków");
                continue;
            }
            result.Parcels.Add(new DrawingParcel { Number = nr, Vertices = verts });
        }
        loss.ParcelsImported = result.Parcels.Count;

        foreach (XElement align in root.Descendants(ns + "Alignment"))
        {
            string name = align.Attribute("name")?.Value ?? "Oś";
            var verts = new List<MapVertex>();
            foreach (XElement line in align.Descendants(ns + "Line"))
            {
                if (TryParsePair(line.Element(ns + "Start")?.Value, out double sx, out double sy))
                    verts.Add(new MapVertex(sx, sy));
                if (TryParsePair(line.Element(ns + "End")?.Value, out double ex, out double ey))
                    verts.Add(new MapVertex(ex, ey));
            }
            foreach (XElement p in align.Descendants(ns + "P"))
            {
                if (TryParsePair(p.Value, out double px, out double py))
                    verts.Add(new MapVertex(px, py));
            }
            if (verts.Count < 2)
            {
                loss.AddSkipped($"Alignment {name}: zbyt mało punktów");
                continue;
            }
            result.Alignments.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Polyline,
                Text = name,
                Vertices = verts,
                ObjectCode = "LANDXML_ALIGNMENT"
            });
        }
        loss.AlignmentsImported = result.Alignments.Count;

        foreach (XElement surf in root.Descendants(ns + "Surface"))
        {
            string sname = surf.Attribute("name")?.Value ?? "TIN";
            var model = new SurfaceModel { Name = sname, SourceKind = "LandXML" };
            var vtxIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (XElement p in surf.Descendants(ns + "P"))
            {
                string id = p.Attribute("id")?.Value ?? "";
                string coords = p.Value.Trim();
                if (!TryParseTriplet(coords, out double x, out double y, out double z))
                {
                    var parts = coords.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 3 &&
                        double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                        double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y) &&
                        double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z))
                    { }
                    else
                    {
                        loss.AddSkipped($"Surface {sname}: P {id}");
                        continue;
                    }
                }
                int idx = model.Vertices.Count;
                model.Vertices.Add(new TinVertex { X = x, Y = y, Z = z });
                if (!string.IsNullOrEmpty(id)) vtxIndex[id] = idx;
            }
            foreach (XElement f in surf.Descendants(ns + "F"))
            {
                string[] ids = f.Value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (ids.Length != 3)
                {
                    loss.AddSkipped($"Surface {sname}: F nie-triangle");
                    continue;
                }
                if (ids.All(id => vtxIndex.TryGetValue(id, out _)))
                {
                    model.Triangles.Add(new TinTriangle
                    {
                        A = vtxIndex[ids[0]],
                        B = vtxIndex[ids[1]],
                        C = vtxIndex[ids[2]]
                    });
                }
                else if (ids.All(i => int.TryParse(i, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
                {
                    model.Triangles.Add(new TinTriangle
                    {
                        A = int.Parse(ids[0], CultureInfo.InvariantCulture),
                        B = int.Parse(ids[1], CultureInfo.InvariantCulture),
                        C = int.Parse(ids[2], CultureInfo.InvariantCulture)
                    });
                }
            }
            if (model.Triangles.Count > 0)
            {
                result.Surfaces.Add(model);
                loss.SurfacesImported++;
            }
        }

        var crs = root.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("CoordinateSystem", StringComparison.OrdinalIgnoreCase));
        if (crs is not null)
        {
            result.CrsNote = crs.Attribute("epsgCode")?.Value ?? crs.Value;
            result.Anchors.CrsCode = result.CrsNote.StartsWith("EPSG", StringComparison.OrdinalIgnoreCase)
                ? result.CrsNote
                : (string.IsNullOrWhiteSpace(result.CrsNote) ? result.Anchors.CrsCode : "EPSG:" + result.CrsNote);
            string? hs = crs.Attribute("heightSystem")?.Value;
            if (!string.IsNullOrWhiteSpace(hs))
                result.Anchors.HeightSystem = hs;
            string? ang = crs.Attribute("projectBaseAngleDeg")?.Value;
            if (!string.IsNullOrWhiteSpace(ang) &&
                double.TryParse(ang.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double a))
            {
                result.Anchors.ProjectBaseAngleDeg = a;
                if (result.Anchors.HasProjectBase)
                    result.Anchors.HasProjectBase = true;
            }
        }

        return result;
    }

    public static void Export(
        string filePath,
        IReadOnlyList<SurveyPoint> points,
        DrawingDocument? drawing,
        IReadOnlyList<SurfaceModel>? surfaces,
        string profile = "road",
        CrsAnchorSet? anchors = null)
    {
        XNamespace ns = "http://www.landxml.org/schema/LandXML-1.2";
        var cg = new XElement(ns + "CgPoints");
        foreach (SurveyPoint p in points)
        {
            double.TryParse(N(p.X), NumberStyles.Float, CultureInfo.InvariantCulture, out double x);
            double.TryParse(N(p.Y), NumberStyles.Float, CultureInfo.InvariantCulture, out double y);
            double.TryParse(N(p.H), NumberStyles.Float, CultureInfo.InvariantCulture, out double z);
            cg.Add(new XElement(ns + "CgPoint",
                new XAttribute("name", p.Number),
                new XAttribute("code", p.Code ?? ""),
                $"{G(x)} {G(y)} {G(z)}"));
        }

        if (anchors is { HasSurveyPoint: true })
        {
            cg.Add(new XElement(ns + "CgPoint",
                new XAttribute("name", "SURVEY_POINT"),
                new XAttribute("code", "CRS_SURVEY"),
                $"{G(anchors.SurveyEast)} {G(anchors.SurveyNorth)} {G(anchors.SurveyHeight)}"));
        }
        if (anchors is { HasProjectBase: true })
        {
            cg.Add(new XElement(ns + "CgPoint",
                new XAttribute("name", "PROJECT_BASE"),
                new XAttribute("code", "CRS_PBP"),
                $"{G(anchors.ProjectBaseEast)} {G(anchors.ProjectBaseNorth)} {G(anchors.ProjectBaseHeight)}"));
        }

        var parcelsEl = new XElement(ns + "Parcels");
        if (drawing is not null)
        {
            foreach (DrawingParcel par in drawing.Parcels)
            {
                var boundary = new XElement(ns + "Boundary");
                foreach (MapVertex v in par.Vertices)
                    boundary.Add(new XElement(ns + "P", $"{G(v.X)} {G(v.Y)}"));
                parcelsEl.Add(new XElement(ns + "Parcel",
                    new XAttribute("name", par.Number ?? ""),
                    boundary));
            }
            foreach (DrawingEntity e in drawing.Entities.Where(x => x.Vertices.Count >= 2))
            {
                if (e.ObjectCode == "LANDXML_ALIGNMENT" || profile is "rail" or "road")
                {
                    var line = new XElement(ns + "Line");
                    line.Add(new XElement(ns + "Start", $"{G(e.Vertices[0].X)} {G(e.Vertices[0].Y)}"));
                    line.Add(new XElement(ns + "End", $"{G(e.Vertices[^1].X)} {G(e.Vertices[^1].Y)}"));
                    // alignments added below
                }
            }
        }

        var alignments = new XElement(ns + "Alignments");
        if (drawing is not null)
        {
            int i = 1;
            foreach (DrawingEntity e in drawing.Entities.Where(x => x.Vertices.Count >= 2 &&
                    (x.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline)))
            {
                var cgAlign = new XElement(ns + "CoordGeom");
                foreach (MapVertex v in e.Vertices)
                    cgAlign.Add(new XElement(ns + "P", $"{G(v.X)} {G(v.Y)}"));
                alignments.Add(new XElement(ns + "Alignment",
                    new XAttribute("name", e.Text ?? $"Oś{i}"),
                    cgAlign));
                i++;
            }
        }

        var surfacesEl = new XElement(ns + "Surfaces");
        if (surfaces is { Count: > 0 })
        {
            foreach (SurfaceModel sm in surfaces)
            {
                var def = new XElement(ns + "Definition", new XAttribute("surfType", "TIN"));
                var pnts = new XElement(ns + "Pnts");
                for (int i = 0; i < sm.Vertices.Count; i++)
                {
                    var v = sm.Vertices[i];
                    pnts.Add(new XElement(ns + "P",
                        new XAttribute("id", i.ToString(CultureInfo.InvariantCulture)),
                        $"{G(v.X)} {G(v.Y)} {G(v.Z)}"));
                }
                var faces = new XElement(ns + "Faces");
                foreach (TinTriangle t in sm.Triangles)
                    faces.Add(new XElement(ns + "F", $"{t.A} {t.B} {t.C}"));
                def.Add(pnts, faces);
                surfacesEl.Add(new XElement(ns + "Surface",
                    new XAttribute("name", sm.Name),
                    def));
            }
        }

        var coordSys = new XElement(ns + "CoordinateSystem",
            new XAttribute("epsgCode", anchors?.CrsCode ?? "EPSG:2180"),
            new XAttribute("heightSystem", anchors?.HeightSystem ?? ""),
            new XAttribute("projectBaseAngleDeg",
                (anchors?.ProjectBaseAngleDeg ?? 0).ToString("G17", CultureInfo.InvariantCulture)));

        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(ns + "LandXML",
                new XAttribute("version", "1.2"),
                new XAttribute("date", DateTime.Now.ToString("yyyy-MM-dd")),
                new XAttribute("geoappProfile", profile),
                new XAttribute("geoappSchema", "0.7.8"),
                new XElement(ns + "Units",
                    new XElement(ns + "Metric",
                        new XAttribute("linearUnit", "meter"),
                        new XAttribute("areaUnit", "squareMeter"))),
                new XComment("GeoAPP LandXML lite export — punkty/działki/osie/TIN + kotwy CRS"),
                coordSys,
                cg,
                alignments,
                parcelsEl,
                surfacesEl));

        doc.Save(filePath);
    }

    private static bool TryParseTriplet(string? s, out double x, out double y, out double z)
    {
        x = y = z = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var parts = s.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return false;
        return double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
               double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y) &&
               double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z);
    }

    private static bool TryParsePair(string? s, out double x, out double y)
    {
        x = y = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var parts = s.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        return double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
               double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y);
    }

    private static string N(string? v) => (v ?? "0").Trim().Replace(',', '.');
    private static string Fmt(double d) => d.ToString("G17", CultureInfo.InvariantCulture);
    private static string G(double d) => d.ToString("G17", CultureInfo.InvariantCulture);
}