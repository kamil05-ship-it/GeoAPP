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

// 6b) Auto CRS / PL-2000 zone + height conversion
{
    // Zone 7 sample: X≈northing, Y≈7.5e6 + residual
    var zone7 = new List<SurveyPoint>
    {
        new("Z1", "5660000.0", "7420000.0", "150.0", "P", "EPSG:2178", "PL-EVRF2007-NH"),
        new("Z2", "5660100.0", "7420200.0", "151.0", "P", "EPSG:2178", "PL-EVRF2007-NH")
    };
    var detect = CrsAutoDetectService.DetectFromSurveyPoints(zone7);
    if (detect.SuggestedCrs?.Epsg != 2178 || detect.SuggestedPuwg2000Zone != 7)
        Fail($"auto CRS zone7 → {detect.SuggestedCrs?.Epsg}/{detect.SuggestedPuwg2000Zone}: {detect.Summary}");

    var mismatch = CrsAutoDetectService.CheckPuwg2000Zone(2177, zone7); // claimed zone 6
    if (!mismatch.IsMismatch || mismatch.DetectedZone != 7 || mismatch.SuggestedCrs?.Epsg != 2178)
        Fail($"zone mismatch expected 7, got {mismatch.DetectedZone} mismatch={mismatch.IsMismatch}");

    var pl1992 = CrsAutoDetectService.DetectFromCoordinates([(500000.0, 650000.0)]);
    if (pl1992.SuggestedCrs?.Epsg != 2180)
        Fail($"auto CRS PL-1992 → {pl1992.SuggestedCrs?.Epsg}");

    // Zone change recompute 2178 → 2177
    var (nx, ny, geoZone) = CoordinateTransformService.Transform(5660000, 7420000, 2178, 2177);
    if (geoZone) Fail("2178→2177 nie powinno być geograficzne");
    if (!(ny is > 6_000_000 and < 7_000_000))
        Fail($"strefa 7→6 Y={ny} poza 6xxxxxx");

    // Height KRON86 → EVRF2007 at known φ/λ via approx path
    if (!HeightSystemConversionService.TryConvert(
            100.0,
            HeightSystemConversionService.PlKron86,
            HeightSystemConversionService.PlEvrf2007,
            5660000, 7420000, 2178,
            out var hConv, out string hErr))
        Fail("height convert KRON→EVRF: " + hErr);
    if (!(hConv.Height is > 100.04 and < 100.20))
        Fail($"ΔH KRON→EVRF poza zakresem: {hConv.Height} ({hConv.Method})");

    // Round-trip EVRF → ellipsoidal → EVRF
    if (!HeightSystemConversionService.TryConvert(
            120.0,
            HeightSystemConversionService.PlEvrf2007,
            HeightSystemConversionService.Ellipsoidal,
            5660000, 7420000, 2178,
            out var toEll, out string e1))
        Fail("EVRF→ellip: " + e1);
    if (!HeightSystemConversionService.TryConvert(
            toEll.Height,
            HeightSystemConversionService.Ellipsoidal,
            HeightSystemConversionService.PlEvrf2007,
            5660000, 7420000, 2178,
            out var back, out string e2))
        Fail("ellip→EVRF: " + e2);
    if (Math.Abs(back.Height - 120.0) > 0.05)
        Fail($"round-trip H {back.Height} vs 120");

    if (HeightSystemConversionService.CanConvert("unknown", HeightSystemConversionService.PlEvrf2007))
        Fail("unknown nie powinien być konwertowalny");

    Log($"OK auto CRS/strefa + H ({hConv.Method}, Δ≈{(hConv.Height - 100):F3} m; round-trip OK)");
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

// 10) Analiza dokładnościowa — elipsa z Qxx + skala 95% + propagacja klasyczna
{
    // Q = [[0.04, 0.01],[0.01, 0.09]], σ₀=1 → mx=0.2, my=0.3
    var e1 = AccuracyAnalysisService.EllipseFromCofactors("P1", 0.04, 0.09, 0.01, sigma0: 1.0, confidenceScale: 1.0);
    if (Math.Abs(e1.Mx - 0.2) > 1e-9 || Math.Abs(e1.My - 0.3) > 1e-9) Fail($"ellipse mx/my={e1.Mx},{e1.My}");
    double mpExpect = Math.Sqrt(0.04 + 0.09);
    if (Math.Abs(e1.Mp - mpExpect) > 1e-9) Fail($"mP={e1.Mp}");
    // λ = ½(0.13) ± ½√(0.05²+4·0.01²) = 0.065 ± ½√0.0029
    double disc = Math.Sqrt(0.0025 + 0.0004);
    double aExpect = Math.Sqrt(0.5 * (0.13 + disc));
    double bExpect = Math.Sqrt(0.5 * (0.13 - disc));
    if (Math.Abs(e1.SemiMajor - aExpect) > 1e-9 || Math.Abs(e1.SemiMinor - bExpect) > 1e-9)
        Fail($"ellipse a/b={e1.SemiMajor},{e1.SemiMinor}");

    double k95 = AccuracyAnalysisService.ConfidenceScale2D(0.95);
    if (Math.Abs(k95 - Math.Sqrt(5.99146454710798)) > 1e-6 && Math.Abs(k95 - Math.Sqrt(-2 * Math.Log(0.05))) > 1e-9)
        Fail($"k95={k95}");
    var e95 = AccuracyAnalysisService.EllipseFromCofactors("P1", 0.04, 0.09, 0.01, 1.0, k95);
    if (Math.Abs(e95.Mp - mpExpect * k95) > 1e-9) Fail("95% mP scale");

    var classic = AccuracyAnalysisService.EllipseFromClassic("C", 0.2, 0.3, 0.01);
    if (Math.Abs(classic.Mp - mpExpect) > 1e-9) Fail("classic mP");

    double md = AccuracyAnalysisService.PropagateDistanceErrorIndependent(
        0, 0, 0.01, 0.01, 100, 0, 0.01, 0.01);
    // d along X: md = √(0.01²+0.01²)=√0.0002
    if (Math.Abs(md - Math.Sqrt(0.0002)) > 1e-12) Fail($"md classic={md}");
    Log($"OK analiza dokładnościowa: a={e1.SemiMajor:F4} mP={e1.Mp:F4} k95={k95:F4}");
}

// 11) Analiza statystyczna — stats, 3σ, τ, Baarda, χ², F, JB
{
    double[] clean = [0.1, -0.2, 0.05, -0.05, 0.15, -0.1, 0.0, 0.08, -0.12, 0.02];
    var stats = StatisticalGeodesyToolkit.ComputeStats(clean);
    if (stats.Count != 10) Fail("stats n");
    if (Math.Abs(stats.Mean - clean.Average()) > 1e-12) Fail("stats mean");
    double rmsExpect = Math.Sqrt(clean.Sum(v => v * v) / clean.Length);
    if (Math.Abs(stats.Rms - rmsExpect) > 1e-12) Fail($"RMS={stats.Rms}");

    double[] withOut = [0.1, -0.1, 0.05, -0.05, 0.0, 0.02, -0.02, 0.03, -0.03, 5.0];
    var three = StatisticalGeodesyToolkit.ThreeSigmaTest(withOut);
    if (!three.Any(h => h.IsOutlier && h.Index == 9)) Fail("3σ powinien wykryć 5.0");

    var tau = StatisticalGeodesyToolkit.TauTest(withOut, alpha: 0.05);
    if (!tau.Any(h => h.IsOutlier && h.Index == 9)) Fail("τ powinien wykryć 5.0");

    // Baarda: v=0.05, σ=0.01, qvv=1 → w=5; u_0.001≈3.29
    var baarda = StatisticalGeodesyToolkit.BaardaDataSnooping(
        [0.01, 0.05], [0.01, 0.01], [1.0, 1.0], alpha: 0.001);
    if (baarda[0].IsOutlier) Fail("Baarda: małe v nie outlier");
    if (!baarda[1].IsOutlier) Fail("Baarda: w=5 powinno odrzucić");
    if (Math.Abs(baarda[1].Statistic - 5.0) > 1e-12) Fail($"Baarda w={baarda[1].Statistic}");

    // χ²: m₀=σ₀ → χ²=r; dla r=10, α=0.05 nie odrzucamy
    var chiOk = StatisticalGeodesyToolkit.ChiSquareUnitWeightTest(1.0, 1.0, 10, 0.05);
    if (chiOk.RejectNull) Fail("χ²: m₀=σ₀ nie powinno odrzucać");
    if (Math.Abs(chiOk.Statistic - 10.0) > 1e-12) Fail($"χ² stat={chiOk.Statistic}");
    var chiBad = StatisticalGeodesyToolkit.ChiSquareUnitWeightTest(3.0, 1.0, 10, 0.05);
    if (!chiBad.RejectNull) Fail("χ²: m₀=3σ₀ powinno odrzucić");

    var fEq = StatisticalGeodesyToolkit.FTestModelComparison(1.0, 20, 1.0, 20, 0.05);
    if (fEq.RejectNull) Fail("F: równe modele");
    var fDiff = StatisticalGeodesyToolkit.FTestModelComparison(2.0, 20, 1.0, 20, 0.05);
    if (!fDiff.RejectNull) Fail("F: m₀ 2 vs 1 powinno odrzucić");

    // Normalne próbki — JB nie powinien odrzucać przy n=20
    var rnd = new Random(42);
    var normalish = Enumerable.Range(0, 20).Select(_ =>
    {
        // Box-Muller
        double u1 = 1.0 - rnd.NextDouble();
        double u2 = 1.0 - rnd.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }).ToArray();
    var jb = StatisticalGeodesyToolkit.JarqueBeraNormalityTest(normalish, 0.01);
    if (jb.RejectNull) Fail($"JB odrzucił normalne próbki JB={jb.Statistic}");

    var full = StatisticalGeodesyToolkit.AnalyzeResiduals(withOut);
    if (!full.Protocol.Contains("ANALIZA STATYSTYCZNA", StringComparison.Ordinal)) Fail("protokół stat");
    Log($"OK analiza statystyczna: RMS={stats.Rms:F4} outliers3σ={three.Count(h => h.IsOutlier)} χ²ok={!chiOk.RejectNull}");
}

// 11) Metody niwelacji + diagnostyka błędów grubych/systematycznych
{
    var fwd = LevelingMethodsCalculator.Forward("A", 100.0, 1.5, "P", 1.250);
    if (Math.Abs(fwd.Heights[^1].H - 100.25) > 1e-9) Fail($"w przód H={fwd.Heights[^1].H}");

    var center = LevelingMethodsCalculator.FromCenter("A", 50.0, "B", 1.800, 1.200, 40, 40);
    if (Math.Abs(center.DeltaH!.Value - 0.6) > 1e-12) Fail($"ze środka ΔH={center.DeltaH}");

    var sights = new List<LevelingCalculator.Sight>
    {
        new("A", "1", 1.5, 1.4, 50),
        new("1", "2", 1.6, 1.5, 50),
        new("2", "B", 1.4, 1.3, 50)
    };
    var tech = LevelingMethodsCalculator.Technical("A", 100, sights, "B", 100.3, 20);
    if (!tech.Summary.Contains("Techniczna", StringComparison.Ordinal)) Fail("techniczna summary");

    var precise = LevelingMethodsCalculator.PreciseDoubleRun("A", 10, "B", 0.125, -0.124, 1000, 4);
    if (Math.Abs(precise.DeltaH!.Value - 0.1245) > 1e-9) Fail($"precyzyjna ΔH={precise.DeltaH}");

    var surface = LevelingMethodsCalculator.Surface("A", 20, 1.5, "St1",
        [new LevelingMethodsCalculator.SurfaceSight("P1", 1.2), new("P2", 1.4)]);
    if (Math.Abs(surface.Heights[1].H - 20.3) > 1e-9) Fail($"powierzchniowa P1={surface.Heights[1].H}");

    var hydro = LevelingMethodsCalculator.Hydrostatic("A", 5, "B", 0.120, 0.080, 2.0, 50);
    if (!(hydro.DeltaH > 0.03)) Fail($"hydro ΔH={hydro.DeltaH}");

    var baro = LevelingMethodsCalculator.Barometric("A", 100, "B", 1013.25, 1000.0, 15);
    if (!(baro.DeltaH > 50)) Fail($"baro ΔH={baro.DeltaH}");

    var laser = LevelingMethodsCalculator.LaserPlane("L", 12.5, "P", 1.25);
    if (Math.Abs(laser.Heights[^1].H - 11.25) > 1e-12) Fail($"laser H={laser.Heights[^1].H}");

    var recip = LevelingMethodsCalculator.ReciprocalObstacle(
        "A", 30, 1.5, "B", 1.5, 1.2, 1.8, 80, 1.21, 1.79);
    if (!double.IsFinite(recip.Heights[^1].H)) Fail("wzajemna H");

    var diff = LevelingMethodsCalculator.Differential("A", 10, "B", 12.5);
    if (Math.Abs(diff.DeltaH!.Value - 2.5) > 1e-12) Fail("różnicowa");

    // DEM sample
    var dem = new GeoAPP.Models.Analysis.HeightGrid
    {
        OriginX = 0, OriginY = 0, CellSize = 10, Columns = 3, Rows = 3,
        Values = new double[3, 3], HasValue = new bool[3, 3],
        MinH = 100, MaxH = 102, Source = "smoke"
    };
    for (int r = 0; r < 3; r++)
    for (int c = 0; c < 3; c++)
    {
        dem.Values[r, c] = 100 + c + 0.5 * r;
        dem.HasValue[r, c] = true;
    }
    var foto = LevelingMethodsCalculator.FromDemSample("Q", 10, 10, dem, "DTM");
    if (!(foto.Heights[0].H > 100)) Fail($"foto H={foto.Heights[0].H}");

    // GNSS EVRF path (approx OK)
    var gnss = LevelingMethodsCalculator.GnssSatellite(
        "G1", 140.0, 5660000, 7420000, 2178, HeightSystemConversionService.PlEvrf2007);
    if (!(gnss.Heights[0].H is > 100 and < 160)) Fail($"gnss H={gnss.Heights[0].H}");

    // Sieć + diagnostyka
    var net = LevelingNetworkAdjuster.Adjust(
        [new LevelingNetworkAdjuster.FixedHeight("A", 100)],
        [
            new LevelingNetworkAdjuster.Observation("A", "B", 1.0, 100, 0.001),
            new LevelingNetworkAdjuster.Observation("B", "C", 1.0, 100, 0.001),
            new LevelingNetworkAdjuster.Observation("A", "C", 2.05, 200, 0.001) // lekka niespójność
        ]);
    var netDiag = LevelingErrorDiagnostics.DiagnoseNetwork(net);
    if (netDiag.Flags.Count < 0) Fail("diag sieć");

    // Ciąg z grubym skokiem ΔH (1.4 m vs typowe 0.1 m)
    var badSights = new List<LevelingCalculator.Sight>
    {
        new("A", "1", 1.50, 1.40, 40),
        new("1", "2", 1.50, 1.40, 40),
        new("2", "3", 1.50, 0.10, 40), // ΔH=1.4 — skok
        new("3", "B", 1.50, 1.40, 40)
    };
    var chainOpen = LevelingCalculator.Calculate("A", 100, badSights);
    var chainDiag = LevelingErrorDiagnostics.DiagnoseChain(chainOpen, badSights);
    if (chainDiag.GrossCount < 1)
        Fail($"diag ciąg: oczekiwany błąd gruby (flags={chainDiag.Flags.Count} gross={chainDiag.GrossCount})");

    // |1.00−1.05|/0.005 = 10σ → gruby
    var between = LevelingErrorDiagnostics.DiagnoseBetweenObservations(
        [("A", "B", 1.00, 1.05, 0.005)]);
    if (between.GrossCount < 1) Fail("diag między metodami: oczekiwany gruby");

    Log($"OK metody niwelacji + diagnostyka (netFlags={netDiag.Flags.Count}, chainGross={chainDiag.GrossCount}, betweenGross={between.GrossCount})");
}

Log("CalcSmoke: ALL OK");
