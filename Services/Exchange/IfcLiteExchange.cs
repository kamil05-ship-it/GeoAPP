using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Exchange;

namespace GeoAPP.Services.Exchange;

/// <summary>IFC-lite XML (IfcSite/Building/Storey/Wall/Slab/CartesianPoint) → BIM-lite + rysunek.</summary>
public static class IfcLiteExchange
{
    public sealed class ImportResult
    {
        public List<DrawingEntity> Entities { get; init; } = [];
        public List<SurveyPoint> Points { get; init; } = [];
        public BimLiteDocument Bim { get; init; } = new();
        public ExchangeLossReport Loss { get; init; } = new();
        public string CrsAnchorNote { get; set; } = "";
        public string SourceHash { get; set; } = "";
    }

    public static ImportResult Import(string filePath)
    {
        var loss = new ExchangeLossReport();
        var result = new ImportResult { Loss = loss };
        byte[] bytes = File.ReadAllBytes(filePath);
        result.SourceHash = Convert.ToHexString(SHA256.HashData(bytes))[..16];

        XDocument doc = XDocument.Load(new MemoryStream(bytes));
        XElement? root = doc.Root;
        if (root is null) return result;

        var crsComment = root.Nodes().OfType<XComment>()
            .FirstOrDefault(c => c.Value.Contains("CRS", StringComparison.OrdinalIgnoreCase));
        if (crsComment is not null)
            result.CrsAnchorNote = crsComment.Value.Trim();

        ParseCrsAnchors(root, result.Bim.Anchors, result);

        foreach (XElement storey in root.Descendants().Where(e =>
                     e.Name.LocalName.Equals("IfcBuildingStorey", StringComparison.OrdinalIgnoreCase) ||
                     e.Name.LocalName.Equals("IfcBuildingStoreyLite", StringComparison.OrdinalIgnoreCase)))
        {
            string name = AttrOrChild(storey, "Name") ?? $"Level_{result.Bim.Levels.Count + 1}";
            double elev = 0;
            string? elevRaw = storey.Attribute("Elevation")?.Value ?? storey.Element("Elevation")?.Value;
            if (!string.IsNullOrWhiteSpace(elevRaw))
                double.TryParse(elevRaw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out elev);
            string? gid = storey.Attribute("id")?.Value ?? storey.Attribute("GlobalId")?.Value;
            result.Bim.Levels.Add(new BimLevel
            {
                Name = name,
                Elevation = elev,
                IfcGlobalId = gid
            });
        }

        foreach (XElement site in root.Descendants().Where(e => e.Name.LocalName.Equals("IfcSite", StringComparison.OrdinalIgnoreCase)))
        {
            string name = AttrOrChild(site, "Name") ?? "Site";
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
            string name = AttrOrChild(bld, "Name") ?? "Building";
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

        ImportTypedSolid(root, "IfcWall", BimSolidKind.Wall, result);
        ImportTypedSolid(root, "IfcSlab", BimSolidKind.Slab, result);
        ImportTypedSolid(root, "IfcBuildingElementProxy", BimSolidKind.Proxy, result);

        foreach (XElement room in root.Descendants().Where(e =>
                     e.Name.LocalName.Equals("IfcSpace", StringComparison.OrdinalIgnoreCase) ||
                     e.Name.LocalName.Equals("IfcRoom", StringComparison.OrdinalIgnoreCase)))
        {
            string name = AttrOrChild(room, "Name") ?? $"Room_{result.Bim.Rooms.Count + 1}";
            if (!TryFootprint(room, out var verts))
            {
                loss.AddSkipped($"IfcSpace {name}: brak outline");
                continue;
            }
            BimLevel? level = MatchLevel(result.Bim, room);
            var bimRoom = BimSolidBuilder.RoomFromPolygon(verts, name, level);
            bimRoom.IfcGlobalId = room.Attribute("id")?.Value ?? room.Attribute("GlobalId")?.Value;
            result.Bim.Rooms.Add(bimRoom);
            result.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Polygon,
                Text = name,
                Vertices = verts,
                ObjectCode = "IFC_ROOM",
                Attributes = { ["bimRoomId"] = bimRoom.Id }
            });
        }

        foreach (XElement pt in root.Descendants().Where(e => e.Name.LocalName.Equals("IfcCartesianPoint", StringComparison.OrdinalIgnoreCase)))
        {
            // skip points nested under footprints already counted as geometry children with parent footprint
            if (pt.Parent is not null &&
                (pt.Parent.Name.LocalName.Contains("FootPrint", StringComparison.OrdinalIgnoreCase) ||
                 pt.Parent.Name.LocalName.Equals("Outline", StringComparison.OrdinalIgnoreCase) ||
                 pt.Parent.Name.LocalName.Contains("Wall", StringComparison.OrdinalIgnoreCase) ||
                 pt.Parent.Name.LocalName.Contains("Slab", StringComparison.OrdinalIgnoreCase) ||
                 pt.Parent.Name.LocalName.Contains("Proxy", StringComparison.OrdinalIgnoreCase) ||
                 pt.Parent.Name.LocalName.Contains("Space", StringComparison.OrdinalIgnoreCase) ||
                 pt.Parent.Name.LocalName.Contains("Room", StringComparison.OrdinalIgnoreCase) ||
                 pt.Parent.Name.LocalName.Contains("Storey", StringComparison.OrdinalIgnoreCase)))
                continue;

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

        result.Bim.IfcLink = new IfcLinkState
        {
            SourcePath = filePath,
            SourceHash = result.SourceHash,
            LastImportAt = DateTimeOffset.Now,
            EntityCount = result.Entities.Count,
            LevelCount = result.Bim.Levels.Count,
            SolidCount = result.Bim.Solids.Count,
            Notes = result.CrsAnchorNote
        };

        loss.PointsImported = result.Points.Count;
        loss.EntitiesImported = result.Entities.Count + result.Bim.Solids.Count + result.Bim.Levels.Count;
        return result;
    }

    /// <summary>Re-link / refresh: ponowny import z zachowaniem Id po IfcGlobalId gdzie możliwe.</summary>
    public static ImportResult Relink(string filePath, BimLiteDocument? previous)
    {
        ImportResult fresh = Import(filePath);
        if (previous is null) return fresh;

        var prevLevels = previous.Levels
            .Where(l => !string.IsNullOrWhiteSpace(l.IfcGlobalId))
            .ToDictionary(l => l.IfcGlobalId!, StringComparer.OrdinalIgnoreCase);
        foreach (BimLevel lvl in fresh.Bim.Levels)
        {
            if (lvl.IfcGlobalId is not null && prevLevels.TryGetValue(lvl.IfcGlobalId, out BimLevel? old))
                lvl.Id = old.Id;
        }

        var prevSolids = previous.Solids
            .Where(s => !string.IsNullOrWhiteSpace(s.IfcGlobalId))
            .ToDictionary(s => s.IfcGlobalId!, StringComparer.OrdinalIgnoreCase);
        foreach (BimSolid solid in fresh.Bim.Solids)
        {
            if (solid.IfcGlobalId is not null && prevSolids.TryGetValue(solid.IfcGlobalId, out BimSolid? old))
                solid.Id = old.Id;
        }

        fresh.Bim.IfcLink ??= new IfcLinkState();
        fresh.Bim.IfcLink.Notes = previous.IfcLink is null
            ? "Pierwszy link"
            : $"Refresh z hash {previous.IfcLink.SourceHash} → {fresh.SourceHash}";
        return fresh;
    }

    /// <summary>Eksport punktów jako IfcBuildingElementProxy (kompatybilność 0.7.0).</summary>
    public static void ExportPoints(string filePath, IReadOnlyList<SurveyPoint> points, string crsNote = "EPSG:2180")
    {
        var bim = new BimLiteDocument
        {
            Anchors = new CrsAnchorSet { CrsCode = crsNote }
        };
        ExportModel(filePath, bim, points, crsNote);
    }

    /// <summary>Pełny eksport IFC-lite: storeys, walls/slabs, anchors, punkty.</summary>
    public static void ExportModel(
        string filePath,
        BimLiteDocument bim,
        IReadOnlyList<SurveyPoint>? points = null,
        string? crsNote = null)
    {
        crsNote ??= bim.Anchors.CrsCode;
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine($"<!-- CRS anchor: {Esc(crsNote)} -->");
        sb.AppendLine("<IfcLiteExchange geoappVersion=\"0.7.8\" schema=\"bim-lite\">");
        WriteAnchors(sb, bim.Anchors);
        sb.AppendLine("  <IfcSite Name=\"GeoAPP_Export\">");
        sb.AppendLine("    <IfcBuilding Name=\"AsBuilt\">");

        foreach (BimLevel level in bim.Levels.OrderBy(l => l.Elevation))
        {
            sb.AppendLine($"      <IfcBuildingStorey Name=\"{Esc(level.Name)}\" Elevation=\"{F(level.Elevation)}\"" +
                          (level.IfcGlobalId is null ? "" : $" id=\"{Esc(level.IfcGlobalId)}\"") + " />");
        }

        foreach (BimSolid solid in bim.Solids)
        {
            string tag = solid.Kind switch
            {
                BimSolidKind.Wall => "IfcWall",
                BimSolidKind.Slab => "IfcSlab",
                _ => "IfcBuildingElementProxy"
            };
            string levelAttr = "";
            if (!string.IsNullOrWhiteSpace(solid.LevelId))
            {
                BimLevel? lvl = bim.Levels.FirstOrDefault(l => l.Id == solid.LevelId);
                if (lvl is not null)
                    levelAttr = $" Level=\"{Esc(lvl.Name)}\" Elevation=\"{F(lvl.Elevation)}\"";
            }
            sb.AppendLine($"      <{tag} Name=\"{Esc(solid.Name)}\" BottomZ=\"{F(solid.BottomZ)}\" TopZ=\"{F(solid.TopZ)}\"{levelAttr}" +
                          (solid.IfcGlobalId is null ? "" : $" id=\"{Esc(solid.IfcGlobalId)}\"") + ">");
            sb.AppendLine("        <FootPrint>");
            foreach (MapVertex v in solid.Footprint)
                sb.AppendLine($"          <IfcCartesianPoint>{F(v.X)} {F(v.Y)} {F(solid.BottomZ)}</IfcCartesianPoint>");
            sb.AppendLine("        </FootPrint>");
            sb.AppendLine($"        <Pset_GeoAPP.ObjectCode>{Esc(solid.Kind.ToString())}</Pset_GeoAPP.ObjectCode>");
            sb.AppendLine($"      </{tag}>");
        }

        foreach (BimRoom room in bim.Rooms)
        {
            sb.AppendLine($"      <IfcSpace Name=\"{Esc(room.Name)}\" Elevation=\"{F(room.Elevation)}\">");
            sb.AppendLine("        <FootPrint>");
            foreach (MapVertex v in room.Outline)
                sb.AppendLine($"          <IfcCartesianPoint>{F(v.X)} {F(v.Y)} {F(room.Elevation)}</IfcCartesianPoint>");
            sb.AppendLine("        </FootPrint>");
            sb.AppendLine("      </IfcSpace>");
        }

        if (points is not null)
        {
            foreach (SurveyPoint p in points)
            {
                double.TryParse(N(p.X), NumberStyles.Float, CultureInfo.InvariantCulture, out double x);
                double.TryParse(N(p.Y), NumberStyles.Float, CultureInfo.InvariantCulture, out double y);
                double.TryParse(N(p.H), NumberStyles.Float, CultureInfo.InvariantCulture, out double z);
                sb.AppendLine("      <IfcBuildingElementProxy Name=\"Survey_" + Esc(p.Number) + "\">");
                sb.AppendLine("        <IfcCartesianPoint>" + F(x) + " " + F(y) + " " + F(z) + "</IfcCartesianPoint>");
                sb.AppendLine("        <Pset_GeoAPP.SurveyCode>" + Esc(p.Code ?? "") + "</Pset_GeoAPP.SurveyCode>");
                sb.AppendLine("      </IfcBuildingElementProxy>");
            }
        }

        sb.AppendLine("    </IfcBuilding>");
        sb.AppendLine("  </IfcSite>");
        sb.AppendLine("</IfcLiteExchange>");
        File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
    }

    private static void ImportTypedSolid(XElement root, string localName, BimSolidKind kind, ImportResult result)
    {
        foreach (XElement el in root.Descendants().Where(e => e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase)))
        {
            // skip proxy that is only a survey point (single cartesian, no footprint)
            if (!TryFootprint(el, out var verts))
            {
                if (kind == BimSolidKind.Proxy)
                    continue;
                result.Loss.AddSkipped($"{localName}: brak footprint");
                continue;
            }

            string name = AttrOrChild(el, "Name") ?? $"{kind}_{result.Bim.Solids.Count + 1}";
            double bottom = ParseAttr(el, "BottomZ", 0);
            double top = ParseAttr(el, "TopZ", bottom);
            if (Math.Abs(top - bottom) < 1e-9)
            {
                BimLevel? matched = MatchLevel(result.Bim, el);
                bottom = matched?.Elevation ?? bottom;
                top = bottom + (kind == BimSolidKind.Slab ? 0.2 : 3.0);
            }

            var solid = new BimSolid
            {
                Name = name,
                Kind = kind,
                Footprint = verts,
                BottomZ = Math.Min(bottom, top),
                TopZ = Math.Max(bottom, top),
                IfcGlobalId = el.Attribute("id")?.Value ?? el.Attribute("GlobalId")?.Value,
                LevelId = MatchLevel(result.Bim, el)?.Id
            };
            result.Bim.Solids.Add(solid);
            result.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Polygon,
                Text = name,
                Vertices = verts,
                ObjectCode = "IFC_" + kind.ToString().ToUpperInvariant(),
                Attributes = { ["bimSolidId"] = solid.Id }
            });
        }
    }

    private static void ParseCrsAnchors(XElement root, CrsAnchorSet anchors, ImportResult result)
    {
        XElement? survey = root.Descendants().FirstOrDefault(e =>
            e.Name.LocalName.Equals("SurveyPoint", StringComparison.OrdinalIgnoreCase) ||
            e.Name.LocalName.Equals("IfcSurveyPoint", StringComparison.OrdinalIgnoreCase));
        if (survey is not null && TryCoords(survey, out double sx, out double sy, out double sz))
        {
            anchors.HasSurveyPoint = true;
            anchors.SurveyEast = sx;
            anchors.SurveyNorth = sy;
            anchors.SurveyHeight = sz;
        }
        else if (TryParseTripletAttr(survey, out sx, out sy, out sz))
        {
            anchors.HasSurveyPoint = true;
            anchors.SurveyEast = sx;
            anchors.SurveyNorth = sy;
            anchors.SurveyHeight = sz;
        }

        XElement? pbp = root.Descendants().FirstOrDefault(e =>
            e.Name.LocalName.Equals("ProjectBasePoint", StringComparison.OrdinalIgnoreCase) ||
            e.Name.LocalName.Equals("IfcProjectBasePoint", StringComparison.OrdinalIgnoreCase));
        if (pbp is not null)
        {
            if (TryCoords(pbp, out double px, out double py, out double pz) ||
                TryParseTripletAttr(pbp, out px, out py, out pz))
            {
                anchors.HasProjectBase = true;
                anchors.ProjectBaseEast = px;
                anchors.ProjectBaseNorth = py;
                anchors.ProjectBaseHeight = pz;
            }
            string? ang = pbp.Attribute("Angle")?.Value ?? pbp.Attribute("AngleDeg")?.Value;
            if (!string.IsNullOrWhiteSpace(ang) &&
                double.TryParse(ang.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double a))
                anchors.ProjectBaseAngleDeg = a;
        }

        XElement? crs = root.Descendants().FirstOrDefault(e =>
            e.Name.LocalName.Equals("CoordinateSystem", StringComparison.OrdinalIgnoreCase) ||
            e.Name.LocalName.Equals("CrsAnchor", StringComparison.OrdinalIgnoreCase));
        if (crs is not null)
        {
            anchors.CrsCode = crs.Attribute("epsgCode")?.Value
                              ?? crs.Attribute("CrsCode")?.Value
                              ?? crs.Value.Trim();
            if (!string.IsNullOrWhiteSpace(anchors.CrsCode) && !anchors.CrsCode.Contains("EPSG", StringComparison.OrdinalIgnoreCase))
                anchors.CrsCode = "EPSG:" + anchors.CrsCode;
            result.CrsAnchorNote = string.IsNullOrWhiteSpace(result.CrsAnchorNote)
                ? "CRS: " + anchors.CrsCode
                : result.CrsAnchorNote;
        }
    }

    private static void WriteAnchors(StringBuilder sb, CrsAnchorSet a)
    {
        sb.AppendLine($"  <CrsAnchor CrsCode=\"{Esc(a.CrsCode)}\" HeightSystem=\"{Esc(a.HeightSystem)}\" />");
        if (a.HasSurveyPoint)
        {
            sb.AppendLine("  <SurveyPoint>");
            sb.AppendLine($"    <IfcCartesianPoint>{F(a.SurveyEast)} {F(a.SurveyNorth)} {F(a.SurveyHeight)}</IfcCartesianPoint>");
            sb.AppendLine("  </SurveyPoint>");
        }
        if (a.HasProjectBase)
        {
            sb.AppendLine($"  <ProjectBasePoint AngleDeg=\"{F(a.ProjectBaseAngleDeg)}\">");
            sb.AppendLine($"    <IfcCartesianPoint>{F(a.ProjectBaseEast)} {F(a.ProjectBaseNorth)} {F(a.ProjectBaseHeight)}</IfcCartesianPoint>");
            sb.AppendLine("  </ProjectBasePoint>");
        }
    }

    private static BimLevel? MatchLevel(BimLiteDocument bim, XElement el)
    {
        string? levelName = el.Attribute("Level")?.Value ?? el.Attribute("Storey")?.Value;
        if (!string.IsNullOrWhiteSpace(levelName))
        {
            BimLevel? byName = bim.Levels.FirstOrDefault(l =>
                l.Name.Equals(levelName, StringComparison.OrdinalIgnoreCase));
            if (byName is not null) return byName;
        }
        double elev = ParseAttr(el, "Elevation", double.NaN);
        if (!double.IsNaN(elev))
            return bim.Levels.OrderBy(l => Math.Abs(l.Elevation - elev)).FirstOrDefault();
        return bim.Levels.OrderBy(l => l.Elevation).FirstOrDefault();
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
        // nested cartesian under SurveyPoint/ProjectBasePoint
        if (string.IsNullOrWhiteSpace(raw))
        {
            XElement? nested = pt.Elements().FirstOrDefault(e =>
                e.Name.LocalName.Contains("CartesianPoint", StringComparison.OrdinalIgnoreCase));
            if (nested is not null)
                return TryCoords(nested, out x, out y, out z);
        }
        var parts = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        bool ok = double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                  double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y);
        if (parts.Length >= 3)
            double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z);
        return ok;
    }

    private static bool TryParseTripletAttr(XElement? el, out double x, out double y, out double z)
    {
        x = y = z = 0;
        if (el is null) return false;
        string? e = el.Attribute("E")?.Value ?? el.Attribute("X")?.Value;
        string? n = el.Attribute("N")?.Value ?? el.Attribute("Y")?.Value;
        string? h = el.Attribute("H")?.Value ?? el.Attribute("Z")?.Value;
        if (e is null || n is null) return false;
        bool ok = double.TryParse(e.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                  double.TryParse(n.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out y);
        if (h is not null)
            double.TryParse(h.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out z);
        return ok;
    }

    private static double ParseAttr(XElement el, string name, double fallback)
    {
        string? raw = el.Attribute(name)?.Value ?? el.Element(name)?.Value;
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        return double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)
            ? d : fallback;
    }

    private static string? AttrOrChild(XElement el, string name) =>
        el.Attribute(name)?.Value ?? el.Element(name)?.Value;

    private static string N(string? s) => (s ?? "0").Trim().Replace(',', '.');
    private static string F(double d) => d.ToString("G17", CultureInfo.InvariantCulture);
    private static string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? s;
}
