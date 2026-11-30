using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Monitoring;
using GeoAPP.Models.Modeling;
using GeoAPP.Services;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.Monitoring;
using GeoAPP.Services.PointCloud;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Monitoring 0.6.1 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

string dir = Path.Combine(Path.GetTempPath(), "geoapp_mon_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
Directory.CreateDirectory(dir);
string prj = Path.Combine(dir, "smoke.prj");
ProjectArchiveStore.Create(prj, "MonitoringSmoke");

// 1) Synthetic epoch pair + align
var (a, b) = MlsEpochAligner.CreateSyntheticEpochPair(30_000);
Log($"Synthetic epochs: A={a.Count} B={b.Count}");
var align = await MlsEpochAligner.AlignAsync(a, b);
Log(align.Summary);
if (align.MeanDisplacementMeters > 2.0)
    throw new Exception("Alignment displacement too large");

// 2) Registry save/load
var reg = new EpochRegistry();
reg.Items.Add(new EpochRecord
{
    EpochDate = DateTimeOffset.Now.AddMonths(-3),
    Source = EpochSourceKind.Mls,
    Notes = "smoke ref"
});
reg.Items.Add(new EpochRecord
{
    EpochDate = DateTimeOffset.Now,
    Source = EpochSourceKind.Tls,
    Notes = "smoke mov"
});
EpochRegistryStore.Save(prj, reg);
var loaded = EpochRegistryStore.Read(prj);
if (loaded.Items.Count != 2)
    throw new Exception("Registry round-trip failed");
Log($"Registry OK: {loaded.Items.Count} epoki");

// 3) ΔH map
var dh = EpochCompareService.ComputeDeltaHMap(a, align.AlignedMovingCloud);
Log(dh.Summary);
if (dh.Samples.Count < 10)
    throw new Exception("ΔH samples too few");
File.WriteAllText(Path.Combine(dir, "deltaH.csv"), EpochCompareService.ExportDeltaHCsv(dh));

// 4) Control points
var refPts = new[]
{
    new SurveyPoint("1", "10", "20", "100.0", "PK"),
    new SurveyPoint("2", "30", "40", "101.0", "PK"),
};
var movPts = new[]
{
    new SurveyPoint("1", "10.02", "20.01", "100.05", "PK"),
    new SurveyPoint("2", "29.98", "40.02", "101.03", "PK"),
};
var pk = EpochCompareService.CompareControlPoints(refPts, movPts);
Log(pk.Summary);
if (pk.Items.Count != 2)
    throw new Exception("PK compare failed");

// 5) Parcel area delta
var docA = DrawingDocument.CreateDefault();
var docB = DrawingDocument.CreateDefault();
docA.Parcels.Add(new DrawingParcel { Number = "1/2", Vertices = [new(0, 0), new(10, 0), new(10, 10), new(0, 10)] });
docB.Parcels.Add(new DrawingParcel { Number = "1/2", Vertices = [new(0, 0), new(10.2, 0), new(10, 10), new(0, 10)] });
var parcels = EpochCompareService.CompareParcelAreas(docA, docB);
Log($"Parcel Δ: {parcels[0].DeltaArea:F2} m²");

// 6) Differential section
var points = new SurveyPoint[]
{
    new("1", "0", "0", "10", "G"), new("2", "40", "0", "12", "G"),
    new("3", "40", "30", "11", "G"), new("4", "0", "30", "9", "G"),
};
var tin = TinSurfaceBuilder.FromSurveyPoints(points, "A");
var tinB = TinSurfaceBuilder.Decimate(tin.Model, 1.0, "B");
foreach (var v in tinB.Vertices) v.Z += 0.2;
var axis = new List<MapVertex> { new(0, 15), new(40, 15) };
var diffSec = EpochCompareService.ComputeDifferentialSection(tin.Model, tinB, axis, 2);
Log(diffSec.Summary);

// 7) Volume + protocol
var vol = SurfaceVolumeBetween.Compute(tin.Model, tinB, cellSize: 2);
Log(vol.Summary);
string proto = EpochCompareService.BuildProtocolText(loaded.Items[0], loaded.Items[1], pk, dh, parcels, diffSec);
File.WriteAllText(Path.Combine(dir, "protokol.txt"), proto);
Log($"Protocol {proto.Length} chars");

var alarm = EpochCompareService.CheckThreshold(dh, 0.5);
Log(alarm.Message);

Log("Monitoring smoke PASSED");