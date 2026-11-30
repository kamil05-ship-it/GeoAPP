using System.Globalization;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Drawing;

static void Assert(bool cond, string msg)
{
    if (!cond) throw new Exception("FAIL: " + msg);
    Console.WriteLine("OK  " + msg);
}

var square = new List<MapVertex>
{
    new(0, 0), new(10, 0), new(10, 10), new(0, 10)
};
Assert(Math.Abs(DrawingGeometry.PolygonArea(square) - 100) < 1e-9, "area 10x10 = 100");
Assert(Math.Abs(DrawingGeometry.PolygonPerimeter(square) - 40) < 1e-9, "perimeter = 40");
Assert(DrawingGeometry.PointInPolygon(new MapVertex(5, 5), square), "point inside");
Assert(!DrawingGeometry.PointInPolygon(new MapVertex(15, 5), square), "point outside");

var line = new List<MapVertex> { new(0, 0), new(3, 4) };
Assert(Math.Abs(DrawingGeometry.PolylineLength(line) - 5) < 1e-9, "3-4-5 length");

var doc = DrawingDocument.CreateDefault();
string areaLayer = doc.Layers.First(l => l.GeometryKind == DrawingGeometryKind.Area || l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase)).Id;
doc.Parcels.Add(new DrawingParcel
{
    Number = "123/4",
    LayerId = areaLayer,
    Vertices = square.Select(v => v.Clone()).ToList()
});
doc.Entities.Add(new DrawingEntity
{
    Kind = DrawingEntityKind.Line,
    LayerId = doc.Layers[0].Id,
    Vertices = [new MapVertex(0, 0), new MapVertex(100, 0)]
});

var parcelRows = SpatialAnalysisEngine.ParcelReport(doc);
Assert(parcelRows.Count == 1, "parcel report count");
Assert(parcelRows[0].Name == "123/4", "parcel number");
Assert(parcelRows[0].Value == 100.ToString("F3", CultureInfo.InvariantCulture), "parcel area value");

var lenRows = SpatialAnalysisEngine.MeasureLineLengths(doc);
Assert(lenRows.Any(r => Math.Abs((r.NumericValue ?? 0) - 100) < 1e-9), "line length 100");

var points = new[]
{
    new SurveyPoint("A", "1", "1", "0", ""),
    new SurveyPoint("B", "50", "50", "0", ""),
    new SurveyPoint("C", "9", "9", "0", "")
};
var nearest = SpatialAnalysisEngine.NearestProjectPoint(new MapVertex(0, 0), points, _ => true);
Assert(nearest.Count == 1 && nearest[0].Name == "A", "nearest is A");

var inside = SpatialAnalysisEngine.SelectPointsInPolygon(square, points, "sq");
Assert(inside.Any(r => r.PointNumber == "A") && inside.Any(r => r.PointNumber == "C") &&
       inside.All(r => r.PointNumber != "B"), "select in polygon A+C");

var range = SpatialAnalysisEngine.SelectWithinDistance(new MapVertex(0, 0), 2, points, doc, "origin");
Assert(range.Any(r => r.PointNumber == "A"), "A within 2m");

string csv = Path.Combine(Path.GetTempPath(), "analizy-smoke.csv");
string xlsx = Path.Combine(Path.GetTempPath(), "analizy-smoke.xlsx");
AnalysisTableExporter.ExportCsv(csv, parcelRows);
AnalysisTableExporter.ExportXlsx(xlsx, parcelRows);
Assert(File.Exists(csv) && new FileInfo(csv).Length > 10, "csv written");
Assert(File.Exists(xlsx) && new FileInfo(xlsx).Length > 100, "xlsx written");

Console.WriteLine("ALL ANALYSIS SMOKE PASSED");
