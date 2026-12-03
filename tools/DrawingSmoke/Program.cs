using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

static void Log(string m) => Console.WriteLine(m);
static void Fail(string m) => throw new Exception("FAIL: " + m);

Log($"GeoAPP DrawingSmoke (faza 3) — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

var doc = DrawingDocument.CreateDefault();
var vp = new MapViewport();
vp.SetPixelSize(800, 600);
vp.SetView(100, 200, 0.5);

doc.Parcels.Add(new DrawingParcel
{
    Number = "1/2",
    Vertices = [new(90, 190), new(110, 190), new(110, 210), new(90, 210)]
});

string sketchId = doc.Layers.First(l => l.Name == "Szkic").Id;
doc.Entities.Add(new DrawingEntity
{
    LayerId = sketchId,
    Kind = DrawingEntityKind.Line,
    Vertices = [new(95, 195), new(105, 205)]
});

// Wymiar kątowy 90ᵍ
MapVertex a = new(100, 200);
MapVertex v = new(100, 210);
MapVertex b = new(110, 210);
double gon = DrawingGeometry.IncludedAngleGon(a, v, b);
if (Math.Abs(gon - 100.0) > 0.01) Fail($"kąt gon={gon} (oczekiwano ~100ᵍ)");
doc.Entities.Add(new DrawingEntity
{
    LayerId = sketchId,
    Kind = DrawingEntityKind.Dimension,
    DimensionKind = "Angle",
    Vertices = [a, v, b],
    Text = $"{gon:0.0000}ᵍ"
});
Log($"OK wymiar kąta: {gon:F4}ᵍ");

// Snap endpoint
var snap = SnapEngine.Snap(new MapVertex(90.01, 190.01), vp, doc, [], null);
if (!snap.Hit || snap.Kind != "Endpoint") Fail($"snap={snap.Kind} hit={snap.Hit}");
Log("OK snap endpoint");

// SVG z geometrią
string dir = Path.Combine(Path.GetTempPath(), "geoapp_draw_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
Directory.CreateDirectory(dir);
string svg = Path.Combine(dir, "map.svg");
MapPlotExporter.ExportSvg(svg, 800, 600, "Smoke", 1000, doc, vp, [new MapVertex(100, 200)]);
string svgText = File.ReadAllText(svg);
if (!svgText.Contains("<polygon", StringComparison.Ordinal) ||
    !svgText.Contains("<polyline", StringComparison.Ordinal) ||
    !svgText.Contains("<circle", StringComparison.Ordinal))
    Fail("SVG brak geometrii");
Log("OK SVG z geometrią: " + svg);

// Topologia działki
if (!ParcelTopology.TryValidateParcelRing(doc.Parcels[0].Vertices, out string err))
    Fail(err);
Log("OK topologia działki");

// —— GML różnicowe (I/U/D, cykl życia GUGiK) ——
string bdotLayer = doc.Layers.First(l => l.GmlDatabase == GmlDatabaseKind.Bdot).Id;
var baseEntity = new DrawingEntity
{
    LayerId = bdotLayer,
    Kind = DrawingEntityKind.Polyline,
    ObjectCode = "OT_Ogrodzenie",
    Vertices = [new(200, 300), new(220, 300)],
    Attributes =
    {
        ["gmlElement"] = "OT_Ogrodzenie",
        ["gmlNamespace"] = GmlObjectCatalog.NsBdot500,
        ["baza"] = "Bdot",
        ["lokalnyId"] = "diff-base-1"
    }
};
GmlChangeTracking.MarkUnchanged(baseEntity);
doc.Entities.Add(baseEntity);
doc.GmlDiffBaselineUtc = GmlChangeTracking.FormatUtc(DateTime.UtcNow.AddMinutes(-5));

var inserted = new DrawingEntity
{
    LayerId = bdotLayer,
    Kind = DrawingEntityKind.Point,
    ObjectCode = "OT_PunktOOkreslonejWysokosci",
    Vertices = [new(210, 305)],
    Attributes =
    {
        ["gmlElement"] = "OT_PunktOOkreslonejWysokosci",
        ["gmlNamespace"] = GmlObjectCatalog.NsBdot500,
        ["baza"] = "Bdot"
    }
};
GmlChangeTracking.MarkInsert(inserted);
doc.Entities.Add(inserted);

GmlChangeTracking.MarkUpdate(baseEntity);
if (GmlChangeTracking.GetOperation(baseEntity) != GmlChangeOperation.Update)
    Fail("oczekiwano Update na bazowym obiekcie");
if (GmlChangeTracking.GetOperation(inserted) != GmlChangeOperation.Insert)
    Fail("oczekiwano Insert");

string fullGml = Path.Combine(dir, "baza_full.gml");
DrawingGmlExchange.Export(fullGml, doc, GmlDatabaseKind.Bdot);
var (fullEnt, _, _, _) = DrawingGmlExchange.Import(fullGml);
if (fullEnt.Count < 2) Fail($"pełny GML: {fullEnt.Count} obiektów");
Log($"OK GML pełny round-trip: {fullEnt.Count}");

string diffGml = Path.Combine(dir, "baza_diff.gml");
var exp = DrawingGmlDifferentialExchange.Export(diffGml, doc, GmlDatabaseKind.Bdot);
if (exp.Inserted < 1 || exp.Updated < 1)
    Fail($"diff export I={exp.Inserted} U={exp.Updated}");
string diffXml = File.ReadAllText(diffGml);
if (!diffXml.Contains("startWersjaObiekt", StringComparison.Ordinal) &&
    !diffXml.Contains("startObiekt", StringComparison.Ordinal))
    Fail("diff GML bez atrybutów cyklu życia");
if (!diffXml.Contains("differential", StringComparison.OrdinalIgnoreCase))
    Fail("diff GML bez znacznika differential");
Log($"OK GML różnicowy eksport: I={exp.Inserted} U={exp.Updated} D={exp.Deleted}");

// Soft-delete → D w eksporcie
var toDelete = baseEntity.Clone();
GmlChangeTracking.MarkDelete(toDelete);
doc.Entities.RemoveAll(e => e.Id == baseEntity.Id);
doc.DeletedGmlEntities.Add(toDelete);
string diffDel = Path.Combine(dir, "baza_diff_del.gml");
var expDel = DrawingGmlDifferentialExchange.Export(diffDel, doc, GmlDatabaseKind.Bdot);
if (expDel.Deleted < 1) Fail("brak D w eksporcie różnicowym");
string delXml = File.ReadAllText(diffDel);
if (!delXml.Contains("koniecObiekt", StringComparison.Ordinal) &&
    !delXml.Contains("koniecWersjaObiekt", StringComparison.Ordinal))
    Fail("delete GML bez koniecObiekt/koniecWersjaObiekt");
Log($"OK GML różnicowy delete: D={expDel.Deleted}");

// Import różnicowy: nowy + usunięcie
var map = DrawingDocument.CreateDefault();
string mapBdot = map.Layers.First(l => l.GmlDatabase == GmlDatabaseKind.Bdot).Id;
var keep = new DrawingEntity
{
    LayerId = mapBdot,
    Kind = DrawingEntityKind.Line,
    ObjectCode = "OT_Ogrodzenie",
    Vertices = [new(1, 1), new(2, 2)],
    Attributes =
    {
        ["gmlElement"] = "OT_Ogrodzenie",
        ["lokalnyId"] = "office-keep",
        ["baza"] = "Bdot"
    }
};
GmlChangeTracking.MarkUnchanged(keep);
map.Entities.Add(keep);
var doomed = new DrawingEntity
{
    LayerId = mapBdot,
    Kind = DrawingEntityKind.Line,
    ObjectCode = "OT_Ogrodzenie",
    Vertices = [new(3, 3), new(4, 4)],
    Attributes =
    {
        ["gmlElement"] = "OT_Ogrodzenie",
        ["lokalnyId"] = "office-del",
        ["baza"] = "Bdot"
    }
};
GmlChangeTracking.MarkUnchanged(doomed);
map.Entities.Add(doomed);

string officeDiff = Path.Combine(dir, "office_diff.gml");
File.WriteAllText(officeDiff, """
<?xml version="1.0" encoding="utf-8"?>
<gml:FeatureCollection xmlns:gml="http://www.opengis.net/gml/3.2"
  xmlns:bdz="urn:gugik:specyfikacje:gmlas:bazaDanychObiektowTopograficznych500:1.0" gml:id="diff">
  <gml:featureMember>
    <bdz:OT_Ogrodzenie gml:id="PL.Bdot.new1">
      <bdz:lokalnyId>office-new</bdz:lokalnyId>
      <bdz:startObiekt>2026-03-01T10:00:00Z</bdz:startObiekt>
      <bdz:startWersjaObiekt>2026-03-01T10:00:00Z</bdz:startWersjaObiekt>
      <bdz:kodObiektu>OT_Ogrodzenie</bdz:kodObiektu>
      <bdz:geometria>
        <gml:LineString srsName="EPSG:2180"><gml:posList>10 10 20 20</gml:posList></gml:LineString>
      </bdz:geometria>
    </bdz:OT_Ogrodzenie>
  </gml:featureMember>
  <gml:featureMember>
    <bdz:OT_Ogrodzenie gml:id="PL.Bdot.del1">
      <bdz:lokalnyId>office-del</bdz:lokalnyId>
      <bdz:startObiekt>2025-01-01T00:00:00Z</bdz:startObiekt>
      <bdz:startWersjaObiekt>2026-03-01T12:00:00Z</bdz:startWersjaObiekt>
      <bdz:koniecObiekt>2026-03-01T12:00:00Z</bdz:koniecObiekt>
      <bdz:koniecWersjaObiekt>2026-03-01T12:00:00Z</bdz:koniecWersjaObiekt>
      <bdz:kodObiektu>OT_Ogrodzenie</bdz:kodObiektu>
      <bdz:geometria>
        <gml:LineString srsName="EPSG:2180"><gml:posList>3 3 4 4</gml:posList></gml:LineString>
      </bdz:geometria>
    </bdz:OT_Ogrodzenie>
  </gml:featureMember>
</gml:FeatureCollection>
""");

var imp = DrawingGmlDifferentialExchange.ImportInto(map, officeDiff);
if (imp.Inserted < 1) Fail($"diff import Inserted={imp.Inserted}");
if (imp.Deleted < 1) Fail($"diff import Deleted={imp.Deleted}");
if (map.Entities.All(e => GmlChangeTracking.LokalnyId(e) != "office-new"))
    Fail("brak nowego obiektu office-new po imporcie różnicowym");
if (map.Entities.Any(e => GmlChangeTracking.LokalnyId(e) == "office-del"))
    Fail("office-del nadal na mapie po imporcie różnicowym");
if (map.Entities.All(e => GmlChangeTracking.LokalnyId(e) != "office-keep"))
    Fail("office-keep zniknął przy imporcie różnicowym");
Log($"OK GML różnicowy import: {imp.Summary}");

Log("DrawingSmoke: ALL OK");
