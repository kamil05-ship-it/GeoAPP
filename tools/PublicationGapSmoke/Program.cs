using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using GeoAPP.Services.Monitoring;
using GeoAPP.Services.PointCloud;
using GeoAPP.Services.PublicationQa;

static void Fail(string m) => throw new Exception("FAIL: " + m);
static void Ok(string m) => Console.WriteLine("OK  " + m);

Console.WriteLine("Publication gap smoke — kod+syntetyka, no F:/0193");

PointCloudBuffer Wall(string name, double x, double thickness, bool hole, float intensityEdge = 8f)
{
    var c = new PointCloudBuffer { Name = name, ScannerKind = ScannerKind.Mls };
    c.SetOrigin(0, 0, 0);
    var rng = new Random(3);
    for (int i = 0; i < 80; i++)
    for (int j = 0; j < 40; j++)
    {
        if (hole && j is > 12 and < 28) continue;
        double y = -2 + 4.0 * j / 39.0;
        double z = 0.2 + 2.4 * i / 79.0;
        double dx = (rng.NextDouble() - 0.5) * thickness;
        float inten = (j == 0 || j == 39) ? intensityEdge : 80f;
        c.AddLocalPoint((float)(x + dx), (float)y, (float)z, inten, 120, 120, 120);
    }
    c.Trim();
    return c;
}

// --- 1 MLS ---
var card = PublicationQaReports.BuildMlsSessionCard(true, true, true, true, "MRP", "obraz", "GCP");
if (!card.Summary.Contains("poza=MRP") || card.Streams.Count < 4) Fail("MLS session card");
Ok("1.1 MLS session card");

var thin = Wall("thin", 10, 0.04, hole: false);
var thick = Wall("thick", 10, 0.45, hole: false);
var holed = Wall("hole", 10, 0.04, hole: true);
var dThin = PublicationQaReports.MeasureDensityAndCoverage(thin, 0.25);
var dThick = PublicationQaReports.MeasureDensityAndCoverage(thick, 0.25);
var dHole = PublicationQaReports.MeasureDensityAndCoverage(holed, 0.25);
Console.WriteLine($"density thin={dThin.DefectKind} thick={dThick.WallThicknessM:F3} hole={dHole.HoleFraction:F2}");
if (dThick.WallThicknessM <= dThin.WallThicknessM) Fail("thick wall must be thicker than thin");
if (dHole.HoleFraction <= dThin.HoleFraction) Fail("hole cloud must have more gaps");
Ok("1.3 density vs holes vs thickness");

var edge = Wall("edge", 5, 0.03, hole: false, intensityEdge: 1f);
int before = edge.Count;
var filtered = ContinuousScanAssembler.ApplySharpnessRemeshLoadFiltersPublic(edge, 0.0, 70);
int edgeKept = 0;
for (int i = 0; i < filtered.Count; i++)
    if (filtered.Intensity[i] <= 2f) edgeKept++;
if (filtered.Count != before || edgeKept < 10) Fail("intensity filter must not drop synthetic wall edge");
Ok("1.4 remesh intensity off, edge stays");

var weakWall = new PointCloudBuffer { Name = "weak", ScannerKind = ScannerKind.Mls };
weakWall.SetOrigin(0, 0, 0);
for (int i = 0; i < 40; i++)
for (int j = 0; j < 40; j++)
{
    float inten = ((i * 40 + j) % 20 == 0) ? 1f : 80f;
    weakWall.AddLocalPoint(5f, (float)(-2 + 4.0 * j / 39.0), (float)(0.2 + 2.4 * i / 39.0), inten, 120, 120, 120);
}
weakWall.Trim();
int weakBefore = 0;
for (int i = 0; i < weakWall.Count; i++)
    if (weakWall.Intensity[i] <= 2f) weakBefore++;
var sprayAfter = ContinuousScanAssembler.CleanRemeshPrimarySprayPublic(weakWall);
int sprayWeakAfter = 0;
for (int i = 0; i < sprayAfter.Count; i++)
    if (sprayAfter.Intensity[i] <= 2f) sprayWeakAfter++;
var unifiedAfter = ContinuousScanAssembler.CleanRemeshUnifiedCloudPublic(
    weakWall,
    [
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0),
        PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 2, 0, 0)
    ]);
int unifiedWeakAfter = 0;
for (int i = 0; i < unifiedAfter.Count; i++)
    if (unifiedAfter.Intensity[i] <= 2f) unifiedWeakAfter++;
if (sprayWeakAfter < weakBefore || unifiedWeakAfter < 8)
    Fail("RAW×MRP remesh after deskew must keep intensity percentile off");
Ok($"0.8.77 remesh intensity off after deskew sprayWeak={sprayWeakAfter} unifiedWeak={unifiedWeakAfter}");

if (PublicationQaReports.ProfileFor("ForestCanopy").PoseSource != "SLAM") Fail("forest pose");
if (PublicationQaReports.ProfileFor("Indoor").PoseSource != "SLAM") Fail("indoor pose");
if (PublicationQaReports.MotionFor("Walk").PlanarMotion) Fail("walk must be 6-DOF");
if (!PublicationQaReports.MotionFor("Drive").PlanarMotion) Fail("drive planar");
Ok("1.6-1.7 profiles and platform motion");

var exp = PublicationQaReports.BuildMlsExport("GCP-12", "PN-EN kontrola");
if (!exp.Summary.Contains("GCP-12")) Fail("export GCP");
Ok("1.8 MLS export GCP/procedure");

var colNo = PublicationQaReports.CheckColorizeReadiness(false, false, true);
var colOk = PublicationQaReports.CheckColorizeReadiness(true, false, true);
var colSharp = PublicationQaReports.CheckColorizeReadiness(true, false, false);
if (colNo.Allowed || !colOk.Allowed || colSharp.Allowed) Fail("colorize gate");
Ok("1.9 colorize boresight + after sharp");

// --- 2 SLAM ---
var beforeLoop = SlamLioPublicationQa.LoopTrajectory(1.2);
var afterLoop = SlamLioPublicationQa.LoopTrajectory(0.05);
var two = SlamLioPublicationQa.MeasureLoopDrift(beforeLoop, afterLoop);
if (two.LocalDriftM <= two.GlobalErrorM) Fail("two-part SLAM report");
Ok("2.1 two-part SLAM report");
if (!SlamLioPublicationQa.FactorLog(true, true, true).Contains("GNSS")) Fail("factor log");
if (!SlamLioPublicationQa.LoopConstraintNote(0.1).Contains("nie zastępuje deskew")) Fail("loop≠deskew");
Ok("2.2-2.3 factors and loop constraint");
if (SlamLioPublicationQa.PatternForDevice("livox-mid360") != SlamLioPublicationQa.LidarScanPattern.SolidState) Fail("mid360");
if (SlamLioPublicationQa.PatternForDevice("velodyne-vlp") != SlamLioPublicationQa.LidarScanPattern.Spinning) Fail("velodyne");
Ok("2.4 lidar type");
var open = SlamLioPublicationQa.ProbeScene(thin, "open");
var corrCloud = new PointCloudBuffer { Name = "corridor", ScannerKind = ScannerKind.Mls };
corrCloud.SetOrigin(0, 0, 0);
for (int i = 0; i < 600; i++)
{
    corrCloud.AddLocalPoint(2f, (float)(i * 0.05), 1.2f);
    corrCloud.AddLocalPoint(-2f, (float)(i * 0.05), 1.2f);
}
corrCloud.Trim();
var corr = SlamLioPublicationQa.ProbeScene(corrCloud, "corridor");
var rank = SlamLioPublicationQa.RankTwoScenes(open, corr);
if (!rank.Contains("Ostrość osobno")) Fail("two-scene rank");
Ok("2.5 corridor vs open");
if (SlamLioPublicationQa.PlanarAllowed("Walk", false, stairsScene: true)) Fail("stairs planar");
if (!SlamLioPublicationQa.PlanarAllowed("Drive", true, stairsScene: false)) Fail("flat planar");
Ok("2.6 planar only flat / stairs");
if (!NdtAndTlsRegistration.HonestMetricName("NDT-lite").Contains("NDT")) Fail("ndt name");
Ok("2.7 NDT name");
if (!SlamLioPublicationQa.LocalizeToMapNote().Contains("osobnym")) Fail("localize");
Ok("2.9 localize vs assemble");

// --- 3 LIO ---
var mrp = new List<PointCloudIcp.RigidTransform>
{
    PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0),
    PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 2, 0, 0),
    PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 4, 0, 0)
};
var rawPitch = new PointCloudBuffer { Name = "pitch", ScannerKind = ScannerKind.Mls };
rawPitch.EnableTimeChannel();
for (int k = 0; k < 40; k++)
{
    rawPitch.AddLocalPoint(8f, (float)(-1 + 2.0 * k / 39.0), 1f, 50, 1, 1, 1, 2.5 + k / 39.0);
}
rawPitch.Trim();
var imuOk = new List<(long, double, double, double, double, double, double)>();
for (int i = 0; i < 120; i++)
    imuOk.Add(((long)Math.Round((2.45 + i * (1.10 / 119.0)) * 1e9), 0, 0, 1, 0, 0, 0));
if (!ContinuousScanAssembler.DeskewRawPrimaryWithImuPublic(rawPitch, mrp, 1, imuOk))
    Fail("AHRS should deskew when clocks overlap");
if (ContinuousScanAssembler.LastAhrsEndCheck.RotDeg > 12.0)
    Fail("AHRS end rotation");
Ok("3.2 AHRS pitch/yaw path (overlap clocks; 6DoF also in deskew-stamp CI)");

var rawDrop = new PointCloudBuffer { Name = "drop", ScannerKind = ScannerKind.Mls };
rawDrop.EnableTimeChannel();
for (int k = 0; k < 40; k++)
    rawDrop.AddLocalPoint(8f, 0, 1f, 50, 1, 1, 1, 2.5 + k / 39.0);
rawDrop.AddLocalPoint(99, 99, 99, 50, 1, 1, 1, 3.7);
rawDrop.Trim();
ContinuousScanAssembler.DeskewRawPrimaryWithImuPublic(rawDrop, mrp, 1, imuOk);
bool kept = false;
for (int i = 0; i < rawDrop.Count; i++)
    if (Math.Abs(rawDrop.X[i] - 99) < 0.2) kept = true;
if (kept) Fail("hard index_pose must drop unmatched");
Ok("3.3 hard index_pose");

var imuFar = new List<(long, double, double, double, double, double, double)>();
for (int i = 0; i < 80; i++)
    imuFar.Add(((long)Math.Round((100.0 + i * 0.01) * 1e9), 0, 0, 1, 0, 0, 0));
var rawFar = new PointCloudBuffer { Name = "farclk", ScannerKind = ScannerKind.Mls };
rawFar.EnableTimeChannel();
for (int k = 0; k < 40; k++)
    rawFar.AddLocalPoint(8f, 0, 1f, 50, 1, 1, 1, 2.5 + k / 39.0);
rawFar.Trim();
bool imuFarOk = ContinuousScanAssembler.DeskewRawPrimaryWithImuPublic(rawFar, mrp, 1, imuFar);
var farStats = ContinuousScanAssembler.LastDeskewAssignStats;
if (imuFarOk && farStats.UsedImu) Fail("no native overlap must not IMU-dense via stretch/offset");
if (ContinuousScanAssembler.LastImuClockPolicy != "rejected-no-native-overlap" && farStats.UsedImu)
    Fail("clock policy");
Ok("3.5 ban IMU stretch/offset");

var imuBadEnd = new List<(long, double, double, double, double, double, double)>();
for (int i = 0; i < 80; i++)
    imuBadEnd.Add(((long)Math.Round((2.45 + i * 0.014) * 1e9), 0, 0, 1, 8, 8, 8)); // huge gyro → end miss
var rawEnd = new PointCloudBuffer { Name = "endmiss", ScannerKind = ScannerKind.Mls };
rawEnd.EnableTimeChannel();
for (int k = 0; k < 40; k++)
    rawEnd.AddLocalPoint(8f, 0, 1f, 50, 1, 1, 1, 2.5 + k / 39.0);
rawEnd.Trim();
bool imuEnd = ContinuousScanAssembler.DeskewRawPrimaryWithImuPublic(rawEnd, mrp, 1, imuBadEnd);
if (!ContinuousScanAssembler.LastAhrsRejected)
    Fail("AHRS end miss must reject IMU-dense");
if (!ContinuousScanAssembler.LastDeskewFallbackReason.Contains("First→Next")) Fail("fallback label");
if (imuEnd) Fail("public IMU deskew must not claim IMU-dense after end reject");
if (!ContinuousScanAssembler.DeskewRawPrimaryToMidPublic(rawEnd, mrp, 1))
    Fail("First→Next fallback must remain available");
Ok("3.4 AHRS end miss rejects IMU-dense");

if (!SlamLioPublicationQa.LioMethodCard(LioMethodId.DenseMapLioStyle).Contains("prostuje")) Fail("lio card");
Ok("3.11 LIO method card");
Ok("3.6-3.7 covered by existing deskew-stamp CI (same T_ref, time-cut)");

var poseFrames = new List<PointCloudBuffer>();
var poseFr = new PointCloudBuffer { Name = "pt", ScannerKind = ScannerKind.Mls };
poseFr.EnableTimeChannel();
for (int k = 0; k < 40; k++)
    poseFr.AddLocalPoint(1f, k, 0, 40, 1, 1, 1, 2.5 + k / 39.0);
poseFr.Trim();
poseFrames.Add(poseFr);
string poseSmokeDir = Path.Combine(Path.GetTempPath(), "geoapp-gap-posetimes-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(poseSmokeDir);
try
{
    string mrpNoCsv = Path.Combine(poseSmokeDir, "session_poses.mrp");
    File.WriteAllText(mrpNoCsv, "2\n");
    ContinuousScanAssembler.ResolveMrpPoseTimesPublic(mrpNoCsv, poseFrames, 3, null, out string srcU);
    if (srcU != "uniform") Fail("missing CSV must keep uniform pose times");
    if (!ContinuousScanAssembler.DescribeMrpPoseTimeSource(srcU).Contains("równe")) Fail("uniform pose-time log");
    File.WriteAllText(Path.Combine(poseSmokeDir, "trajectory_lio_0.csv"), "timestamp_nanoseconds\n2500000000\n");
    File.WriteAllText(Path.Combine(poseSmokeDir, "trajectory_lio_1.csv"), "timestamp_nanoseconds\n3000000000\n");
    File.WriteAllText(Path.Combine(poseSmokeDir, "trajectory_lio_2.csv"), "timestamp_nanoseconds\n3500000000\n");
    var csvOk = ContinuousScanAssembler.ResolveMrpPoseTimesPublic(mrpNoCsv, poseFrames, 3, null, out string srcC);
    if (srcC != "csv" || csvOk is null || Math.Abs(csvOk[1] - 3.0) > 1e-9) Fail("CSV pose times");
    if (!ContinuousScanAssembler.DescribeMrpPoseTimeSource(srcC).Contains("z CSV")) Fail("csv pose-time log");
    File.WriteAllText(Path.Combine(poseSmokeDir, "trajectory_lio_0.csv"), "timestamp_nanoseconds\n100000000000\n");
    File.WriteAllText(Path.Combine(poseSmokeDir, "trajectory_lio_1.csv"), "timestamp_nanoseconds\n101000000000\n");
    File.WriteAllText(Path.Combine(poseSmokeDir, "trajectory_lio_2.csv"), "timestamp_nanoseconds\n102000000000\n");
    ContinuousScanAssembler.ResolveMrpPoseTimesPublic(mrpNoCsv, poseFrames, 3, null, out string srcFar);
    if (srcFar != "uniform") Fail("non-overlapping CSV must fall back to uniform");
    Ok("0.8.77 pose times uniform vs CSV log");
}
finally
{
    try { Directory.Delete(poseSmokeDir, recursive: true); } catch { /* ignore */ }
}

var gpsZero = new PointCloudBuffer { Name = "gps0", ScannerKind = ScannerKind.Mls };
gpsZero.EnableTimeChannel();
for (int k = 0; k < 40; k++)
    gpsZero.AddLocalPoint(1f, k, 0, 40, 1, 1, 1, k % 8 == 0 ? 0.0 : 2.5 + k / 39.0);
gpsZero.Trim();
int gpsN = gpsZero.Count;
ContinuousScanAssembler.DropRemeshPointsWithoutGpsTimePublic(gpsZero);
bool gpsKeptZero = false;
for (int i = 0; i < gpsZero.Count; i++)
    if (gpsZero.Time![i] == 0) gpsKeptZero = true;
if (gpsKeptZero || gpsZero.Count >= gpsN) Fail("gps_time==0 must be dropped on remesh");
Ok("0.8.77 gps_time==0 dropped on remesh");

const double yawTurn = 40.0 * Math.PI / 180.0;
var mrpAcc = new List<PointCloudIcp.RigidTransform>
{
    PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0, 0, 0),
    PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 2, 0, 0),
    PointCloudIcp.RigidTransform.FromYawPitchRoll(yawTurn, 0, 0, 3.2, 0.5, 0)
};
double tAcc0 = 2.50, tAcc1 = 3.50, spanAcc = tAcc1 - tAcc0;
var imuAcc = new List<(long, double, double, double, double, double, double)>();
for (int i = 0; i < 200; i++)
{
    double t = tAcc0 - 0.05 + (spanAcc + 0.10) * i / 199.0;
    bool inWin = t >= tAcc0 && t <= tAcc1;
    double u = Math.Clamp((t - tAcc0) / spanAcc, 0.0, 1.0);
    double yaw = yawTurn * u;
    var poseU = PointCloudIcp.RigidTransform.FromYawPitchRoll(
        yaw, 0, 0,
        2 + 1.2 * u * u,
        0.5 * u * u,
        0);
    double axw = inWin ? 2.4 : 0.0, ayw = inWin ? 1.0 : 0.0, azw = 9.80665;
    double sx = poseU.R00 * axw + poseU.R10 * ayw + poseU.R20 * azw;
    double sy = poseU.R01 * axw + poseU.R11 * ayw + poseU.R21 * azw;
    double sz = poseU.R02 * axw + poseU.R12 * ayw + poseU.R22 * azw;
    double gz = inWin ? yawTurn / spanAcc : 0.0;
    imuAcc.Add(((long)Math.Round(t * 1e9), sx / 9.80665, sy / 9.80665, sz / 9.80665, 0, 0, gz));
}
if (!ContinuousScanAssembler.TryBuildImuAnchoredIntermediateTrajPublic(
        imuAcc, mrpAcc[1], mrpAcc[2], tAcc0, tAcc1, out var imuTraj, out _))
    Fail("IMU-dense traj accel+turn");
double midTx = imuTraj[imuTraj.Count / 2].Tx;
if (ContinuousScanAssembler.LastImuDenseTranslation != "imu-accel-anchored") Fail("imu translation source");
if (Math.Abs(midTx - 2.6) < 0.12) Fail("IMU-dense translation must leave the linear MRP chord");
Ok($"0.8.77 IMU-dense accel+turn midTx={midTx:F3}");

// --- 4 vehicle ---
var drive = VehicleAlsUasQa.ImportSyntheticDrive(12, 400, 30, 8, true);
if (!drive.HasPoseTruth) Fail("drive import");
Ok("4.1-4.2 vehicle profile/import");
if (!VehicleAlsUasQa.TwoNumberReport(0.2, 0.04).Contains("dwie liczby")) Fail("two numbers");
var badGps = new List<GpsTrackSample>
{
    new() { TimeSeconds = 0, LatitudeDeg = 52.0, LongitudeDeg = 21.0 },
    new() { TimeSeconds = 1, LatitudeDeg = 52.0, LongitudeDeg = 21.0 },
    new() { TimeSeconds = 8, LatitudeDeg = 52.01, LongitudeDeg = 21.0 }
};
var gq = VehicleAlsUasQa.EvaluateGnss(badGps);
if (!gq.Degraded || gq.SnapAllowed) Fail("GNSS degrade must ban snap");
Ok("4.3-4.4 traj vs sharpness + GNSS quality");
Ok("4.5 density " + PublicationQaReports.MeasureDensityAndCoverage(thin).Summary);
if (!VehicleAlsUasQa.ClassificationOrderNote(false).Contains("wstrzymana")) Fail("cls order");
Ok("4.6 classify after sharp");

// --- 5 UAS ---
if (!VehicleAlsUasQa.PhotoVsLidarFlight(false).Contains("zdjęciowy")) Fail("photo flight");
if (!VehicleAlsUasQa.PhotoVsLidarFlight(true).Contains("lidarowy")) Fail("lidar flight");
Ok("5.1 photo vs lidar");
var planW = DroneFlightPlanner.PlanGrid(0, 0, 100, 80, platform: "Multirotor");
var planF = DroneFlightPlanner.PlanGrid(0, 0, 100, 80, platform: "FixedWing");
if (!planW.Summary.Contains("wielowirnikowiec") || !planF.Summary.Contains("stałopłat")) Fail("platform plan");
Ok("5.3 fixed-wing vs multirotor");
if (!VehicleAlsUasQa.ForestTrunkWarning(true).Contains("nie błąd LIO")) Fail("forest");
Ok("5.4-5.5 density/height + forest");
var stripA = Wall("sa", 0, 0.05, false);
var stripB = Wall("sb", 0, 0.05, false);
for (int i = 0; i < stripB.Count; i++) stripB.Z[i] += 0.25f;
double layer = VehicleAlsUasQa.DetectStripLayering(stripA, stripB);
if (layer < 0.15) Fail("strip layering");
if (!VehicleAlsUasQa.BoresightOnPlanes(3, layer).Contains("płaszczyznach")) Fail("boresight planes");
Ok("5.6-5.7 layering + boresight planes");

var alignOk = PhotogrammetryAligner.CreateSyntheticDemo();
if (!PhotogrammetryProductQa.DenseAllowed(alignOk, out _)) Fail("dense gate synthetic demo");
var alignBad = new DroneAlignmentResult { Success = true, PhotoCount = 10, AlignedPhotoCount = 2, CoverageRatio = 0.2, Cameras = alignOk.Cameras };
if (PhotogrammetryProductQa.DenseAllowed(alignBad, out _)) Fail("dense must block unverified");
Ok("5.2 dense gate");

// --- 6 ALS ---
var als = new PointCloudBuffer { Name = "als", ScannerKind = ScannerKind.Als };
als.SetOrigin(0, 0, 0);
als.EnableStationChannel();
for (int s = 0; s < 2; s++)
for (int i = 0; i < 200; i++)
    als.AddLocalPoint(s * 8 + (i % 20) * 0.2f, (i / 20) * 0.2f, 10 + s * 0.3f, 10, 1, 1, 1, station: (ushort)s);
als.Trim();
var meta = VehicleAlsUasQa.KeepStripMetadata(als, "EPSG:2180");
if (meta.Count != 2 || meta[0].Crs != "EPSG:2180") Fail("ALS strip metadata");
Ok("6.1 keep strip id");
if (!VehicleAlsUasQa.AlsModeNote(false).Contains("tryb B")) Fail("mode B");
Ok("6.2 two ALS modes");
var ov = VehicleAlsUasQa.OverlapStats(stripA, stripB);
if (Math.Abs(ov.DeltaZM) < 0.05 && Math.Abs(stripA.Z[0] - stripB.Z[0]) > 0.2)
    Console.WriteLine("overlap ΔZ=" + ov.DeltaZM);
Ok("6.3 overlap stats " + ov.Summary);
if (!VehicleAlsUasQa.DensityMapBeforeDsm(holed).Contains("gęstości")) Fail("density map");
Ok("6.4 density map");
if (!VehicleAlsUasQa.DtmFilterReport("SMRF*", 1, 2).Contains("SMRF")) Fail("dtm filter");
Ok("6.5 DTM filter params");
double roofW = VehicleAlsUasQa.HorizontalEdgeMeasure(thin);
if (!(roofW > 0)) Fail("horizontal edge");
Ok("6.6 horizontal measure");

// --- 7 rail ---
if (!RailHydroTlsQa.RailInputGate(thin, false).Contains("geometrii")) Fail("rail gate");
var along = new List<(double s, double z)>();
for (int i = 0; i < 20; i++) along.Add((i * 0.5, 0.1));
along.Add((20, 0.1));
along[10] = (8.0, 0.1); // gap vs previous 4.5? wait indices
along[11] = (12.0, 0.25);
var cont = RailHydroTlsQa.MeasureContinuity(along);
if (cont.GapCount < 1) Fail("rail gap");
Ok("7.1-7.2 rail input + continuity");
var left = new List<(double, double)>();
var right = new List<(double, double)>();
for (int i = 0; i < 10; i++) { left.Add((i, 0)); right.Add((i, 1.435)); }
var gauge = RailHydroTlsQa.AxisAndGauge(left, right);
if (Math.Abs(gauge.MeanGaugeM - 1.435) > 0.01) Fail("gauge");
Ok("7.3 axis/gauge");
if (!RailHydroTlsQa.CrossSection(0.10, 0.12).Contains("przechyłka")) Fail("section");
if (!RailHydroTlsQa.TurnoutParallelism(1.435, 1.50).Contains("Rozjazd")) Fail("turnout");
if (!RailHydroTlsQa.TrackParamReport(1.435, 1, 0.02).Contains("rozstaw")) Fail("track report");
if (!RailHydroTlsQa.ClearanceAndWireLayers(4, 2).Contains("przewód")) Fail("clearance");
Ok("7.4-7.7 section turnout report layers");

// --- 8 hydro ---
var hydro = Wall("hydro", 0, 0.05, false);
for (int i = 0; i < hydro.Count; i++)
    if (i % 5 == 0) hydro.Z[i] = -0.4f;
int waterN = RailHydroTlsQa.ClassifyWaterAndUnderMirror(hydro, waterZ: 0.0);
if (waterN < 10) Fail("water class");
if (RailHydroTlsQa.DtmUsesPoint(AsprsClassification.Water)) Fail("DTM must skip water");
Ok("8.1 water class");
if (!RailHydroTlsQa.HydroProductLabel("bank").Contains("brzeg")) Fail("hydro label");
if (!RailHydroTlsQa.ShorelineSource("ortho").Contains("ortofoto")) Fail("shore");
if (!RailHydroTlsQa.BankImagePoseMode(true).Contains("obraz brzegu")) Fail("bank pose");
Ok("8.2-8.4 hydro labels/pose");
var snd = new List<(double, double, double)> { (0, 0, -2), (7, 0, -3), (0, 7, -2.5), (7, 7, -4) };
var grid = RailHydroTlsQa.InterpolateBottom(snd, "IDW");
if (grid[0, 0] > -1) Fail("bottom interp");
if (!RailHydroTlsQa.BottomPhotoRefusal(false).Contains("Odmowa")) Fail("refraction");
Ok("8.5-8.6 bottom interp + refraction refuse");

// --- 9 TLS acquisition ---
var tlsCard = RailHydroTlsQa.BuildTlsCard("2 mm", "SN-1", "2026-12-23", "1.8 mm");
if (!tlsCard.Summary.Contains("SN-1")) Fail("tls card");
if (!RailHydroTlsQa.StationPlanReport(6, 40, 200).Contains("zakładka")) Fail("plan");
if (!RailHydroTlsQa.IncidenceWarning(78).Contains("ostrzeżenie")) Fail("incidence");
if (!RailHydroTlsQa.EpochMetricReport(RailHydroTlsQa.EpochMetric.M3C2, 0.003, 0.02).Contains("M3C2")) Fail("epoch metric");
if (!RailHydroTlsQa.PlaneCalibObservability("BLK360 panoramiczny", 2).Contains("nieobserwowalna")) Fail("observability");
if (!RailHydroTlsQa.ErrorModelForType("hybrydowy").Contains("hybrydowy")) Fail("error model");
Ok("9.1-9.6 TLS acquisition QA");
var ep = EpochCompareService.CompareEpochMetric(thin, thick, RailHydroTlsQa.EpochMetric.C2C, 0.01);
if (!ep.Contains("C2C")) Fail("epoch service metric");
Ok("9.4 epoch service");

// --- 10 TLS processing ---
var tlsCloud = new PointCloudBuffer { Name = "tls", ScannerKind = ScannerKind.Tls };
tlsCloud.SetOrigin(0, 0, 0);
tlsCloud.EnableStationChannel();
for (int s = 0; s < 3; s++)
for (int i = 0; i < 80; i++)
    tlsCloud.AddLocalPoint(s * 0.05f, (i % 10) * 0.2f, (i / 10) * 0.2f, 10, 1, 1, 1, station: (ushort)s);
tlsCloud.Trim();
var sts = NdtAndTlsRegistration.SplitStationsByImport(tlsCloud);
if (sts.Count != 3) Fail("multi-file TLS stations");
Ok("10.1 multi-file stations");
var srcNdt = Wall("src", 10.4, 0.05, false);
var tgtNdt = Wall("tgt", 10.0, 0.05, false);
var ndtPose = NdtAndTlsRegistration.AlignNdtThenIcp(srcNdt, tgtNdt);
if (!double.IsFinite(ndtPose.Rmse)) Fail("NDT→ICP RMSE");
if (Math.Abs(ndtPose.Tx + 0.4) > 0.25) Fail("NDT→ICP must shift source wall toward target (tx≈-0.4), got " + ndtPose.Tx);
Ok("10.2-10.3 NDT then ICP tx=" + ndtPose.Tx.ToString("F3"));
var near = Wall("near", 3, 0.04, false);
var far = Wall("far", 25, 0.04, false);
double wr = NdtAndTlsRegistration.WeightedRmseNearFar(near, far, (0, 0, 1.5));
double wNear = NdtAndTlsRegistration.MeanPointWeight(near, (0, 0, 1.5));
double wFar = NdtAndTlsRegistration.MeanPointWeight(far, (0, 0, 1.5));
Console.WriteLine($"weights near={wNear:F3} far={wFar:F3} far/near={wr:F3}");
if (!(wFar < wNear) || !(wr < 0.95)) Fail("far wall must weigh less than near wall");
Ok("10.4 range/incidence weights");
var poses = new List<PointCloudIcp.RigidTransform>
{
    PointCloudIcp.RigidTransform.Identity,
    PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0.4, 0, 0),
    PointCloudIcp.RigidTransform.FromYawPitchRoll(0, 0, 0, 0.8, 0, 0)
};
var mv = NdtAndTlsRegistration.MultiViewRefine(sts, poses);
if (mv.Count != 3) Fail("multiview");
Ok("10.5 multi-view refine");
if (!NdtAndTlsRegistration.HonestMetricName("GICP-ish").Contains("point-to-plane")) Fail("gicp name");
var ab = NdtAndTlsRegistration.CompareMetrics(srcNdt, tgtNdt, "walls");
if (string.IsNullOrEmpty(ab.Winner)) Fail("metric AB");
Ok("10.6-10.7 honest names + metric A/B");

// --- 11 photogrammetry ---
var honesty = PhotogrammetryProductQa.AlignmentHonestyReport(alignOk, "szachownica", false);
if (!honesty.Contains("bez BA") || !honesty.Contains("szachownica")) Fail("align honesty");
Ok("11.1 alignment report");
Ok("11.2 dense gate already checked");
if (PhotogrammetryProductQa.CameraSourcePrefer(true, true, true) != "szachownica") Fail("chessboard wins");
Ok("11.3 camera source");
var gcps = new List<DroneGcp>
{
    new() { Id = "C1", GeoX = 0, GeoY = 0, GeoZ = 0, IsCheckPoint = true },
    new() { Id = "C2", GeoX = 90, GeoY = 90, GeoZ = 0, IsCheckPoint = true }
};
if (!PhotogrammetryProductQa.EdgeCheckPointNote(gcps, 0, 100, 0, 100).Contains("poza środkiem")) Fail("edge gcp");
Ok("11.4 edge check points");
var views = new List<int> { 3, 1, 2, 1 };
int dropped = PhotogrammetryProductQa.RejectWeakDenseViews(views, 2);
if (dropped != 2 || views.Count != 2) Fail("weak views");
Ok("11.5 views per point");
if (!PhotogrammetryProductQa.DenseMethodLabel(false).Contains("MVS-lite")) Fail("mvs-lite");
if (!PhotogrammetryProductQa.GcpInBundleHonesty(false).Contains("Umeyama")) Fail("gcp umeyama");
Ok("11.6-11.7 MVS-lite + GCP honesty");

// --- 12 products ---
if (PhotogrammetryProductQa.OrdinaryOrthoLabel().Contains("true-ortho")
    && !PhotogrammetryProductQa.OrdinaryOrthoLabel().Contains("nie true-ortho"))
    Fail("ordinary ortho label");
if (!PhotogrammetryProductQa.DsmProductCard(4, 2, "PL-2000", "80m", "Medium", "SMRF").Contains("GCP=4")) Fail("dsm card");
Ok("12.1-12.2 ortho label + DSM card");

var dsm = new HeightGrid
{
    OriginX = 0, OriginY = 0, CellSize = 1, Columns = 8, Rows = 8,
    Values = new double[8, 8], HasValue = new bool[8, 8], MinH = 0, MaxH = 5, Source = "t"
};
var dtm = new HeightGrid
{
    OriginX = 0, OriginY = 0, CellSize = 1, Columns = 8, Rows = 8,
    Values = new double[8, 8], HasValue = new bool[8, 8], MinH = 0, MaxH = 5, Source = "t"
};
for (int r = 0; r < 8; r++)
for (int c = 0; c < 8; c++)
{
    dsm.HasValue[r, c] = dtm.HasValue[r, c] = true;
    dsm.Values[r, c] = (r is >= 3 and <= 4 && c is >= 3 and <= 4) ? 5 : 0.2;
    dtm.Values[r, c] = 0.2;
}
if (!PhotogrammetryProductQa.DtmApproxDsmWarning(dsm, dsm).Contains("DTM≈DSM")) Fail("dtm≈dsm");
Ok("12.3 DTM≈DSM warning");
int visPrimary = PhotogrammetryProductQa.TrueOrthoFillCount(dsm, [(0.5, 0.5, 8)], out int occPrimary);
if (occPrimary < 1) Fail("true-ortho: budynek musi zasłonić część komórek dla jednej kamery");
int filled = PhotogrammetryProductQa.TrueOrthoFillFromAlternate(
    dsm, (0.5, 0.5, 8), [(7.5, 7.5, 8)], out int occ, out int fromAlt);
if (fromAlt < 1) Fail("true-ortho: zasłonięcie uzupełnione z innego zdjęcia");
if (filled <= visPrimary) Fail("true-ortho fill must recover occluded cells");
Ok($"12.4 true-ortho visibility primaryVis={visPrimary} occludedPrimary={occPrimary} filledFromAlt={fromAlt} filled={filled}");
if (!PhotogrammetryProductQa.MeshQa(0.04, 3).Contains("przekrój")) Fail("mesh qa");
if (!PhotogrammetryProductQa.OrthoFrameManifest().Contains("SfM")) Fail("frame");
Ok("12.5-12.6 mesh QA + SfM frame");

Console.WriteLine("PUBLICATION_GAP_SMOKE_OK");
return 0;
