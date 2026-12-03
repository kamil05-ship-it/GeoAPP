using System.Globalization;
using System.Xml.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Exchange;
using GeoAPP.Models.Modeling;
using GeoAPP.Services.Exchange;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Wymiana branżowa 0.7.82 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

string dir = Path.Combine(Path.GetTempPath(), "geoapp_ex_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
Directory.CreateDirectory(dir);

var points = new[]
{
    new SurveyPoint("1", "100", "200", "105", "G"),
    new SurveyPoint("2", "120", "220", "106", "G"),
};
var drawing = DrawingDocument.CreateDefault();
drawing.Parcels.Add(new DrawingParcel
{
    Number = "1/2",
    Vertices = [new(100, 200), new(120, 200), new(120, 220), new(100, 220)]
});
drawing.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Polyline,
    Text = "Oś drogi",
    Vertices = [new(100, 210), new(120, 210)]
});
var surf = new SurfaceModel
{
    Name = "TIN_smoke",
    Vertices =
    [
        new TinVertex { X = 0, Y = 0, Z = 10 },
        new TinVertex { X = 10, Y = 0, Z = 11 },
        new TinVertex { X = 5, Y = 8, Z = 12 }
    ],
    Triangles = [new TinTriangle { A = 0, B = 1, C = 2 }]
};

var anchors = new CrsAnchorSet
{
    CrsCode = "EPSG:2180",
    HeightSystem = "PL-EVRF2007-NH",
    HasSurveyPoint = true,
    SurveyEast = 100,
    SurveyNorth = 200,
    SurveyHeight = 105,
    HasProjectBase = true,
    ProjectBaseEast = 110,
    ProjectBaseNorth = 210,
    ProjectBaseHeight = 0,
    ProjectBaseAngleDeg = 12.5
};

// LandXML round-trip + CRS anchors
string lx = Path.Combine(dir, "test.xml");
LandXmlExchange.Export(lx, points, drawing, [surf], "road", anchors);
var lxIn = LandXmlExchange.Import(lx);
Log("LandXML: " + lxIn.Loss.Summary);
if (lxIn.Points.Count < 2 || lxIn.Parcels.Count < 1)
    throw new Exception("LandXML import incomplete");
if (!lxIn.Anchors.HasSurveyPoint || !lxIn.Anchors.HasProjectBase)
    throw new Exception("LandXML CRS anchors missing");
Log($"LandXML anchors OK CRS={lxIn.Anchors.CrsCode}");

// BIM levels + solids
var bim = new BimLiteDocument { Anchors = anchors };
bim.Levels.Add(new BimLevel { Name = "L0", Elevation = 100 });
bim.Levels.Add(new BimLevel { Name = "L1", Elevation = 103.2 });
var footprint = new List<MapVertex> { new(100, 200), new(110, 200), new(110, 210), new(100, 210) };
bim.Solids.Add(BimSolidBuilder.ExtrudeFootprint(footprint, 100, 103.2, "Wing_A", bim.Levels[0].Id));
bim.Solids.Add(BimSolidBuilder.WallFromCenterline(
    [new(100, 205), new(110, 205)], 0.3, 100, 103.2, "Wall_N", bim.Levels[0].Id));
bim.Solids.Add(BimSolidBuilder.FloorSlab(footprint, bim.Levels[1], 0.25, "Slab_L1"));
bim.Rooms.Add(BimSolidBuilder.RoomFromPolygon(footprint, "R01", bim.Levels[0]));

var rows = QuantityScheduleService.Build(bim);
if (rows.Count < 4) throw new Exception("Quantity schedule incomplete");
Log("Schedule rows=" + rows.Count + " sumV=" + rows.Sum(r => r.VolumeM3).ToString("F2", CultureInfo.InvariantCulture));

// IFC-lite deepen: storeys + walls/slabs + anchors export/import/relink
string ifcOut = Path.Combine(dir, "ifc_model.xml");
IfcLiteExchange.ExportModel(ifcOut, bim, points, "EPSG:2180");
var ifcIn = IfcLiteExchange.Import(ifcOut);
Log("IFC model: " + ifcIn.Loss.Summary + $" L={ifcIn.Bim.Levels.Count} S={ifcIn.Bim.Solids.Count}");
if (ifcIn.Bim.Levels.Count < 2) throw new Exception("IFC storeys missing");
if (ifcIn.Bim.Solids.Count < 2) throw new Exception("IFC solids missing");
if (!ifcIn.Bim.Anchors.HasSurveyPoint) throw new Exception("IFC survey point missing");

string gid = ifcIn.Bim.Levels[0].IfcGlobalId ?? ifcIn.Bim.Levels[0].Id;
ifcIn.Bim.Levels[0].IfcGlobalId = "STOREY_L0";
string ifc2 = Path.Combine(dir, "ifc_model2.xml");
IfcLiteExchange.ExportModel(ifc2, ifcIn.Bim, points);
var relinked = IfcLiteExchange.Relink(ifc2, ifcIn.Bim);
if (relinked.Bim.Levels.All(l => l.IfcGlobalId != "STOREY_L0"))
    throw new Exception("IFC relink lost GlobalId");
Log("IFC relink OK hash=" + relinked.SourceHash);

// legacy ExportPoints still works
string ifcPts = Path.Combine(dir, "ifc_pts.xml");
IfcLiteExchange.ExportPoints(ifcPts, points);

// inline legacy IFC still imports
string ifc = Path.Combine(dir, "test_ifc.xml");
File.WriteAllText(ifc, """
<?xml version="1.0"?>
<!-- CRS: EPSG:2180 -->
<IfcLiteExchange>
  <SurveyPoint><IfcCartesianPoint>100 200 105</IfcCartesianPoint></SurveyPoint>
  <IfcSite Name="Site_smoke">
    <FootPrint>
      <IfcCartesianPoint>100 200 0</IfcCartesianPoint>
      <IfcCartesianPoint>110 200 0</IfcCartesianPoint>
      <IfcCartesianPoint>110 210 0</IfcCartesianPoint>
      <IfcCartesianPoint>100 210 0</IfcCartesianPoint>
    </FootPrint>
    <IfcBuilding Name="B1">
      <IfcBuildingStorey Name="L0" Elevation="100" id="ST0"/>
      <FootPrint>
        <IfcCartesianPoint>100 200 0</IfcCartesianPoint>
        <IfcCartesianPoint>110 200 0</IfcCartesianPoint>
        <IfcCartesianPoint>110 210 0</IfcCartesianPoint>
      </FootPrint>
      <IfcWall Name="W1" BottomZ="100" TopZ="103">
        <FootPrint>
          <IfcCartesianPoint>100 200 100</IfcCartesianPoint>
          <IfcCartesianPoint>110 200 100</IfcCartesianPoint>
          <IfcCartesianPoint>110 200.3 100</IfcCartesianPoint>
          <IfcCartesianPoint>100 200.3 100</IfcCartesianPoint>
        </FootPrint>
      </IfcWall>
    </IfcBuilding>
    <IfcCartesianPoint>105 205 104.5</IfcCartesianPoint>
  </IfcSite>
</IfcLiteExchange>
""");
var ifcLegacy = IfcLiteExchange.Import(ifc);
if (ifcLegacy.Bim.Levels.Count < 1 || ifcLegacy.Bim.Solids.Count < 1)
    throw new Exception("IFC legacy storey/wall import failed");
Log("IFC legacy+storey+wall OK");

// DXF ↔ model
string dxf = Path.Combine(dir, "tin.dxf");
DxfModelBridge.ExportTin(dxf, surf);
var dxfIn = DxfModelBridge.Import(dxf);
if (dxfIn.Surface is null || dxfIn.FaceCount < 1)
    throw new Exception("DXF 3DFACE round-trip failed");
Log($"DXF TIN faces={dxfIn.FaceCount} vtx={dxfIn.Surface.Vertices.Count}");

string dxfSolids = Path.Combine(dir, "solids.dxf");
DxfModelBridge.ExportSolids(dxfSolids, bim.Solids);
if (!File.Exists(dxfSolids) || new FileInfo(dxfSolids).Length < 100)
    throw new Exception("DXF solids export empty");

// mesh from solid
var mesh = BimSolidBuilder.ToMesh(bim.Solids[0]);
if (mesh.Triangles.Count < 4) throw new Exception("Solid mesh too small");

// as-built package
string pkgDir = Path.Combine(dir, "asbuilt_pkg");
var pkg = AsBuiltPackageExporter.Export(pkgDir, bim, points, drawing, [surf], zip: true, profile: "building");
if (pkg.Files.Count < 5) throw new Exception("As-built package incomplete");
if (pkg.ZipPath is null || !File.Exists(pkg.ZipPath)) throw new Exception("As-built ZIP missing");
Log($"As-built package files={pkg.Files.Count} zip={Path.GetFileName(pkg.ZipPath)}");

// CityJSON inline (compat)
string cj = Path.Combine(dir, "test.json");
File.WriteAllText(cj, """
{
  "type": "CityJSON",
  "version": "2.0",
  "vertices": [[0,0,0],[10,0,0],[10,10,0],[0,10,0]],
  "CityObjects": {
    "b1": {
      "type": "Building",
      "attributes": { "height": 12.5 },
      "geometry": [{
        "type": "Solid",
        "lod": "0",
        "boundaries": [[[0,1,2,3]]]
      }]
    }
  }
}
""");
var cjIn = CityJsonLiteExchange.Import(cj);
Log("CityJSON: " + cjIn.Loss.Summary);
if (cjIn.Buildings.Count < 1)
    throw new Exception("CityJSON import failed");
string cjOut = Path.Combine(dir, "cj_out.json");
CityJsonLiteExchange.Export(cjOut, drawing, lod: 0);

Log("Attribute map: " + ExchangeAttributeMap.MapGeoAppToIfc("ParcelNumber"));

// TurboMAP: TMX round-trip + pikiety TXT + detekcja .kcd
drawing.CrsCode = "EPSG:2180";
string tmx = Path.Combine(dir, "turbomap.tmx");
TurboMapExchange.Export(tmx, points, drawing, alsoWriteCompanionPikiety: true);
if (TurboMapExchange.Detect(tmx) != TurboMapExchange.DetectedKind.TurboMapXml)
    throw new Exception("TurboMAP TMX detect failed");
var tmIn = TurboMapExchange.Import(tmx);
Log("TurboMAP TMX: " + tmIn.Loss.Summary + " · " + tmIn.FormatNote);
if (tmIn.Points.Count < 2 || tmIn.Parcels.Count < 1 || tmIn.Entities.Count < 1)
    throw new Exception("TurboMAP TMX round-trip incomplete");

string pikiety = Path.Combine(dir, "turbomap.txt");
if (!File.Exists(pikiety))
    throw new Exception("TurboMAP companion pikiety TXT missing");
if (TurboMapExchange.Detect(pikiety) != TurboMapExchange.DetectedKind.PikietyText)
    throw new Exception("TurboMAP pikiety detect failed");
var pkIn = TurboMapExchange.Import(pikiety);
if (pkIn.Points.Count < 2)
    throw new Exception("TurboMAP pikiety import failed");
Log($"TurboMAP pikiety OK pkt={pkIn.Points.Count}");

// PL comma + semicolon variant
string pikietyPl = Path.Combine(dir, "pikiety_pl.csv");
File.WriteAllText(pikietyPl, "10;5550000,123;6500000,456;105,12;G\n11;5550010,000;6500010,500;106,00;S\n");
var pkPl = TurboMapExchange.Import(pikietyPl);
if (pkPl.Points.Count < 2)
    throw new Exception("TurboMAP PL-comma pikiety failed");
Log("TurboMAP PL pikiety OK");

string kcd = Path.Combine(dir, "dummy.kcd");
File.WriteAllText(kcd, "KCD binary placeholder");
if (TurboMapExchange.Detect(kcd) != TurboMapExchange.DetectedKind.NativeKcdUnsupported)
    throw new Exception("TurboMAP .kcd detect failed");
var kcdIn = TurboMapExchange.Import(kcd);
if (kcdIn.Kind != TurboMapExchange.DetectedKind.NativeKcdUnsupported || kcdIn.Loss.Skipped.Count < 1)
    throw new Exception("TurboMAP .kcd should report unsupported");
Log("TurboMAP .kcd detect OK (unsupported as expected)");

Log("Exchange smoke PASSED");
