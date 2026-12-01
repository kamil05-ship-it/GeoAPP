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

Log("DrawingSmoke: ALL OK");
