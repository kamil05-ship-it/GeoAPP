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

// 8) Wcięcie przestrzenne (kierunek+zenit+skośna, 3 stanowiska, nadliczbowe)
{
    double px = 40, py = 30, ph = 12;
    var controls = new[]
    {
        new SpatialIntersectionCalculator.ControlPoint3D("A", 0, 0, 10),
        new SpatialIntersectionCalculator.ControlPoint3D("B", 100, 0, 10),
        new SpatialIntersectionCalculator.ControlPoint3D("C", 0, 100, 11)
    };
    SpatialIntersectionCalculator.SpatialObservation Obs(string name, double sx, double sy, double sh, double i, double t)
    {
        double dx = px - sx, dy = py - sy;
        double dh = (ph + t) - (sh + i);
        double dxy = Math.Sqrt(dx * dx + dy * dy);
        double s = Math.Sqrt(dxy * dxy + dh * dh);
        double az = IntersectionCalculator.AzimuthRadians(dx, dy);
        double z = Math.Atan2(dxy, dh);
        return new SpatialIntersectionCalculator.SpatialObservation(
            name, az, z, s, i, t, 1e-6, 1e-6, 1e-4);
    }
    var obsExact = new[]
    {
        Obs("A", 0, 0, 10, 1.5, 0),
        Obs("B", 100, 0, 10, 1.5, 0),
        Obs("C", 0, 100, 11, 1.5, 0)
    };
    var sp = SpatialIntersectionCalculator.Adjust(
        SpatialIntersectionCalculator.Mode.Intersection, controls, obsExact);
    if (Math.Abs(sp.X - px) > 1e-3 || Math.Abs(sp.Y - py) > 1e-3 || Math.Abs(sp.H - ph) > 1e-3)
        Fail($"wcięcie przestrzenne XYH={sp.X:F4},{sp.Y:F4},{sp.H:F4}");
    Log("OK wcięcie przestrzenne (exact): " + sp.Summary);

    // Nadliczbowe z szumem — nadal blisko prawdy
    var obsNoise = new[]
    {
        Obs("A", 0, 0, 10, 1.5, 0) with { SlopeDistance = Obs("A", 0, 0, 10, 1.5, 0).SlopeDistance! + 0.01 },
        Obs("B", 100, 0, 10, 1.5, 0),
        Obs("C", 0, 100, 11, 1.5, 0)
    };
    var spN = SpatialIntersectionCalculator.Adjust(
        SpatialIntersectionCalculator.Mode.Intersection, controls, obsNoise);
    if (Math.Abs(spN.X - px) > 0.05 || Math.Abs(spN.Y - py) > 0.05 || Math.Abs(spN.H - ph) > 0.05)
        Fail($"wcięcie przestrzenne noise XYH={spN.X:F3},{spN.Y:F3},{spN.H:F3}");
    if (spN.Redundancy < 1) Fail("wcięcie przestrzenne: oczekiwane nadliczbowe");
    Log($"OK wcięcie przestrzenne (noise) m₀={spN.Sigma0:F4} r={spN.Redundancy}");

    // Stanowisko 3D (odległości skośne + zenity, bez kierunków → u=3)
    double sx = 40, sy = 30, sh = 12;
    SpatialIntersectionCalculator.SpatialObservation FsObs(string name, double tx, double ty, double th)
    {
        double dx = tx - sx, dy = ty - sy;
        double dh = (th + 0) - (sh + 1.5);
        double dxy = Math.Sqrt(dx * dx + dy * dy);
        double s = Math.Sqrt(dxy * dxy + dh * dh);
        double z = Math.Atan2(dxy, dh);
        return new SpatialIntersectionCalculator.SpatialObservation(
            name, null, z, s, 1.5, 0, 1e-6, 1e-6, 1e-4);
    }
    var fsObs = new[]
    {
        FsObs("A", 0, 0, 10),
        FsObs("B", 100, 0, 10),
        FsObs("C", 0, 100, 11)
    };
    var fs3 = SpatialIntersectionCalculator.Adjust(
        SpatialIntersectionCalculator.Mode.FreeStation3D, controls, fsObs);
    if (Math.Abs(fs3.X - sx) > 1e-2 || Math.Abs(fs3.Y - sy) > 1e-2 || Math.Abs(fs3.H - sh) > 1e-2)
        Fail($"stanowisko 3D XYH={fs3.X:F4},{fs3.Y:F4},{fs3.H:F4}");
    Log("OK stanowisko 3D: " + fs3.Summary);
}

// 9) Fotogrametryczne wcięcie przestrzenne (2 wiązki exact + 3. z szumem)
{
    double ox = 10, oy = 20, oz = 5;
    double focal = 100;
    double omega = Math.PI;
    PhotogrammetricSpaceIntersectionCalculator.ImageRay MakeRay(string name, double cx, double cy, double cz)
    {
        double dx = ox - cx, dy = oy - cy, dz = oz - cz;
        double scale = focal / (-dz);
        double ix = dx * scale;
        double iy = -dy * scale;
        return new PhotogrammetricSpaceIntersectionCalculator.ImageRay(
            name, cx, cy, cz, omega, 0, 0, focal, 0, 0, ix, iy);
    }

    var raysExact = new List<PhotogrammetricSpaceIntersectionCalculator.ImageRay>
    {
        MakeRay("L", 0, 20, 50),
        MakeRay("R", 20, 20, 50)
    };
    var fotoExact = PhotogrammetricSpaceIntersectionCalculator.Intersect(raysExact);
    if (Math.Abs(fotoExact.X - ox) > 1e-3 || Math.Abs(fotoExact.Y - oy) > 1e-3 || Math.Abs(fotoExact.Z - oz) > 1e-3)
        Fail($"foto wcięcie XYZ={fotoExact.X:F4},{fotoExact.Y:F4},{fotoExact.Z:F4}");
    Log("OK foto wcięcie (2 wiązki): " + fotoExact.Summary);

    raysExact.Add(MakeRay("M", 10, 0, 55));
    var last = raysExact[^1];
    raysExact[^1] = last with { ImageX = last.ImageX + 0.05 };
    var fotoNoise = PhotogrammetricSpaceIntersectionCalculator.Intersect(raysExact);
    if (Math.Abs(fotoNoise.X - ox) > 0.1 || Math.Abs(fotoNoise.Y - oy) > 0.1 || Math.Abs(fotoNoise.Z - oz) > 0.1)
        Fail($"foto wcięcie noise XYZ={fotoNoise.X:F3},{fotoNoise.Y:F3},{fotoNoise.Z:F3}");
    if (fotoNoise.RayCount != 3) Fail("foto: oczekiwane 3 wiązki");
    Log($"OK foto wcięcie (3 wiązki+noise) RMS={fotoNoise.RmsPerpendicularMeters:F5} m₀={fotoNoise.Sigma0:F4}");
}

Log("CalcSmoke: ALL OK");
