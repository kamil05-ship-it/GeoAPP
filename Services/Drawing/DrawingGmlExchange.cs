using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>Import / eksport GML (FeatureCollection) dla baz BDOT, GESUT, EGiB i działek.</summary>
public static class DrawingGmlExchange
{
    private static readonly XNamespace Gml = GmlObjectCatalog.NsGml;

    public static (List<DrawingEntity> Entities, List<DrawingParcel> Parcels, List<string> SourceLayers,
        GmlDatabaseKind DetectedDatabase) Import(string path, IReadOnlyList<DrawingLayerMapping>? mappings = null)
    {
        string xml = File.ReadAllText(path, Encoding.UTF8);
        return ImportXml(xml, mappings);
    }

    public static (List<DrawingEntity> Entities, List<DrawingParcel> Parcels, List<string> SourceLayers,
        GmlDatabaseKind DetectedDatabase) ImportXml(string xml, IReadOnlyList<DrawingLayerMapping>? mappings = null)
    {
        XDocument doc = XDocument.Parse(xml);
        var entities = new List<DrawingEntity>();
        var parcels = new List<DrawingParcel>();
        var layers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        GmlDatabaseKind detected = GmlDatabaseKind.Custom;
        int featureCount = 0;

        foreach (XElement member in doc.Descendants()
                     .Where(e => e.Name.LocalName is "featureMember" or "member"))
        {
            XElement? feature = member.Elements().FirstOrDefault();
            if (feature is null) continue;
            featureCount++;

            string elementName = feature.Name.LocalName;
            string ns = feature.Name.NamespaceName;
            GmlDatabaseKind db = GmlObjectCatalog.DetectDatabaseFromFeature(elementName, ns);
            if (detected == GmlDatabaseKind.Custom || detected == GmlDatabaseKind.None)
                detected = db;
            if (db == GmlDatabaseKind.Dzialki ||
                elementName.Contains("Dzialka", StringComparison.OrdinalIgnoreCase))
                detected = featureCount == 1 ? GmlDatabaseKind.Dzialki : detected;

            string layerName = GmlObjectCatalog.LayerNameFor(
                db == GmlDatabaseKind.Custom ? GmlDatabaseKind.Custom : db);
            if (db == GmlDatabaseKind.Dzialki ||
                elementName.Contains("Dzialka", StringComparison.OrdinalIgnoreCase))
                layerName = "Działki";

            if (mappings is { Count: > 0 })
            {
                DrawingLayerMapping? map = mappings.FirstOrDefault(m =>
                    m.SourceLayer.Equals(layerName, StringComparison.OrdinalIgnoreCase) ||
                    m.SourceLayer.Equals(elementName, StringComparison.OrdinalIgnoreCase));
                if (map is { Import: false }) continue;
            }

            layers.Add(layerName);
            Dictionary<string, string> attrs = ExtractAttributes(feature);
            attrs["sourceLayer"] = layerName;
            attrs["gmlElement"] = elementName;
            if (!string.IsNullOrWhiteSpace(ns))
                attrs["gmlNamespace"] = ns;

            string objectCode = GmlObjectCatalog.Find(elementName)?.Code ?? elementName;
            attrs["kodObiektu"] = objectCode;

            List<List<MapVertex>> geometries = ExtractGeometries(feature);
            string? parcelNumber = FindAttr(attrs, "idDzialki", "numer", "nrDzialki", "nazwa", "lokalnyId");

            bool isParcel = db == GmlDatabaseKind.Dzialki ||
                            elementName.Contains("Dzialka", StringComparison.OrdinalIgnoreCase);

            if (isParcel && geometries.Count > 0 && geometries[0].Count >= 3)
            {
                var parcel = new DrawingParcel
                {
                    Number = parcelNumber ?? objectCode,
                    LayerId = layerName,
                    Vertices = geometries[0].Select(v => v.Clone()).ToList()
                };
                ParcelEkwHelpers.ApplyEwidencjaAttrs(parcel, attrs);
                parcels.Add(parcel);
                continue;
            }

            foreach (List<MapVertex> ring in geometries)
            {
                if (ring.Count == 0) continue;
                DrawingEntityKind kind = InferKind(ring, attrs, elementName);
                var entity = new DrawingEntity
                {
                    LayerId = layerName,
                    Kind = kind,
                    Vertices = ring.Select(v => v.Clone()).ToList(),
                    ObjectCode = objectCode,
                    Text = FindAttr(attrs, "nazwa", "numer", "idDzialki", "lokalnyId"),
                    Attributes = new Dictionary<string, string>(attrs, StringComparer.OrdinalIgnoreCase)
                };

                if (kind == DrawingEntityKind.Circle &&
                    double.TryParse(FindAttr(attrs, "promien", "radius"), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out double r))
                    entity.Radius = r;

                entities.Add(entity);
            }
        }

        if (featureCount == 0)
            throw new InvalidDataException("Plik GML nie zawiera featureMember/member.");

        return (entities, parcels, layers.OrderBy(l => l).ToList(), detected);
    }

    public static void Export(string path, DrawingDocument drawing, GmlDatabaseKind? onlyDatabase = null)
    {
        XNamespace gml = Gml;
        var root = new XElement(gml + "FeatureCollection",
            new XAttribute(XNamespace.Xmlns + "gml", GmlObjectCatalog.NsGml),
            new XAttribute(XNamespace.Xmlns + "bdz", GmlObjectCatalog.NsBdot500),
            new XAttribute(XNamespace.Xmlns + "ges", GmlObjectCatalog.NsGesut),
            new XAttribute(XNamespace.Xmlns + "egb", GmlObjectCatalog.NsEgib),
            new XAttribute(XNamespace.Xmlns + "ot",
                "urn:gugik:specyfikacje:gmlas:bazaDanychObiektowTopograficznych10k:2.0"),
            new XAttribute(gml + "id", "GeoAPP_FeatureCollection"));

        int exported = 0;
        foreach (DrawingEntity entity in drawing.Entities)
        {
            DrawingLayer? layer = drawing.FindLayer(entity.LayerId);
            GmlDatabaseKind db = layer?.GmlDatabase ?? GmlDatabaseKind.Custom;
            if (db is GmlDatabaseKind.None or GmlDatabaseKind.Custom)
            {
                if (entity.Attributes.TryGetValue("baza", out string? baza) &&
                    Enum.TryParse(baza, true, out GmlDatabaseKind parsed))
                    db = parsed;
                else if (!string.IsNullOrWhiteSpace(entity.ObjectCode))
                {
                    GmlObjectDefinition? def = GmlObjectCatalog.Find(entity.ObjectCode);
                    if (def is not null) db = def.Database;
                }
            }

            if (onlyDatabase is { } filter && db != filter)
                continue;
            if (db is GmlDatabaseKind.None or GmlDatabaseKind.Custom)
                continue; // baza obiektów — bez szkicu wolnego
            if (entity.Kind == DrawingEntityKind.Symbol && string.IsNullOrWhiteSpace(entity.ObjectCode))
                continue;

            XElement? feature = BuildFeature(entity, drawing.CrsCode, db);
            if (feature is null) continue;
            root.Add(new XElement(gml + "featureMember", feature));
            exported++;
        }

        foreach (DrawingParcel parcel in drawing.Parcels)
        {
            DrawingLayer? layer = drawing.FindLayer(parcel.LayerId);
            GmlDatabaseKind db = layer?.GmlDatabase ?? GmlDatabaseKind.Dzialki;
            if (onlyDatabase is { } filter && db != filter && filter != GmlDatabaseKind.Dzialki)
                continue;
            if (parcel.Vertices.Count < 3) continue;

            XNamespace egb = GmlObjectCatalog.NsEgib;
            string lokalny = Guid.NewGuid().ToString();
            var feature = new XElement(egb + "EGB_DzialkaEwidencyjna",
                new XAttribute(gml + "id", "PL.EGB." + lokalny.Replace("-", "")),
                new XElement(egb + "lokalnyId", lokalny),
                new XElement(egb + "idDzialki", parcel.Number),
                new XElement(egb + "geometria", BuildPolygon(parcel.Vertices, drawing.CrsCode)));
            root.Add(new XElement(gml + "featureMember", feature));
            exported++;
        }

        if (exported == 0)
            throw new InvalidOperationException(
                "Brak obiektów bazy (BDOT/GESUT/EGiB/działki) do eksportu GML. " +
                "Warstwy własne (szkic) nie trafiają do GML.");

        var doc = new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        doc.Save(writer);
    }

    private static XElement? BuildFeature(DrawingEntity entity, string crs, GmlDatabaseKind db)
    {
        GmlObjectDefinition? def = GmlObjectCatalog.Find(entity.ObjectCode);
        string elementName = def?.GmlElementName
                             ?? entity.ObjectCode
                             ?? entity.Attributes.GetValueOrDefault("gmlElement")
                             ?? "Obiekt";
        string nsUri = def?.NamespaceUri ?? db switch
        {
            GmlDatabaseKind.Bdot => GmlObjectCatalog.NsBdot500,
            GmlDatabaseKind.Gesut => GmlObjectCatalog.NsGesut,
            GmlDatabaseKind.Egib or GmlDatabaseKind.Dzialki => GmlObjectCatalog.NsEgib,
            _ => GmlObjectCatalog.NsBdot500
        };
        XNamespace ns = nsUri;
        string lokalny = entity.Attributes.GetValueOrDefault("lokalnyId")
                         ?? Guid.NewGuid().ToString();
        entity.Attributes["lokalnyId"] = lokalny;

        var feature = new XElement(ns + elementName,
            new XAttribute(Gml + "id", $"PL.{db}.{lokalny.Replace("-", "")}"));
        feature.Add(new XElement(ns + "lokalnyId", lokalny));

        foreach ((string key, string value) in entity.Attributes
                     .Where(kv => kv.Key is not ("sourceLayer" or "gmlElement" or "gmlNamespace" or "lokalnyId"
                                      or "gmlZmiana" or "gmlLocalDirty" or "freeGeometry" or "symbolCode" or "glyph")
                                  && !string.IsNullOrWhiteSpace(kv.Value)))
        {
            if (key.Equals("kodObiektu", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("baza", StringComparison.OrdinalIgnoreCase))
                continue;
            feature.Add(new XElement(ns + key, value));
        }

        if (!string.IsNullOrWhiteSpace(entity.ObjectCode))
            feature.Add(new XElement(ns + "kodObiektu", entity.ObjectCode));

        XElement? geom = GeometryElement(entity, crs, ns);
        if (geom is not null)
            feature.Add(geom);

        return feature;
    }

    private static XElement? GeometryElement(DrawingEntity entity, string crs, XNamespace ns)
    {
        return entity.Kind switch
        {
            DrawingEntityKind.Point or DrawingEntityKind.Text or DrawingEntityKind.Symbol
                when entity.Vertices.Count >= 1 =>
                new XElement(ns + "geometria", BuildPoint(entity.Vertices[0], crs)),
            DrawingEntityKind.Line or DrawingEntityKind.Polyline or DrawingEntityKind.Dimension
                or DrawingEntityKind.Arc when entity.Vertices.Count >= 2 =>
                new XElement(ns + "geometria", BuildLineString(entity.Vertices, crs)),
            DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle when entity.Vertices.Count >= 3 =>
                new XElement(ns + "geometria", BuildPolygon(entity.Vertices, crs)),
            DrawingEntityKind.Circle when entity.Vertices.Count >= 1 && entity.Radius is double r =>
                new XElement(ns + "geometria", BuildCircleApprox(entity.Vertices[0], r, crs)),
            _ => entity.Vertices.Count >= 3
                ? new XElement(ns + "geometria", BuildPolygon(entity.Vertices, crs))
                : entity.Vertices.Count == 2
                    ? new XElement(ns + "geometria", BuildLineString(entity.Vertices, crs))
                    : entity.Vertices.Count == 1
                        ? new XElement(ns + "geometria", BuildPoint(entity.Vertices[0], crs))
                        : null
        };
    }

    private static XElement BuildPoint(MapVertex v, string crs) =>
        new(Gml + "Point",
            new XAttribute("srsName", NormalizeCrs(crs)),
            new XElement(Gml + "pos", FormatPos(v)));

    private static XElement BuildLineString(IReadOnlyList<MapVertex> verts, string crs) =>
        new(Gml + "LineString",
            new XAttribute("srsName", NormalizeCrs(crs)),
            new XElement(Gml + "posList", FormatPosList(verts)));

    private static XElement BuildPolygon(IReadOnlyList<MapVertex> verts, string crs)
    {
        var ring = verts.ToList();
        if (ring.Count > 0 &&
            (Math.Abs(ring[0].X - ring[^1].X) > 1e-9 || Math.Abs(ring[0].Y - ring[^1].Y) > 1e-9))
            ring.Add(ring[0].Clone());

        return new XElement(Gml + "Polygon",
            new XAttribute("srsName", NormalizeCrs(crs)),
            new XElement(Gml + "exterior",
                new XElement(Gml + "LinearRing",
                    new XElement(Gml + "posList", FormatPosList(ring)))));
    }

    private static XElement BuildCircleApprox(MapVertex center, double radius, string crs)
    {
        const int n = 32;
        var verts = new List<MapVertex>(n + 1);
        for (int i = 0; i <= n; i++)
        {
            double a = 2 * Math.PI * i / n;
            verts.Add(new MapVertex(center.X + radius * Math.Cos(a), center.Y + radius * Math.Sin(a)));
        }

        return BuildPolygon(verts, crs);
    }

    private static string FormatPos(MapVertex v) =>
        string.Create(CultureInfo.InvariantCulture, $"{v.X:0.######} {v.Y:0.######}");

    private static string FormatPosList(IEnumerable<MapVertex> verts) =>
        string.Join(" ", verts.Select(FormatPos));

    private static string NormalizeCrs(string crs) =>
        string.IsNullOrWhiteSpace(crs) ? "EPSG:2180" : crs.Trim();

    private static Dictionary<string, string> ExtractAttributes(XElement feature)
    {
        var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement child in feature.Elements())
        {
            string local = child.Name.LocalName;
            if (local is "geometria" or "geometry" or "pozycja" or "polilinia" or "obrys")
                continue;
            if (child.Elements().Any(e => IsGeometryElement(e)))
                continue;
            if (!child.HasElements && !string.IsNullOrWhiteSpace(child.Value))
                attrs[local] = child.Value.Trim();
            else if (child.Elements().All(e => !e.HasElements))
            {
                foreach (XElement nested in child.Elements())
                {
                    if (!string.IsNullOrWhiteSpace(nested.Value))
                        attrs[nested.Name.LocalName] = nested.Value.Trim();
                }
            }
        }

        return attrs;
    }

    private static List<List<MapVertex>> ExtractGeometries(XElement feature)
    {
        var result = new List<List<MapVertex>>();
        // Only top-level GML geometry types — avoid double-counting nested posList.
        foreach (XElement el in feature.Descendants().Where(IsGeometryRoot))
        {
            // Skip nested geometries already covered by a Multi* parent handled separately
            if (el.Parent is not null && IsGeometryRoot(el.Parent))
                continue;
            List<MapVertex> verts = ParseGeometry(el);
            if (verts.Count > 0)
                result.Add(verts);
        }

        if (result.Count == 0)
        {
            // Fallback: bare posList under geometria
            foreach (XElement el in feature.Descendants()
                         .Where(d => d.Name.LocalName is "posList" or "coordinates" or "pos"))
            {
                List<MapVertex> verts = ParsePosList(el.Value);
                if (verts.Count > 0)
                    result.Add(verts);
            }
        }

        return result;
    }

    private static bool IsGeometryRoot(XElement e) =>
        e.Name.LocalName is "Point" or "LineString" or "Polygon" or "MultiPoint" or "MultiCurve"
            or "MultiSurface" or "Curve" or "Surface" or "MultiGeometry";

    private static bool IsGeometryElement(XElement e) =>
        IsGeometryRoot(e) || e.Name.LocalName is "pos" or "posList" or "coordinates";

    private static List<MapVertex> ParseGeometry(XElement el)
    {
        string local = el.Name.LocalName;
        if (local is "MultiPoint" or "MultiCurve" or "MultiSurface" or "MultiGeometry")
        {
            // Flatten first member for v1
            XElement? child = el.Descendants().FirstOrDefault(IsGeometryRoot);
            return child is null ? [] : ParseGeometry(child);
        }

        XElement? posList = el.Descendants().FirstOrDefault(d =>
            d.Name.LocalName is "posList" or "coordinates" or "pos");
        if (posList is not null)
            return ParsePosList(posList.Value);

        return [];
    }

    private static List<MapVertex> ParsePosList(string text)
    {
        var nums = new List<double>();
        foreach (string part in text.Split([' ', '\t', '\r', '\n', ','],
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (double.TryParse(part.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture,
                    out double v))
                nums.Add(v);
        }

        var verts = new List<MapVertex>();
        // GML posList for EPSG:2180 is typically X Y (northing easting) or Y X — GeoAPP uses X=northing, Y=easting
        for (int i = 0; i + 1 < nums.Count; i += 2)
            verts.Add(new MapVertex(nums[i], nums[i + 1]));

        // drop closing duplicate for polygons
        if (verts.Count >= 2 &&
            Math.Abs(verts[0].X - verts[^1].X) < 1e-6 &&
            Math.Abs(verts[0].Y - verts[^1].Y) < 1e-6)
            verts.RemoveAt(verts.Count - 1);

        return verts;
    }

    private static DrawingEntityKind InferKind(List<MapVertex> ring, Dictionary<string, string> attrs, string element)
    {
        if (ring.Count == 1) return DrawingEntityKind.Point;
        if (ring.Count == 2) return DrawingEntityKind.Line;
        string el = element.ToUpperInvariant();
        if (el.EndsWith("_A") || el.Contains("BUDYNEK") || el.Contains("DZIALKA") ||
            el.Contains("POWIERZCH") || el.Contains("KONTUR") || el.Contains("BLOK"))
            return DrawingEntityKind.Polygon;
        if (el.EndsWith("_L") || el.Contains("PRZEWOD") || el.Contains("OGRODZ") || el.Contains("SKARPA"))
            return ring.Count > 2 ? DrawingEntityKind.Polyline : DrawingEntityKind.Line;
        if (el.EndsWith("_P") || el.Contains("PUNKT") || el.Contains("SLUP") || el.Contains("STUDZIEN"))
            return DrawingEntityKind.Point;
        return ring.Count >= 4 ? DrawingEntityKind.Polygon : DrawingEntityKind.Polyline;
    }

    private static string? FindAttr(Dictionary<string, string> attrs, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (attrs.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v))
                return v;
        }

        return null;
    }
}
