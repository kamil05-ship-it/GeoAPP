using System.Globalization;
using GeoAPP.Models;
using GeoAPP.Services;

static void Log(string m) => Console.WriteLine(m);
static void Fail(string m) => throw new Exception("FAIL: " + m);

Log($"GeoAPP CalcSmoke (faza 3) — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

// 1) Wcięcie odległościowe
{
    var r = IntersectionCalculator.DistanceIntersection(
        0, 0, 100, 0, 80, 60, IntersectionCalculator.Side.Left);
    if (!double.IsFinite(r.X) || !double.IsFinite(r.Y)) Fail("wcięcie odległościowe");
    Log($"OK wcięcie odległościowe: X={r.X:F3} Y={r.Y:F3}");
}

// 2) Ciąg poligonowy jednostronny (2 boki)
{
    double a = Math.PI / 2; // 100ᵍ
    var stations = new List<TraverseCalculator.StationInput>
    {
        new("1", a, 100),
        new("2", a, 100),
        new("3", null, null)
    };
    var tr = TraverseCalculator.Calculate(
        TraverseCalculator.TraverseKind.Jednostronnie,
        stations,
        startX: 0, startY: 0,
        initialAzimuthRadians: 0);
    if (tr.Stations.Count < 3) Fail("ciąg: za mało stacji");
    Log("OK ciąg poligonowy: " + tr.Summary);
}

// 3) Kontrola kątów zamkniętych + L/P
{
    var closed = AngleControlChecker.CheckClosedLeftAngles(
        [Math.PI / 2, Math.PI / 2, Math.PI / 2, Math.PI / 2],
        toleranceGon: 0.5);
    if (Math.Abs(closed.MisclosureRadians) > 1e-9) Fail("kąty zamknięte misclosure");
    bool lp = AngleControlChecker.IsLikelyLeftRightSwap(0.1, 0.1 + Math.PI);
    if (!lp) Fail("wykrywanie L/P ~200ᵍ");
    Log("OK kontrola kątów + L/P");
}

// 4) Domiar biegunowy + redukcja z refrakcją k
{
    var polar = DomiarCalculator.PolarShort(1000, 2000, Math.PI / 4, 50);
    if (Math.Abs(polar.X - (1000 + 50 * Math.Cos(Math.PI / 4))) > 1e-6) Fail("domiar polar");
    var red = DistanceReductionCalculator.Reduce(
        slopeOrMeasured: 100,
        zenithRadians: Math.PI / 2,
        atmosphericPpm: 10,
        refractionK: 0.13);
    if (red.FinalDistance <= 0) Fail("redukcja final");
    if (red.RefractionK is not 0.13) Fail("refrakcja k");
    if (!(red.HeightCorrectionCurvatureRefraction > 0)) Fail("ΔH_cr");
    Log("OK domiar + redukcja k: " + red.Summary);
}

// 5) Wolne stanowisko (3 dystanse)
{
    var controls = new[]
    {
        new FreeStationCalculator.ControlTarget("A", 0, 0),
        new FreeStationCalculator.ControlTarget("B", 100, 0),
        new FreeStationCalculator.ControlTarget("C", 0, 100)
    };
    double sx = 30, sy = 40;
    double dA = Math.Sqrt(sx * sx + sy * sy);
    double dB = Math.Sqrt((sx - 100) * (sx - 100) + sy * sy);
    double dC = Math.Sqrt(sx * sx + (sy - 100) * (sy - 100));
    var obs = new[]
    {
        new FreeStationCalculator.Observation(FreeStationCalculator.ObservationKind.Distance, "A", null, dA, 0.005),
        new FreeStationCalculator.Observation(FreeStationCalculator.ObservationKind.Distance, "B", null, dB, 0.005),
        new FreeStationCalculator.Observation(FreeStationCalculator.ObservationKind.Distance, "C", null, dC, 0.005)
    };
    var fs = FreeStationCalculator.Adjust(
        FreeStationCalculator.Mode.Linear, controls, obs,
        Array.Empty<FreeStationCalculator.PolarShot>());
    if (Math.Abs(fs.StationX - 30) > 0.05 || Math.Abs(fs.StationY - 40) > 0.05)
        Fail($"wolne stanowisko XY={fs.StationX:F3},{fs.StationY:F3}");
    Log("OK wolne stanowisko: " + fs.Summary);
}

// 6) G-7 + CRS
{
    var pts = new List<SurveyPoint>
    {
        new("1", "500000.0", "650000.0", "120.0", "G"),
        new("2", "500100.0", "650000.0", "121.0", "G")
    };
    string g7 = ProtocolDocumentExporter.BuildG7Protocol("Smoke", "Tester", "TS", pts);
    if (!g7.Contains("G-7", StringComparison.Ordinal)) Fail("G-7 protokół");
    // PL-1992 typowe X/Y ≈ 5e5; 2180→4326
    var (x, y, geo) = CoordinateTransformService.Transform(500000, 650000, 2180, 4326);
    if (!geo) Fail("CRS 2180→4326 powinno być geograficzne");
    if (!(x is > 49 and < 55) || !(y is > 14 and < 25)) Fail($"CRS lat/lon={x},{y}");
    Log($"OK G-7 + CRS lat={x.ToString("F5", CultureInfo.InvariantCulture)} lon={y.ToString("F5", CultureInfo.InvariantCulture)}");
}

// 7) Działka
{
    var markers = new[]
    {
        new ParcelCalculator.BoundaryMarker("1", 0, 0),
        new ParcelCalculator.BoundaryMarker("2", 20, 0),
        new ParcelCalculator.BoundaryMarker("3", 20, 10),
        new ParcelCalculator.BoundaryMarker("4", 0, 10)
    };
    var parcel = ParcelCalculator.Compute("1/1", markers);
    if (Math.Abs(parcel.AreaSquareMeters - 200) > 1e-6) Fail($"powierzchnia={parcel.AreaSquareMeters}");
    Log("OK działka: " + parcel.Summary);
}

Log("CalcSmoke: ALL OK");
