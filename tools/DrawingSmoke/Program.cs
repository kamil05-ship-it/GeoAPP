using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;
using GeoAPP.Services.Drawing;
using GeoAPP.ViewModels;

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

// —— GML UX: kategorie → przyciski obiektów + auto narzędzie + modyfikacja ——
if (GmlObjectCatalog.Categories.Count < 5)
    Fail($"za mało kategorii GML: {GmlObjectCatalog.Categories.Count}");
var jezdnia = GmlObjectCatalog.Find("OT_Jezdnia")
    ?? throw new Exception("brak OT_Jezdnia w katalogu");
if (jezdnia.Category != GmlObjectCatalog.CatBdotKomunikacja)
    Fail($"OT_Jezdnia kategoria={jezdnia.Category}");
if (RysowanieViewModel.ToolModeFor(jezdnia) != MapToolMode.Polygon)
    Fail("OT_Jezdnia powinno ustawić Polygon");
var ogrodzenie = GmlObjectCatalog.Find("OT_Ogrodzenie")!;
if (RysowanieViewModel.ToolModeFor(ogrodzenie) != MapToolMode.Polyline)
    Fail("OT_Ogrodzenie powinno ustawić Polyline");
var pkt = GmlObjectCatalog.Find("OT_PunktOOkreslonejWysokosci")!;
if (RysowanieViewModel.ToolModeFor(pkt) != MapToolMode.Point)
    Fail("punkt GML powinien ustawić Point");
int catObjs = GmlObjectCatalog.ForCategory(GmlObjectCatalog.CatBdotKomunikacja).Count();
if (catObjs < 3) Fail($"kategoria komunikacja: {catObjs}");
Log($"OK GML kategorie/przyciski: cats={GmlObjectCatalog.Categories.Count}, komunikacja={catObjs}");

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
// Edycja geometrii / atrybutów = nadal modyfikacja GML (U); Insert zostaje I
baseEntity.Vertices[1] = new MapVertex(225, 301);
GmlChangeTracking.MarkUpdate(baseEntity);
if (GmlChangeTracking.GetOperation(baseEntity) != GmlChangeOperation.Update)
    Fail("ponowna edycja powinna zostać Update");
inserted.Attributes["status"] = "istniejacy";
GmlChangeTracking.MarkUpdate(inserted);
if (GmlChangeTracking.GetOperation(inserted) != GmlChangeOperation.Insert)
    Fail("edycja nowego obiektu nie może zmienić Insert→Update");
Log("OK GML edycja → modyfikacja (U) / Insert zachowany");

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

// —— Szafury: rysowanie / edycja wzoru / edycja kształtu ——
var szafurDoc = DrawingDocument.CreateDefault();
string szafurLayer = szafurDoc.Layers.First(l => l.Name == "Szkic").Id;
var hatchPoly = DrawingSzafurService.CreateEntity(
    szafurLayer,
    [new(0, 0), new(20, 0), new(20, 10), new(0, 10)],
    SzafurPattern.Building);
szafurDoc.Entities.Add(hatchPoly);
if (!DrawingSzafurService.IsSzafur(hatchPoly)) Fail("CreateEntity bez atrybutu szafury");
if (DrawingSzafurService.GetPattern(hatchPoly) != SzafurPattern.Building)
    Fail("wzór Building");

hatchPoly.IsSelected = true;
var editPat = DrawingSzafurService.ApplyToSelected(szafurDoc, SzafurPattern.Pavement);
if (editPat.AppliedCount != 1 || DrawingSzafurService.GetPattern(hatchPoly) != SzafurPattern.Pavement)
    Fail("edycja wzoru szafury");
Log($"OK edycja szafury: {editPat.Summary}");

if (!DrawingSzafurService.MoveVertex(hatchPoly, 1, new MapVertex(22, 1)))
    Fail("MoveVertex");
if (Math.Abs(hatchPoly.Vertices[1].X - 22) > 1e-9) Fail("kształt szafury nieprzesunięty");
var segs = DrawingSzafurService.EnumerateHatchSegments(hatchPoly.Vertices, SzafurPattern.Pavement, 2).Take(5).ToList();
if (segs.Count < 1) Fail("brak segmentów kreskowania");
Log($"OK edycja kształtu szafury + hatch segs={segs.Count}");

string szafurSvg = Path.Combine(dir, "szafur.svg");
var szafurVp = new MapViewport();
szafurVp.SetPixelSize(400, 300);
szafurVp.FitToExtent(-2, -2, 24, 12);
MapPlotExporter.ExportSvg(szafurSvg, 400, 300, "Szafury", 500, szafurDoc, szafurVp, null);
string szafurSvgText = File.ReadAllText(szafurSvg);
if (!szafurSvgText.Contains("szafur-pavement", StringComparison.OrdinalIgnoreCase) &&
    !szafurSvgText.Contains("url(#szafur-", StringComparison.OrdinalIgnoreCase))
    Fail("SVG bez defs/wypełnienia szafury");
Log("OK SVG szafury");

// —— Automatyczna mapa z projektu (DXF + ośrodek + inne) ——
var points = new List<GeoAPP.Models.SurveyPoint>
{
    new("1", "5", "5", "100", "P"),
    new("2", "15", "8", "100.1", "P")
};
string autoDir = Path.Combine(dir, "auto_mapa");
var auto = AutoMapFromProjectService.Create(
    autoDir, szafurDoc, points, projectTitle: "SmokeMapa", officeId: "podgik-warszawa");
if (!auto.Success) Fail(auto.Summary);
if (!File.Exists(Path.Combine(autoDir, "SmokeMapa_mapa.dxf"))) Fail("brak DXF");
if (!File.Exists(Path.Combine(autoDir, "SmokeMapa_mapa.geojson"))) Fail("brak GeoJSON");
if (!Directory.Exists(Path.Combine(autoDir, "osrodek"))) Fail("brak katalogu ośrodek");
if (!File.Exists(Path.Combine(autoDir, "osrodek", "mapa_zasadnicza.dxf"))) Fail("brak DXF ośrodka");
if (!File.Exists(Path.Combine(autoDir, "osrodek", "opis_dla_osrodka.txt"))) Fail("brak opisu ośrodka");
if (auto.SzafurCount < 1) Fail("auto mapa bez szafur");
string gj = File.ReadAllText(Path.Combine(autoDir, "SmokeMapa_mapa.geojson"));
if (!gj.Contains("szafur", StringComparison.OrdinalIgnoreCase)) Fail("GeoJSON bez atrybutu szafur");
Log($"OK auto mapa z projektu: {auto.Summary}");

// —— CAD → GML (heurystyki + review mapping + ośrodek) + HATCH→szafur ——
string cadPath = Path.Combine(dir, "cad_osrodek.dxf");
{
    var cad = new CadDocument();
    cad.Layers.Add(new Layer("Jezdnia"));
    cad.Layers.Add(new Layer("Chodnik"));
    cad.Layers.Add(new Layer("SZAFURY"));
    cad.Layers.Add(new Layer("DEFPOINTS"));
    cad.Entities.Add(new LwPolyline
    {
        IsClosed = true,
        Layer = cad.Layers["Jezdnia"],
        Vertices =
        {
            new LwPolyline.Vertex(new XY(100, 200)),
            new LwPolyline.Vertex(new XY(140, 200)),
            new LwPolyline.Vertex(new XY(140, 212)),
            new LwPolyline.Vertex(new XY(100, 212))
        }
    });
    cad.Entities.Add(new LwPolyline
    {
        IsClosed = true,
        Layer = cad.Layers["Chodnik"],
        Vertices =
        {
            new LwPolyline.Vertex(new XY(100, 212)),
            new LwPolyline.Vertex(new XY(140, 212)),
            new LwPolyline.Vertex(new XY(140, 216)),
            new LwPolyline.Vertex(new XY(100, 216))
        }
    });
    var hatch = new Hatch { Layer = cad.Layers["SZAFURY"], IsSolid = false };
    hatch.Pattern = new HatchPattern("ANSI31");
    var bpath = new Hatch.BoundaryPath();
    bpath.Edges.Add(new Hatch.BoundaryPath.Polyline
    {
        IsClosed = true,
        Vertices = { new XYZ(110, 202, 0), new XYZ(130, 202, 0), new XYZ(130, 210, 0), new XYZ(110, 210, 0) }
    });
    hatch.Paths.Add(bpath);
    cad.Entities.Add(hatch);
    DxfWriter.Write(cadPath, cad, binary: false);
}

var heur = CadGmlLayerHeuristics.ProposeAll(["Jezdnia", "Chodnik", "SZAFURY", "DEFPOINTS"]);
if (heur.First(h => h.SourceLayer == "Jezdnia").GmlObjectCode != "OT_Jezdnia")
    Fail("heurystyka Jezdnia");
if (heur.First(h => h.SourceLayer == "Chodnik").GmlObjectCode != "OT_Chodnik")
    Fail("heurystyka Chodnik");
if (heur.First(h => h.SourceLayer == "DEFPOINTS").Import)
    Fail("DEFPOINTS powinno być wyłączone");
Log("OK heurystyki CAD→GML");

// Fragmenty branżowe (nie tylko dokładne nazwy)
var frag = CadGmlKeywordCatalog.ProposeAll([
    "E_DROG_01", "KRAW_L", "CHOD_N_A", "KONTUR_BUD_12", "GES_WOD_TR"
]);
if (frag.First(h => h.SourceLayer == "E_DROG_01").GmlObjectCode != "OT_Jezdnia")
    Fail("fragment DROG");
if (frag.First(h => h.SourceLayer == "KRAW_L").GmlObjectCode != "OT_Komunikacja")
    Fail("fragment KRAW");
if (frag.First(h => h.SourceLayer == "CHOD_N_A").GmlObjectCode != "OT_Chodnik")
    Fail("fragment CHOD");
if (frag.First(h => h.SourceLayer == "KONTUR_BUD_12").GmlObjectCode != "EGB_Budynek")
    Fail("fragment BUD");
if (!frag.First(h => h.SourceLayer == "GES_WOD_TR").GmlObjectCode.Contains("Wodociag", StringComparison.OrdinalIgnoreCase))
    Fail("fragment GES_WOD");
string kwPath = CadGmlKeywordCatalog.EnsureUserEditableCopy();
if (!File.Exists(kwPath)) Fail("brak cad-gml-keywords.json");
Log($"OK keywords/fragmenty CAD→GML → {Path.GetFileName(kwPath)}");

var preset = CadGmlMappingPresetStore.FromRows("smoke-preset", heur);
CadGmlMappingPresetStore.Save(preset);
if (CadGmlMappingPresetStore.Find("smoke-preset") is null)
    Fail("preset store");
Log("OK preset CAD→GML");

var cadDoc = DrawingDocument.CreateDefault();
string osrodekCad = Path.Combine(dir, "cad_gml_pack");
var cadResult = CadToGmlOsrodekService.ImportAndBuild(
    cadPath, cadDoc, heur, points, outputDirectory: osrodekCad,
    projectTitle: "CadGmlSmoke", officeId: "podgik-warszawa");
if (!cadResult.Success) Fail(cadResult.Summary);
if (cadResult.GmlTagged < 2) Fail($"oczekiwano ≥2 GML, jest {cadResult.GmlTagged}");
if (cadResult.SzafurCount < 1) Fail("brak szafur z HATCH");
if (!File.Exists(Path.Combine(osrodekCad, "osrodek", "mapa_zasadnicza.gml")) &&
    !File.Exists(Path.Combine(osrodekCad, "osrodek", "mapa_zasadnicza_gml.txt")))
    Fail("brak GML/note w paczce ośrodka");
if (!File.Exists(Path.Combine(osrodekCad, "cad_gml_mapping.txt")))
    Fail("brak raportu mapowania");
if (!cadDoc.Entities.Any(e => e.ObjectCode == "OT_Jezdnia"))
    Fail("brak OT_Jezdnia po imporcie");
if (!cadDoc.Entities.Any(DrawingSzafurService.IsSzafur))
    Fail("brak szafury po imporcie HATCH");
Log($"OK CAD→GML ośrodek: {cadResult.Summary}");

// Sam import HATCH
using (var fs = File.OpenRead(cadPath))
{
    var (ents, _) = DrawingDxfExchange.Import(fs, isDwg: false, mappings: null, importHatches: true);
    int h = ents.Count(e => e.Attributes.GetValueOrDefault("fromCadHatch") == "1");
    if (h < 1) Fail("DrawingDxfExchange bez HATCH");
    Log($"OK DXF HATCH import: {h}");
}

// Export szafury → prawdziwy HATCH + reimport
string hatchRound = Path.Combine(dir, "szafur_hatch_roundtrip.dxf");
{
    var exportDoc = DrawingDocument.CreateDefault();
    string lid = exportDoc.Layers.First().Id;
    var szafurEnt = DrawingSzafurService.CreateEntity(
        lid,
        [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 8), new MapVertex(0, 8)],
        SzafurPattern.Building);
    exportDoc.Entities.Add(szafurEnt);
    DrawingDxfExchange.Export(hatchRound, exportDoc);
    using (var fs = File.OpenRead(hatchRound))
    {
        var cadRound = DxfReader.Read(fs);
        int hatchEntities = cadRound.Entities.OfType<Hatch>().Count();
        if (hatchEntities < 1) Fail("export szafury bez HATCH entity");
        Log($"OK HATCH export: CAD hatches={hatchEntities}");
    }
    using (var fs2 = File.OpenRead(hatchRound))
    {
        var (back, _) = DrawingDxfExchange.Import(fs2, isDwg: false, mappings: null, importHatches: true);
        if (back.Count(e => e.Attributes.GetValueOrDefault("fromCadHatch") == "1") < 1)
            Fail("round-trip HATCH→szafur");
        Log("OK HATCH export round-trip reimport");
    }
}

// —— SHP/GeoJSON ↔ szafury (EWMAPA/EWS heurystyki + round-trip → DXF HATCH) ——
if (!DrawingSzafurService.LooksLikeSzafurLayer("Szafurami"))
    Fail("LooksLikeSzafurLayer Szafurami");
if (!DrawingSzafurService.LooksLikeSzafurLayer("Szrafury"))
    Fail("LooksLikeSzafurLayer Szrafury (EWMAPA)");
if (!DrawingSzafurService.LooksLikeSzafurLayer("szrafura_budynki"))
    Fail("LooksLikeSzafurLayer szrafura_*");
if (DrawingSzafurService.LooksLikeSzafurLayer("Jezdnia"))
    Fail("LooksLikeSzafurLayer false positive Jezdnia");
if (!DrawingSzafurService.TryDetectSzafurFromImport(
        "Szafury", null, null, null, out SzafurPattern ewPat) ||
    ewPat != SzafurPattern.Diagonal45)
    Fail("heurystyka warstwy Szafury");
if (DrawingSzafurService.TryDetectSzafurFromImport(
        "Dzialki", null,
        new Dictionary<string, string> { ["kind"] = "Parcel" }, null, out _))
    Fail("Parcel nie powinien być szafurą");
Log("OK heurystyki EWMAPA/EWS szafury");

string ewmapaGj = Path.Combine(dir, "ewmapa_szrafury.geojson");
File.WriteAllText(ewmapaGj, """
{
  "type": "FeatureCollection",
  "features": [
    {
      "type": "Feature",
      "properties": { "layer": "Szrafury", "name": "1" },
      "geometry": {
        "type": "Polygon",
        "coordinates": [[[0,0],[12,0],[12,6],[0,6],[0,0]]]
      }
    },
    {
      "type": "Feature",
      "properties": { "layer": "Dzialki", "kind": "Parcel", "number": "1/1" },
      "geometry": {
        "type": "Polygon",
        "coordinates": [[[20,0],[30,0],[30,8],[20,8],[20,0]]]
      }
    }
  ]
}
""", System.Text.Encoding.UTF8);
var (ewEnts, ewParcels, _) = DrawingVectorExchange.Import(ewmapaGj);
if (ewEnts.Count(DrawingSzafurService.IsSzafur) < 1)
    Fail("GeoJSON Szrafury bez szafury");
if (ewParcels.Count < 1)
    Fail("GeoJSON Dzialki nie zostało działką");
Log($"OK GeoJSON EWMAPA Szrafury→szafur + działka (ents={ewEnts.Count}, parcels={ewParcels.Count})");

string shpDir = Path.Combine(dir, "shp_szafur");
Directory.CreateDirectory(shpDir);
string shpBase = Path.Combine(shpDir, "Szafurami");
{
    var shpDoc = DrawingDocument.CreateDefault();
    if (!shpDoc.Layers.Any(l => l.Name.Equals("Szafury", StringComparison.OrdinalIgnoreCase)))
    {
        shpDoc.Layers.Add(new DrawingLayer { Name = "Szafury" });
    }
    string lid = shpDoc.Layers.First(l => l.Name.Equals("Szafury", StringComparison.OrdinalIgnoreCase)).Id;
    shpDoc.Entities.Add(DrawingSzafurService.CreateEntity(
        lid,
        [new MapVertex(0, 0), new MapVertex(10, 0), new MapVertex(10, 5), new MapVertex(0, 5)],
        SzafurPattern.Building));
    shpDoc.Parcels.Add(new DrawingParcel
    {
        Number = "2/3",
        LayerId = shpDoc.Layers.First().Id,
        Vertices = [new(40, 0), new(50, 0), new(50, 7), new(40, 7)]
    });
    IReadOnlyList<string> written = DrawingVectorExchange.ExportShapefile(shpBase + ".shp", shpDoc);
    if (written.Count < 1) Fail("brak SHP po eksporcie szafur");
    Log($"OK SHP export szafury: {string.Join(", ", written.Select(Path.GetFileName))}");
}

string polyShp = Directory.GetFiles(shpDir, "*polygons*.shp").FirstOrDefault()
                 ?? Directory.GetFiles(shpDir, "Szafurami.shp").FirstOrDefault()
                 ?? "";
if (string.IsNullOrEmpty(polyShp) || !File.Exists(polyShp))
    Fail("brak pliku SHP polygons");
var (shpEnts, shpParcels, _) = DrawingVectorExchange.Import(polyShp);
if (shpEnts.Count(DrawingSzafurService.IsSzafur) < 1)
    Fail("SHP import bez szafury (pola szafur / warstwa)");
if (shpParcels.Count < 1)
    Fail("SHP import zgubił działkę");
if (DrawingSzafurService.GetPattern(shpEnts.First(DrawingSzafurService.IsSzafur)) != SzafurPattern.Building)
    Fail("SHP round-trip wzór Building");
Log($"OK SHP↔szafur round-trip (szafury={shpEnts.Count(DrawingSzafurService.IsSzafur)}, parcels={shpParcels.Count})");

string shpToDxf = Path.Combine(dir, "szafur_from_shp.dxf");
{
    var dxfDoc = DrawingDocument.CreateDefault();
    if (!dxfDoc.Layers.Any(l => l.Name.Equals("Szafury", StringComparison.OrdinalIgnoreCase)))
        dxfDoc.Layers.Add(new DrawingLayer { Name = "Szafury" });
    string szafurLid = dxfDoc.Layers.First(l =>
        l.Name.Equals("Szafury", StringComparison.OrdinalIgnoreCase)).Id;
    foreach (DrawingEntity e in shpEnts)
    {
        e.LayerId = szafurLid;
        dxfDoc.Entities.Add(e);
    }
    DrawingDxfExchange.Export(shpToDxf, dxfDoc);
    using var fs = File.OpenRead(shpToDxf);
    var cad = DxfReader.Read(fs);
    if (cad.Entities.OfType<Hatch>().Count() < 1)
        Fail("SHP→DXF bez HATCH ze szafury");
    Log("OK SHP→szafur→DXF HATCH");
}

// Plik o nazwie EWMAPA bez pól — sama nazwa pliku
string ewShpName = Path.Combine(dir, "Szrafury.geojson");
File.WriteAllText(ewShpName, """
{
  "type": "FeatureCollection",
  "features": [
    {
      "type": "Feature",
      "properties": {},
      "geometry": {
        "type": "Polygon",
        "coordinates": [[[1,1],[4,1],[4,3],[1,3],[1,1]]]
      }
    }
  ]
}
""", System.Text.Encoding.UTF8);
var (byNameEnts, byNameParcels, _) = DrawingVectorExchange.Import(ewShpName);
if (byNameEnts.Count(DrawingSzafurService.IsSzafur) < 1)
    Fail("heurystyka nazwy pliku Szrafury.geojson");
if (byNameParcels.Count != 0)
    Fail("Szrafury.geojson nie powinno tworzyć działek");
Log("OK heurystyka nazwy pliku Szrafury");

Log("DrawingSmoke: ALL OK");
