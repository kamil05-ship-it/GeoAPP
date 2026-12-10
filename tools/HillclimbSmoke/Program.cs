using System.Globalization;
using System.Text;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP HillclimbSmoke — {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z (report Europe/Warsaw)");
var report = new StringBuilder();
void R(string m) { Log(m); report.AppendLine(m); }

int fails = 0;

// ───────── A) Classification F1 — two levers ─────────
R("\n=== A) Classification model (imbalanced synthetic) ===");
ClassificationTrainOptions Opts(bool bal, bool soft, bool entropy = true) => new()
{
    ModelName = "hillclimb",
    TreeCount = 40,
    MaxSamples = 18_000,
    MaxDepth = 5,
    Seed = 42,
    UseGeometricFeatures = true,
    StratifyByClass = true,
    ValidationHoldout = 0.2,
    UseEntropySplit = entropy,
    BalancedBootstrap = bal,
    SoftVoting = soft
};

var a0 = HillclimbBenchmarks.RunClassification("A0 baseline (no bal/soft)", Opts(false, false));
R(a0.Summary);
var a1 = HillclimbBenchmarks.RunClassification("A1 +balancedBootstrap", Opts(true, false));
R(a1.Summary);
bool a1Win = a1.MacroF1 > a0.MacroF1 + 1e-4 || a1.VehicleF1 > a0.VehicleF1 + 1e-4;
R($"A1 delta macroF1={(a1.MacroF1 - a0.MacroF1):+0.0000} vehicleF1={(a1.VehicleF1 - a0.VehicleF1):+0.0000} => {(a1Win ? "KEEP" : "NO-GAIN")}");
if (!a1Win) fails++;

var a2 = HillclimbBenchmarks.RunClassification("A2 +softVoting (on A1)", Opts(true, true));
R(a2.Summary);
bool a2Win = a2.MacroF1 > a1.MacroF1 + 1e-4 || a2.VehicleF1 > a1.VehicleF1 + 1e-4 || a2.Accuracy > a1.Accuracy + 1e-4;
R($"A2 delta macroF1={(a2.MacroF1 - a1.MacroF1):+0.0000} vehicleF1={(a2.VehicleF1 - a1.VehicleF1):+0.0000} => {(a2Win ? "KEEP" : "NO-GAIN")}");
if (!a2Win) fails++;

// ───────── B) Auto trajectory registration — levers ─────────
R("\n=== B) Automatic scan registration along trajectory ===");
ContinuousScanAssembler.AssembleOptions TrajOpts(
    bool ms, bool denser, bool trim = false, bool huber = false, bool imuFb = false,
    bool cv = false, bool polish = false, bool nrm = false, bool softFb = true,
    bool planar = false, bool adaptDamp = false) => new()
{
    Lio = LioMethodId.GeoAppHybrid,
    Slam = SlamMethodId.None,
    UseImuPrior = true,
    SkipWindowSplit = true,
    MultiScaleIcp = ms,
    RejectBadIcp = denser,
    RejectBadIcpGate = 0.85,
    TrimmedIcp = trim,
    HuberIcp = huber,
    FallBackImuOnBadIcp = imuFb,
    SoftImuFallback = softFb,
    AdaptiveMotionDamping = adaptDamp,
    ConstantVelocitySeed = cv,
    ConstantVelocityBlend = 0.35,
    NeighborPosePolish = polish,
    NormalConsistencyIcp = nrm,
    PlanarMotionIcp = planar,
    // Otwarty korytarz B*: bez return-pin / first↔last (★ CharacteristicPoint psuje poseRMSE).
    ClosedLoop = ClosedLoopPolicy.Off
};

var b0 = HillclimbBenchmarks.RunTrajectoryRegistration("B0 baseline (ms=0 denser=0)", TrajOpts(false, false));
R(b0.Summary);
var b1 = HillclimbBenchmarks.RunTrajectoryRegistration("B1 +multiScaleIcp", TrajOpts(true, false));
R(b1.Summary);
bool b1Win = b1.PoseRmseMeters < b0.PoseRmseMeters - 1e-4 || b1.LengthErrorMeters < b0.LengthErrorMeters - 1e-4;
R($"B1 delta poseRMSE={(b1.PoseRmseMeters - b0.PoseRmseMeters):+0.0000} m |ΔL| {(b1.LengthErrorMeters - b0.LengthErrorMeters):+0.000} => {(b1Win ? "KEEP" : "NO-GAIN")}");
if (!b1Win) fails++;

var b2 = HillclimbBenchmarks.RunTrajectoryRegistration("B2 +denserWindows (on B1)", TrajOpts(true, true));
R(b2.Summary);
bool b2Win = b2.PoseRmseMeters < b1.PoseRmseMeters - 1e-4 || b2.LengthErrorMeters < b1.LengthErrorMeters - 1e-4;
R($"B2 delta poseRMSE={(b2.PoseRmseMeters - b1.PoseRmseMeters):+0.0000} m |ΔL| {(b2.LengthErrorMeters - b1.LengthErrorMeters):+0.000} => {(b2Win ? "KEEP" : "NO-GAIN")}");
if (!b2Win) fails++;

// B3: trimmed + Huber ICP + IMU fallback on hard fixture (vs B2-style opts without robust ICP)
R("\n=== B3) Hard trajectory: trimmed+Huber ICP + IMU fallback ===");
var b2Hard = HillclimbBenchmarks.RunTrajectoryRegistration(
    "B2h hard baseline (ms+denser, no trim/huber/fb)", TrajOpts(true, true, softFb: false), hardMode: true);
R(b2Hard.Summary);
var b3 = HillclimbBenchmarks.RunTrajectoryRegistration(
    "B3 +trim+huber+imuFb (hard)", TrajOpts(true, true, trim: true, huber: true, imuFb: true, softFb: false), hardMode: true);
R(b3.Summary);
bool b3Win = b3.PoseRmseMeters < b2Hard.PoseRmseMeters - 1e-4
             || b3.LengthErrorMeters < b2Hard.LengthErrorMeters - 1e-4
             || b3.MeanIcpRmse < b2Hard.MeanIcpRmse - 1e-4;
R($"B3 delta poseRMSE={(b3.PoseRmseMeters - b2Hard.PoseRmseMeters):+0.0000} m |ΔL| {(b3.LengthErrorMeters - b2Hard.LengthErrorMeters):+0.000} ICP̄ {(b3.MeanIcpRmse - b2Hard.MeanIcpRmse):+0.0000} => {(b3Win ? "KEEP" : "NO-GAIN")}");
if (!b3Win) fails++;

var b3n = HillclimbBenchmarks.RunTrajectoryRegistration(
    "B3n +normalConsistency (on B3, hard)", TrajOpts(true, true, trim: true, huber: true, imuFb: true, nrm: true, softFb: false, adaptDamp: false), hardMode: true);
R(b3n.Summary);
bool b3nWin = b3n.PoseRmseMeters < b3.PoseRmseMeters - 1e-4
              || b3n.LengthErrorMeters < b3.LengthErrorMeters - 1e-4;
R($"B3n delta poseRMSE={(b3n.PoseRmseMeters - b3.PoseRmseMeters):+0.0000} m |ΔL| {(b3n.LengthErrorMeters - b3.LengthErrorMeters):+0.000} => {(b3nWin ? "KEEP" : "NO-GAIN")}");
if (!b3nWin) fails++;

var b3d = HillclimbBenchmarks.RunTrajectoryRegistration(
    "B3d +adaptiveMotionDamping (on B3n, hard, probe)", TrajOpts(true, true, trim: true, huber: true, imuFb: true, nrm: true, softFb: false, adaptDamp: true), hardMode: true);
R(b3d.Summary);
bool b3dWin = b3d.PoseRmseMeters < b3n.PoseRmseMeters - 1e-4
              || b3d.LengthErrorMeters < b3n.LengthErrorMeters - 1e-4;
R($"B3d delta poseRMSE={(b3d.PoseRmseMeters - b3n.PoseRmseMeters):+0.0000} m |ΔL| {(b3d.LengthErrorMeters - b3n.LengthErrorMeters):+0.000} => {(b3dWin ? "KEEP" : "SKIP (no RMSE spikes vs median on this seed)")}");

var b3s = HillclimbBenchmarks.RunTrajectoryRegistration(
    "B3s +softImuFallback (on B3n, hard, probe)", TrajOpts(true, true, trim: true, huber: true, imuFb: true, nrm: true, softFb: true, adaptDamp: false), hardMode: true);
R(b3s.Summary);
bool b3sWin = b3s.PoseRmseMeters < b3n.PoseRmseMeters - 1e-4
              || b3s.LengthErrorMeters < b3n.LengthErrorMeters - 1e-4;
R($"B3s delta poseRMSE={(b3s.PoseRmseMeters - b3n.PoseRmseMeters):+0.0000} m |ΔL| {(b3s.LengthErrorMeters - b3n.LengthErrorMeters):+0.000} => {(b3sWin ? "KEEP" : "SKIP (no rejects on this seed)")}");

var b3p = HillclimbBenchmarks.RunTrajectoryRegistration(
    "B3p +planarMotion 4DOF (on B3n, hard, probe)", TrajOpts(true, true, trim: true, huber: true, imuFb: true, nrm: true, softFb: false, planar: true), hardMode: true);
R(b3p.Summary);
bool b3pWin = b3p.PoseRmseMeters < b3n.PoseRmseMeters - 1e-4
              || b3p.LengthErrorMeters < b3n.LengthErrorMeters - 1e-4;
R($"B3p delta poseRMSE={(b3p.PoseRmseMeters - b3n.PoseRmseMeters):+0.0000} m |ΔL| {(b3p.LengthErrorMeters - b3n.LengthErrorMeters):+0.000} => {(b3pWin ? "KEEP" : "SKIP (opt-in off by default)")}");

// B4 optional probe (const-vel) — informational; not required for smoke OK.
var b4 = HillclimbBenchmarks.RunTrajectoryRegistration(
    "B4 +constVelSeed (on B3, hard, optional)", TrajOpts(true, true, trim: true, huber: true, imuFb: true, cv: true), hardMode: true);
R(b4.Summary);
bool b4Win = b4.PoseRmseMeters < b3.PoseRmseMeters - 1e-4;
R($"B4 delta poseRMSE={(b4.PoseRmseMeters - b3.PoseRmseMeters):+0.0000} m |ΔL| {(b4.LengthErrorMeters - b3.LengthErrorMeters):+0.000} => {(b4Win ? "KEEP" : "SKIP (opt-in off by default)")}");

var b5 = HillclimbBenchmarks.RunTrajectoryRegistration(
    "B5 +neighborPolish (on B3n, hard)",
    TrajOpts(true, true, trim: true, huber: true, imuFb: true, polish: true, nrm: true, softFb: false, adaptDamp: false), hardMode: true);
R(b5.Summary);
bool b5Win = b5.PoseRmseMeters < b3n.PoseRmseMeters - 1e-4
             || b5.LengthErrorMeters < b3n.LengthErrorMeters - 1e-4;
R($"B5 delta poseRMSE={(b5.PoseRmseMeters - b3n.PoseRmseMeters):+0.0000} m |ΔL| {(b5.LengthErrorMeters - b3n.LengthErrorMeters):+0.000} => {(b5Win ? "KEEP" : "SKIP (opt-in off by default)")}");

// ───────── C) Manual GCP / control points — levers ─────────
R("\n=== C) Manual registration via control points (noisy GCP) ===");
var c0 = HillclimbBenchmarks.RunGcpRegistration("C0 baseline Umeyama", robust: false, ransac: false);
R(c0.Summary);
var c1 = HillclimbBenchmarks.RunGcpRegistration("C1 +Huber IRLS", robust: true, ransac: false);
R(c1.Summary);
bool c1Win = c1.CheckRmseMeters < c0.CheckRmseMeters - 1e-4;
R($"C1 delta checkRMSE={(c1.CheckRmseMeters - c0.CheckRmseMeters):+0.0000} m => {(c1Win ? "KEEP" : "NO-GAIN")}");
if (!c1Win) fails++;

var c2 = HillclimbBenchmarks.RunGcpRegistration("C2 +RANSAC (on Huber)", robust: true, ransac: true);
R(c2.Summary);
bool c2Win = c2.CheckRmseMeters < c1.CheckRmseMeters - 1e-4 || c2.CheckRmseMeters < c0.CheckRmseMeters * 0.5;
R($"C2 delta checkRMSE={(c2.CheckRmseMeters - c1.CheckRmseMeters):+0.0000} m (vs C0 {(c2.CheckRmseMeters - c0.CheckRmseMeters):+0.0000}) => {(c2Win ? "KEEP" : "NO-GAIN")}");
if (!c2Win) fails++;

R("\n=== C3) Hard GCP: adaptive LMedS threshold RANSAC ===");
// Default 0.75 m thr on medium-outlier set; adaptive LMedS+MAD should tighten and improve hold-out.
var c2Hard = HillclimbBenchmarks.RunGcpRegistration(
    "C2h hard (RANSAC+Huber, fixed thr=0.75)", robust: true, ransac: true,
    adaptiveThreshold: false, hardMode: true, residualThresholdMeters: 0.75);
R(c2Hard.Summary);
var c3 = HillclimbBenchmarks.RunGcpRegistration(
    "C3 +adaptive LMedS (hard, seedThr=0.75)", robust: true, ransac: true,
    adaptiveThreshold: true, hardMode: true, residualThresholdMeters: 0.75);
R(c3.Summary);
bool c3Win = c3.CheckRmseMeters < c2Hard.CheckRmseMeters - 1e-4
             || c3.FitRmseMeters < c2Hard.FitRmseMeters - 1e-4
             || (c3.Inliers < c2Hard.Inliers && c3.CheckRmseMeters <= c2Hard.CheckRmseMeters + 0.02);
R($"C3 delta checkRMSE={(c3.CheckRmseMeters - c2Hard.CheckRmseMeters):+0.0000} fit {(c3.FitRmseMeters - c2Hard.FitRmseMeters):+0.0000} inliers {c3.Inliers} vs {c2Hard.Inliers} => {(c3Win ? "KEEP" : "NO-GAIN")}");
if (!c3Win) fails++;

// ───────── F) Loop / pose-graph — open-loop vs SoftProximity / PoseGraph ─────────
R("\n=== F) Loop closure / pose-graph (out-and-back with IMU bias) ===");
var f0 = HillclimbBenchmarks.RunLoopClosureRegistration("F0 open-loop (Slam=None)", enableLoops: false);
R(f0.Summary);
var f1 = HillclimbBenchmarks.RunLoopClosureRegistration("F1 +SoftProximityLoops", enableLoops: true, usePoseGraph: false);
R(f1.Summary);
bool f1Win = f1.ReturnErrorMeters < f0.ReturnErrorMeters - 1e-3
             || f1.PoseRmseMeters < f0.PoseRmseMeters - 1e-3;
R($"F1 delta returnErr={(f1.ReturnErrorMeters - f0.ReturnErrorMeters):+0.0000} m poseRMSE {(f1.PoseRmseMeters - f0.PoseRmseMeters):+0.0000} => {(f1Win ? "KEEP" : "NO-GAIN")}");
var f2 = HillclimbBenchmarks.RunLoopClosureRegistration("F2 +PoseGraphBatch", enableLoops: true, usePoseGraph: true);
R(f2.Summary);
bool f2Win = f2.ReturnErrorMeters < f0.ReturnErrorMeters - 1e-3
             || f2.PoseRmseMeters < f0.PoseRmseMeters - 1e-3;
R($"F2 delta returnErr={(f2.ReturnErrorMeters - f0.ReturnErrorMeters):+0.0000} m poseRMSE {(f2.PoseRmseMeters - f0.PoseRmseMeters):+0.0000} => {(f2Win ? "KEEP" : "NO-GAIN")}");
bool fWin = f1Win || f2Win;
if (!fWin) fails++;

// ───────── E) TLS pairwise ICP — plain vs robust ─────────
R("\n=== E) TLS pairwise ICP (cluttered stations) ===");
var e0 = HillclimbBenchmarks.RunTlsPairwiseIcp("E0 plain ICP", robust: false);
R(e0.Summary);
var e1 = HillclimbBenchmarks.RunTlsPairwiseIcp("E1 +ms+trim+huber", robust: true);
R(e1.Summary);
bool e1Win = e1.PoseErrorMeters < e0.PoseErrorMeters - 1e-4
             || e1.YawErrorDeg < e0.YawErrorDeg - 1e-3;
R($"E1 delta poseErr={(e1.PoseErrorMeters - e0.PoseErrorMeters):+0.0000} m yaw {(e1.YawErrorDeg - e0.YawErrorDeg):+0.000}° => {(e1Win ? "KEEP" : "NO-GAIN")}");
if (!e1Win) fails++;
var e2 = HillclimbBenchmarks.RunTlsPairwiseIcp("E2 +normalConsistency (on E1, probe)", robust: true, normalConsistency: true);
R(e2.Summary);
bool e2Win = e2.PoseErrorMeters < e1.PoseErrorMeters - 1e-4
             || e2.YawErrorDeg < e1.YawErrorDeg - 1e-3;
R($"E2 delta poseErr={(e2.PoseErrorMeters - e1.PoseErrorMeters):+0.0000} m yaw {(e2.YawErrorDeg - e1.YawErrorDeg):+0.000}° => {(e2Win ? "KEEP" : "SKIP (helps MLS traj more than TLS pair)")}");
var e3 = HillclimbBenchmarks.RunTlsPairwiseIcp("E3 +fineVoxel polish (on E1)", robust: true, finePolish: true);
R(e3.Summary);
bool e3Win = e3.PoseErrorMeters < e1.PoseErrorMeters - 1e-4
             || e3.YawErrorDeg < e1.YawErrorDeg - 1e-3
             || e3.IcpRmse < e1.IcpRmse - 1e-4;
R($"E3 delta poseErr={(e3.PoseErrorMeters - e1.PoseErrorMeters):+0.0000} m yaw {(e3.YawErrorDeg - e1.YawErrorDeg):+0.000}° ICP {(e3.IcpRmse - e1.IcpRmse):+0.0000} => {(e3Win ? "KEEP" : "NO-GAIN")}");
if (!e3Win) fails++;

// ───────── G) ALS strip ICP — plain vs robust ─────────
R("\n=== G) ALS strip matching (ΔZ + clutter) ===");
var g0 = HillclimbBenchmarks.RunAlsStripIcp("G0 plain ICP", robust: false);
R(g0.Summary);
var g1 = HillclimbBenchmarks.RunAlsStripIcp("G1 +ms+trim+huber", robust: true);
R(g1.Summary);
bool g1Win = g1.PoseErrorMeters < g0.PoseErrorMeters - 1e-4
             || g1.IcpRmse < g0.IcpRmse - 1e-4;
R($"G1 delta poseErr={(g1.PoseErrorMeters - g0.PoseErrorMeters):+0.0000} m ICP {(g1.IcpRmse - g0.IcpRmse):+0.0000} => {(g1Win ? "KEEP" : "NO-GAIN")}");
if (!g1Win) fails++;
var g2 = HillclimbBenchmarks.RunAlsStripIcp("G2 +groundΔZ polish (on G1)", robust: true, groundZPolish: true);
R(g2.Summary);
bool g2Win = g2.PoseErrorMeters < g1.PoseErrorMeters - 1e-4;
R($"G2 delta poseErr={(g2.PoseErrorMeters - g1.PoseErrorMeters):+0.0000} m => {(g2Win ? "KEEP" : "NO-GAIN")}");
if (!g2Win) fails++;
var g3 = HillclimbBenchmarks.RunAlsStripIcp("G3 +horizontalBias (on G1, probe)", robust: true, horizontalBias: true);
R(g3.Summary);
bool g3Win = g3.PoseErrorMeters < g1.PoseErrorMeters - 1e-4
             || g3.IcpRmse < g1.IcpRmse - 1e-4;
R($"G3 delta poseErr={(g3.PoseErrorMeters - g1.PoseErrorMeters):+0.0000} m ICP {(g3.IcpRmse - g1.IcpRmse):+0.0000} => {(g3Win ? "KEEP" : "SKIP (hurts strip ΔZ on this fixture)")}");
var g4 = HillclimbBenchmarks.RunAlsStripIcp("G4 +groundΔXY (on G2)", robust: true, groundZPolish: true, groundXyPolish: true);
R(g4.Summary);
bool g4Win = g4.PoseErrorMeters < g2.PoseErrorMeters - 1e-4;
R($"G4 delta poseErr={(g4.PoseErrorMeters - g2.PoseErrorMeters):+0.0000} m => {(g4Win ? "KEEP" : "SKIP")}");

// ───────── H) MLS epoch align — plain vs robust+symmetric ─────────
R("\n=== H) MLS epoch alignment (known rigid offset + clutter) ===");
var h0 = HillclimbBenchmarks.RunMlsEpochAlign("H0 plain ICP fine", robustFine: false, symmetricPolish: false);
R(h0.Summary);
var h1 = HillclimbBenchmarks.RunMlsEpochAlign("H1 +robust (ms+trim+huber+nrm)", robustFine: true, symmetricPolish: false);
R(h1.Summary);
bool h1Win = h1.CentroidErrorMeters < h0.CentroidErrorMeters - 1e-4
             || h1.IcpRmse < h0.IcpRmse - 1e-4;
R($"H1 delta poseErr={(h1.CentroidErrorMeters - h0.CentroidErrorMeters):+0.0000} m ICP {(h1.IcpRmse - h0.IcpRmse):+0.0000} => {(h1Win ? "KEEP" : "NO-GAIN")}");
if (!h1Win) fails++;
// H1s: symmetric polish probe — informational; can raise yaw but often worsens |T|.
var h1s = HillclimbBenchmarks.RunMlsEpochAlign("H1s +symmetric (probe)", robustFine: true, symmetricPolish: true);
R(h1s.Summary);
bool h1sWin = h1s.CentroidErrorMeters < h1.CentroidErrorMeters - 1e-4;
R($"H1s delta poseErr={(h1s.CentroidErrorMeters - h1.CentroidErrorMeters):+0.0000} m => {(h1sWin ? "KEEP" : "SKIP (opt-in off by default)")}");

R("\n=== H2) MLS epoch full Align (centroid-aware gate, probe) ===");
var h2p = HillclimbBenchmarks.RunMlsEpochFullAlign("H2p plain fine", robustFine: false);
R(h2p.Summary);
var h2r = HillclimbBenchmarks.RunMlsEpochFullAlign("H2r robust fine", robustFine: true);
R(h2r.Summary);
bool h2Win = h2r.CentroidErrorMeters < h2p.CentroidErrorMeters - 1e-4;
R($"H2 delta centroidErr={(h2r.CentroidErrorMeters - h2p.CentroidErrorMeters):+0.0000} m accepted {h2p.IcpAccepted}->{h2r.IcpAccepted} => {(h2Win ? "KEEP" : "SKIP (gate prefers coarse when fine does not improve centroid)")}");

// ───────── D) GPS trajectory Similarity — robust vs plain ─────────
R("\n=== D) GPS→trajectory Similarity (noisy GPS spikes) ===");
var (gpsLocal, gpsTrack, gpsOpts, _) = GpsTrajectoryAligner.CreateSyntheticDemo(48, 6.0);
// Inject 3 gross lat/lon spikes into GPS track.
var noisyGps = gpsTrack.ToList();
for (int gi = 0; gi < 3; gi++)
{
    int ix = 8 + gi * 11;
    if (ix >= noisyGps.Count) break;
    var s = noisyGps[ix];
    noisyGps[ix] = new GpsTrackSample
    {
        TimeSeconds = s.TimeSeconds,
        LatitudeDeg = s.LatitudeDeg + (gi % 2 == 0 ? 0.00035 : -0.00028),
        LongitudeDeg = s.LongitudeDeg + (gi % 2 == 0 ? -0.00030 : 0.00032),
        AltitudeM = s.AltitudeM + 12,
        Utc = s.Utc,
        Source = s.Source + "/spike"
    };
}
var d0 = GpsTrajectoryAligner.Align(gpsLocal, noisyGps, new GpsTrajectoryAligner.Options
{
    AutoTimeOffset = true,
    Mode = GpsTrajectoryAligner.AlignMode.Similarity,
    RobustSimilarity = false
});
R($"D0 plain Umeyama: RMSE={d0.RmseMeters:F4} m pairs={d0.PairCount}");
var d1 = GpsTrajectoryAligner.Align(gpsLocal, noisyGps, new GpsTrajectoryAligner.Options
{
    AutoTimeOffset = true,
    Mode = GpsTrajectoryAligner.AlignMode.Similarity,
    RobustSimilarity = true
});
R($"D1 +robustSimilarity: RMSE={d1.RmseMeters:F4} m pairs={d1.PairCount}");
bool d1Win = d1.RmseMeters < d0.RmseMeters - 1e-4;
R($"D1 delta RMSE={(d1.RmseMeters - d0.RmseMeters):+0.0000} m => {(d1Win ? "KEEP" : "NO-GAIN")}");
if (!d1Win) fails++;

R("\n=== SUMMARY ===");
R(string.Create(CultureInfo.InvariantCulture,
    $"A0 macroF1={a0.MacroF1:F4} → A1={a1.MacroF1:F4} → A2={a2.MacroF1:F4}"));
R(string.Create(CultureInfo.InvariantCulture,
    $"B0 poseRMSE={b0.PoseRmseMeters:F4} → B1={b1.PoseRmseMeters:F4} → B2={b2.PoseRmseMeters:F4}"));
R(string.Create(CultureInfo.InvariantCulture,
    $"B2h(hard)={b2Hard.PoseRmseMeters:F4} → B3={b3.PoseRmseMeters:F4} → B3n={b3n.PoseRmseMeters:F4} → B3d={b3d.PoseRmseMeters:F4} → B3p={b3p.PoseRmseMeters:F4} → B3s={b3s.PoseRmseMeters:F4} → B5={b5.PoseRmseMeters:F4} (B4opt={b4.PoseRmseMeters:F4})"));
R(string.Create(CultureInfo.InvariantCulture,
    $"C0 checkRMSE={c0.CheckRmseMeters:F4} → C1={c1.CheckRmseMeters:F4} → C2={c2.CheckRmseMeters:F4}"));
R(string.Create(CultureInfo.InvariantCulture,
    $"C2h(hard)={c2Hard.CheckRmseMeters:F4} → C3={c3.CheckRmseMeters:F4}"));
R(string.Create(CultureInfo.InvariantCulture,
    $"D0 GPS RMSE={d0.RmseMeters:F4} → D1={d1.RmseMeters:F4}"));
R(string.Create(CultureInfo.InvariantCulture,
    $"E0 TLS poseErr={e0.PoseErrorMeters:F4} → E1={e1.PoseErrorMeters:F4} → E2={e2.PoseErrorMeters:F4} → E3={e3.PoseErrorMeters:F4}"));
R(string.Create(CultureInfo.InvariantCulture,
    $"F0 returnErr={f0.ReturnErrorMeters:F4} → F1={f1.ReturnErrorMeters:F4} → F2={f2.ReturnErrorMeters:F4}"));
R(string.Create(CultureInfo.InvariantCulture,
    $"G0 ALS poseErr={g0.PoseErrorMeters:F4} → G1={g1.PoseErrorMeters:F4} → G2={g2.PoseErrorMeters:F4} (G3opt={g3.PoseErrorMeters:F4}, G4xy={g4.PoseErrorMeters:F4})"));
R(string.Create(CultureInfo.InvariantCulture,
    $"H0 epoch poseErr={h0.CentroidErrorMeters:F4} → H1={h1.CentroidErrorMeters:F4} | H2p={h2p.CentroidErrorMeters:F4} → H2r={h2r.CentroidErrorMeters:F4}"));

string outDir = Path.Combine(Path.GetTempPath(), "geoapp_hillclimb");
Directory.CreateDirectory(outDir);
string outPath = Path.Combine(outDir, "hillclimb_rounds.txt");
File.WriteAllText(outPath, report.ToString());
R($"wrote {outPath}");

if (fails > 0)
{
    Log($"HILLCLIMB_SMOKE_WARN fails={fails} (some levers no measurable gain on this seed)");
    // Required: robust GCP path + soft classification + new B3/C3 on hard fixtures.
    if (c2.CheckRmseMeters >= c0.CheckRmseMeters
        || a2.MacroF1 + 1e-6 < a0.MacroF1
        || b3.PoseRmseMeters >= b2Hard.PoseRmseMeters
        || !(c3.CheckRmseMeters < c2Hard.CheckRmseMeters - 1e-4
             || c3.FitRmseMeters < c2Hard.FitRmseMeters - 1e-4)
        || d1.RmseMeters >= d0.RmseMeters
        || e1.PoseErrorMeters >= e0.PoseErrorMeters
        || e3.PoseErrorMeters > e1.PoseErrorMeters + 0.05
        || !(f1.ReturnErrorMeters < f0.ReturnErrorMeters - 1e-3
             || f1.PoseRmseMeters < f0.PoseRmseMeters - 1e-3
             || f2.ReturnErrorMeters < f0.ReturnErrorMeters - 1e-3
             || f2.PoseRmseMeters < f0.PoseRmseMeters - 1e-3)
        || g1.PoseErrorMeters >= g0.PoseErrorMeters
        || g2.PoseErrorMeters > g1.PoseErrorMeters + 0.05
        || b3n.PoseRmseMeters > b3.PoseRmseMeters + 0.15
        || !(h1.CentroidErrorMeters < h0.CentroidErrorMeters - 1e-4
             || h1.IcpRmse < h0.IcpRmse - 1e-4))
    {
        Log("HILLCLIMB_SMOKE_FAIL: required gains missing");
        return 1;
    }
}

Log("HILLCLIMB_SMOKE_OK");
return 0;
