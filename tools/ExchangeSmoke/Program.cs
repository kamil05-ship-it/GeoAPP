using System.Xml.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Services.Exchange;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Wymiana branżowa 0.7.0 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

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

// LandXML round-trip
string lx = Path.Combine(dir, "test.xml");
LandXmlExchange.Export(lx, points, drawing, [surf], "road");
var lxIn = LandXmlExchange.Import(lx);
Log("LandXML: " + lxIn.Loss.Summary);
if (lxIn.Points.Count < 2 || lxIn.Parcels.Count < 1)
    throw new Exception("LandXML import incomplete");

// IFC-lite inline
string ifc = Path.Combine(dir, "test_ifc.xml");
File.WriteAllText(ifc, """
<?xml version="1.0"?>
<!-- CRS: EPSG:2180 -->
<IfcLiteExchange>
  <IfcSite Name="Site_smoke">
    <FootPrint>
      <IfcCartesianPoint>100 200 0</IfcCartesianPoint>
      <IfcCartesianPoint>110 200 0</IfcCartesianPoint>
      <IfcCartesianPoint>110 210 0</IfcCartesianPoint>
      <IfcCartesianPoint>100 210 0</IfcCartesianPoint>
    </FootPrint>
    <IfcBuilding Name="B1">
      <FootPrint>
        <IfcCartesianPoint>100 200 0</IfcCartesianPoint>
        <IfcCartesianPoint>110 200 0</IfcCartesianPoint>
        <IfcCartesianPoint>110 210 0</IfcCartesianPoint>
      </FootPrint>
    </IfcBuilding>
    <IfcCartesianPoint>105 205 104.5</IfcCartesianPoint>
  </IfcSite>
</IfcLiteExchange>
""");
var ifcIn = IfcLiteExchange.Import(ifc);
Log("IFC: " + ifcIn.Loss.Summary);
string ifcOut = Path.Combine(dir, "ifc_out.xml");
IfcLiteExchange.ExportPoints(ifcOut, points);

// CityJSON inline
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
Log("Exchange smoke PASSED");