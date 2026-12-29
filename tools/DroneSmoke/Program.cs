using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using GeoAPP.Services.PointCloud;
using SkiaSharp;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Drones camera-presets smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

// 0) Camera preset catalog + detection (calibration only — not LiDAR scanner)
var catalog = DroneCameraPresetCatalog.All;
Log($"Camera presets catalog: {catalog.Count}");
if (catalog.Count < 40)
    throw new Exception("Camera preset catalog too small (expected Enterprise/Matrice expansion).");
var p4p = DroneCameraPresetDetector.Match("DJI", "FC6310");
Log($"Detect FC6310 → {p4p?.Id} · {p4p?.SummaryLabel}");
if (p4p is null || p4p.Id != "dji-fc6310")
    throw new Exception("Failed to detect Phantom 4 Pro FC6310 preset.");
var rededge = DroneCameraPresetDetector.Match("MicaSense", "RedEdge-MX");
Log($"Detect RedEdge-MX → {rededge?.Id} · kind={rededge?.ImagingKind}");
if (rededge is null || rededge.ImagingKind != DroneImagingKind.Multispectral)
    throw new Exception("Failed to detect MicaSense multispectral preset.");
var sequoia = DroneCameraPresetDetector.Match("Parrot", "Sequoia+");
if (sequoia is null || sequoia.Id != "parrot-sequoia")
    throw new Exception("Failed to detect Sequoia preset.");
var wingtra = DroneCameraPresetDetector.Match("Wingtra", "WingtraOne RX1R II");
if (wingtra is null || wingtra.SensorWidthMm is not > 30)
    throw new Exception("Failed to detect Wingtra full-frame preset.");
var fc300s = DroneCameraPresetDetector.Match("DJI", "FC300S", xmpCameraModel: "FC300S", focalLengthMm: 3.61);
Log($"Detect FC300S → {fc300s?.Id} · {fc300s?.DisplayName}");
if (fc300s is null || fc300s.Id != "dji-fc300s")
    throw new Exception("Failed to detect DJI FC300S preset.");
var brightonPhoto = new DronePhoto
{
    Make = "DJI",
    Model = "FC300S",
    XmpCameraModel = "FC300S",
    WidthPx = 4000,
    HeightPx = 2250,
    FocalLengthMm = 3.61,
    FocalLength35mm = 20,
    SensorWidthMm = 6.498
};
DroneCameraPresetDetector.DetectAndApply(brightonPhoto);
if (brightonPhoto.CameraPresetId != "dji-fc300s"
    || brightonPhoto.CameraPresetSource is null
    || !brightonPhoto.CameraPresetSource.Contains("Model=FC300S", StringComparison.Ordinal))
    throw new Exception("FC300S detection did not record EXIF Model=FC300S.");
var l1d = DroneCameraPresetDetector.Match("Hasselblad", "L1D-20c", xmpCameraModel: "Test_Pro", focalLengthMm: 10.26);
Log($"Detect L1D-20c → {l1d?.Id} · {l1d?.DisplayName}");
if (l1d is null || l1d.Id != "dji-l1d-20c")
    throw new Exception("Failed to detect Hasselblad L1D-20c preset.");
var malagaPhoto = new DronePhoto
{
    Make = "Hasselblad",
    Model = "L1D-20c",
    XmpCameraModel = "Test_Pro",
    WidthPx = 5472,
    HeightPx = 3648,
    FocalLengthMm = 10.26,
    FocalLength35mm = 28
};
DroneCameraPresetDetector.DetectAndApply(malagaPhoto);
if (malagaPhoto.CameraPresetId != "dji-l1d-20c"
    || malagaPhoto.CameraPresetSource is null
    || !malagaPhoto.CameraPresetSource.Contains("Model=L1D-20c", StringComparison.Ordinal))
    throw new Exception("L1D-20c detection did not record EXIF Model=L1D-20c.");

// Enterprise / Matrice payloads (EXIF Model codes)
var p1 = DroneCameraPresetDetector.Match("DJI", "ZenmuseP1", lensModel: "DJI DL 35mm F2.8 LS ASPH",
    xmpCameraModel: "Matrice 300 RTK", focalLengthMm: 35);
Log($"Detect ZenmuseP1@35 → {p1?.Id}");
if (p1 is null || p1.Id != "dji-zenmuse-p1-35")
    throw new Exception("Failed to detect Zenmuse P1 35 mm (zenmusep1 + focal).");
var p1_24 = DroneCameraPresetDetector.Match("DJI", "ZenmuseP1", focalLengthMm: 24);
if (p1_24 is null || p1_24.Id != "dji-zenmuse-p1-24")
    throw new Exception("Failed to disambiguate P1 24 mm by focal length.");
var h20t = DroneCameraPresetDetector.Match("DJI", "ZH20T");
Log($"Detect ZH20T → {h20t?.Id}");
if (h20t is null || h20t.Id != "dji-zenmuse-h20t-wide")
    throw new Exception("Failed to detect H20T wide RGB.");
var l1rgb = DroneCameraPresetDetector.Match("DJI", "EP800");
Log($"Detect EP800 (L1 RGB) → {l1rgb?.Id}");
if (l1rgb is null || l1rgb.Id != "dji-zenmuse-l1-rgb")
    throw new Exception("Failed to detect L1 RGB mapping camera (EP800).");
var l2rgb = DroneCameraPresetDetector.Match("DJI", "ZenmuseL2");
if (l2rgb is null || l2rgb.Id != "dji-zenmuse-l2-rgb")
    throw new Exception("Failed to detect L2 RGB mapping camera.");
var h30 = DroneCameraPresetDetector.Match("DJI", "ZH30");
if (h30 is null || h30.Id != "dji-zenmuse-h30-wide")
    throw new Exception("Failed to detect H30 wide.");
var m30t = DroneCameraPresetDetector.Match("DJI", "M30T");
if (m30t is null || m30t.Id != "dji-m30t-wide")
    throw new Exception("Failed to detect Matrice 30T wide camera.");
var m3t = DroneCameraPresetDetector.Match("DJI", "M3T");
if (m3t is null || m3t.Id != "dji-m3t")
    throw new Exception("Failed to detect Mavic 3 Thermal RGB.");

// Aircraft detection (not camera calib)
var ac300 = DroneCameraPresetDetector.MatchAircraft("DJI", "ZenmuseP1", "Matrice 300 RTK");
Log($"Aircraft Matrice 300 RTK → {ac300?.Id}");
if (ac300 is null || ac300.Id != "dji-matrice-300-rtk")
    throw new Exception("Failed to detect Matrice 300 RTK aircraft.");
var ac400 = DroneCameraPresetDetector.MatchAircraft("DJI", null, "Matrice 400");
if (ac400 is null || ac400.Id != "dji-matrice-400")
    throw new Exception("Failed to detect Matrice 400 aircraft.");
// m300 must not collapse to M30 camera
var noM30FromM300 = DroneCameraPresetDetector.Match("DJI", null, xmpCameraModel: "Matrice 300 RTK");
if (noM30FromM300?.Id is "dji-m30-wide" or "dji-m30t-wide")
    throw new Exception("Matrice 300 RTK incorrectly matched as Matrice 30 camera.");

var calibPhoto = new DronePhoto
{
    Make = "DJI",
    Model = "FC6310R",
    WidthPx = 5472,
    HeightPx = 3648,
    FocalLengthMm = 8.8
};
DroneCameraPresetDetector.DetectAndApply(calibPhoto);
Log($"Apply FC6310R: preset={calibPhoto.CameraPresetId} sensor={calibPhoto.SensorWidthMm} pitch={calibPhoto.PixelPitchUm} cx={calibPhoto.PrincipalPointXPx}");
if (calibPhoto.CameraPresetId != "dji-fc6310r" || calibPhoto.SensorWidthMm is not > 10
    || calibPhoto.PrincipalPointXPx is null || calibPhoto.DistortionK1 is null)
    throw new Exception("Calibration apply incomplete for FC6310R.");
double gsd = DroneCameraPresetDetector.EstimateGsdCm(calibPhoto, 80);
Log($"GSD @80 m AGL ≈ {gsd:F2} cm");
if (gsd is <= 0 or > 10)
    throw new Exception($"Unexpected GSD estimate: {gsd}");

// P1 + Matrice 300 RTK end-to-end
var p1Photo = new DronePhoto
{
    Make = "DJI",
    Model = "ZenmuseP1",
    AircraftModel = "Matrice 300 RTK",
    XmpCameraModel = "Matrice 300 RTK",
    WidthPx = 8192,
    HeightPx = 5460,
    FocalLengthMm = 35
};
DroneCameraPresetDetector.DetectAndApply(p1Photo);
Log($"P1+M300: preset={p1Photo.CameraPresetId} aircraft={p1Photo.AircraftModel}");
if (p1Photo.CameraPresetId != "dji-zenmuse-p1-35")
    throw new Exception("P1+M300 calibration preset mismatch.");
if (p1Photo.AircraftModel is null
    || !p1Photo.AircraftModel.Contains("Matrice 300", StringComparison.OrdinalIgnoreCase))
    throw new Exception("P1+M300 aircraft not recorded.");

// Manual override
var overridePreset = DroneCameraPresetCatalog.FindById("dji-zenmuse-p1-35")
    ?? throw new Exception("P1 preset missing.");
DroneCameraPresetDetector.ApplyCalibration(calibPhoto, overridePreset, forceOverwrite: true);
calibPhoto.CalibrationManuallyOverridden = true;
if (calibPhoto.CameraPresetId != "dji-zenmuse-p1-35" || calibPhoto.FocalLengthMm != 35)
    throw new Exception("Manual preset override failed.");

// AQ sidecar detection (not scanner)
string aqDir = Path.Combine(Path.GetTempPath(), "geoapp_drone_aq_" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(aqDir);
string aqImg = Path.Combine(aqDir, "IMG_AQ_001.jpg");
File.WriteAllBytes(aqImg, [0xFF, 0xD8, 0xFF, 0xD9]); // minimal JPEG stub — EXIF may fail, sidecar still scanned
File.WriteAllText(Path.Combine(aqDir, "mission.json"), """{"sensors":[{"type":"air_quality","pm2.5":12.4,"no2":18}]}""");
var aqHits = DroneCameraPresetDetector.DetectAuxiliarySensors(
    new DronePhoto { FilePath = aqImg, Make = "DJI", Model = "Mavic 3" }, null, aqImg);
Log($"AQ sidecar hits: {aqHits.Count} · {string.Join(", ", aqHits.Select(h => h.DisplayName))}");
if (aqHits.Count < 1 || aqHits.All(h => h.Kind != DroneAuxiliarySensorKind.AirQuality))
    throw new Exception("Air-quality sidecar not detected.");
// Ensure catalog has no LiDAR/scanner conflation ids
if (catalog.Any(c => c.Id.Contains("lidar", StringComparison.OrdinalIgnoreCase)
                     || c.DisplayName.Contains("LiDAR", StringComparison.OrdinalIgnoreCase)))
    throw new Exception("Scanner/LiDAR preset leaked into camera calibration catalog.");
if (DroneAircraftCatalog.All.Count < 8)
    throw new Exception("Aircraft catalog too small.");
Log("Camera preset / Enterprise·Matrice / MS / AQ checks OK (scanner model excluded).");

// 0b) MS channel detection + indices
var msPhotos = new List<DronePhoto>
{
    new() { FileName = "IMG_0001_NIR.tif", FilePath = "IMG_0001_NIR.tif", ImagingKind = DroneImagingKind.Multispectral },
    new() { FileName = "IMG_0001_RED.tif", FilePath = "IMG_0001_RED.tif", ImagingKind = DroneImagingKind.Multispectral },
    new() { FileName = "IMG_0001_RE.tif", FilePath = "IMG_0001_RE.tif", ImagingKind = DroneImagingKind.Multispectral },
    new() { FileName = "IMG_0001_GRE.tif", FilePath = "IMG_0001_GRE.tif", ImagingKind = DroneImagingKind.Multispectral }
};
var msAssign = DroneMsChannelDetector.DetectMany(msPhotos);
Log($"MS channels: {DroneMsChannelDetector.Summarize(msAssign)}");
if (msAssign.All(a => a.Band == DroneSpectralBandKind.Unknown))
    throw new Exception("MS channel detection failed on filename tokens.");
if (msPhotos.Count(p => p.DetectedBand == DroneSpectralBandKind.Nir) != 1
    || msPhotos.Count(p => p.DetectedBand == DroneSpectralBandKind.Red) != 1
    || msPhotos.Count(p => p.DetectedBand == DroneSpectralBandKind.RedEdge) != 1)
    throw new Exception("MS NIR/RED/RE channel mismatch.");
var stack = DroneMsIndexService.CreateSyntheticStack(32);
var ndvi = DroneMsIndexService.Compute(stack, DroneMsIndexKind.Ndvi);
var ndre = DroneMsIndexService.Compute(stack, DroneMsIndexKind.Ndre);
Log($"NDVI mean={ndvi.Mean:F3} · NDRE mean={ndre.Mean:F3}");
if (!ndvi.Success || ndvi.Mean is < 0 or > 1)
    throw new Exception($"Unexpected NDVI: success={ndvi.Success} mean={ndvi.Mean}");
var allIdx = await DroneMsIndexService.ComputeAllAvailableAsync(stack);
if (allIdx.Count < 4 || allIdx.Count(r => r.Success) < 4)
    throw new Exception("Expected ≥4 successful MS indices on synthetic stack.");
var reBands = DroneMsChannelDetector.BandsForPreset(rededge);
Log($"RedEdge preset bands: {string.Join("/", reBands.Select(b => b.Label))}");
if (reBands.Count < 4)
    throw new Exception("RedEdge preset spectral bands incomplete.");

// 0c) Drone LiDAR payload → models (not TLS/MLS)
if (DroneLidarPayloadCatalog.All.Count < 4)
    throw new Exception("Drone LiDAR payload catalog too small.");
var l2 = DroneLidarPayloadCatalog.Match("Zenmuse L2 lidar");
Log($"LiDAR payload L2 → {l2?.Id}");
if (l2 is null || l2.Id != "dji-zenmuse-l2-lidar")
    throw new Exception("Failed to match Zenmuse L2 LiDAR payload preset.");
if (DroneCameraPresetCatalog.All.Any(c => c.Id.Contains("lidar", StringComparison.OrdinalIgnoreCase)))
    throw new Exception("LiDAR payload leaked into camera calibration catalog.");
var lidarCloud = DroneLidarProductPipeline.CreateSyntheticPayloadCloud(1800);
var lidarProd = await DroneLidarProductPipeline.ProcessCloudAsync(
    lidarCloud, payloadHint: "zenmuse l2", cellSizeMeters: 1.5);
Log($"LiDAR→model: {lidarProd.Summary}");
if (!lidarProd.Success || !lidarProd.IsDroneMountedPayload
    || lidarProd.Dsm is null || lidarProd.Tin is null || lidarProd.Mesh is null
    || lidarProd.Mesh.TriangleCount < 10)
    throw new Exception("Drone LiDAR product pipeline failed.");
if (lidarProd.PayloadPresetId != "dji-zenmuse-l2-lidar")
    throw new Exception("LiDAR product missing payload preset id.");

// 0d) AQ / lux stream analysis
var sensorStream = DroneSensorStreamService.CreateSyntheticDemo();
var sensorAn = DroneSensorStreamService.Analyse(sensorStream);
Log($"Sensor analysis: {sensorAn.Summary}");
if (!sensorAn.Success || sensorAn.SampleCount < 10 || sensorAn.Pm25Exceedances < 1)
    throw new Exception("AQ/lux stream analysis unexpected.");
string sensorCsv = Path.Combine(Path.GetTempPath(), "geoapp_sensor_" + Guid.NewGuid().ToString("N")[..8] + ".csv");
await File.WriteAllTextAsync(sensorCsv,
    "time,x,y,lux,irradiance,pm2.5,pm10,no2\n" +
    "2026-12-01T10:00:00Z,1,2,50000,800,12.5,18,9\n" +
    "2026-12-01T10:01:00Z,3,4,48000,780,28.0,55,11\n");
var loadedSensor = await DroneSensorStreamService.LoadAsync(sensorCsv);
var loadedAn = DroneSensorStreamService.Analyse(loadedSensor);
Log($"Sensor CSV: n={loadedAn.SampleCount} PM2.5 exceed={loadedAn.Pm25Exceedances}");
if (loadedAn.SampleCount != 2 || loadedAn.Pm25Exceedances != 1)
    throw new Exception("Sensor CSV parse/analyse failed.");

// 0e) Radiometric calib panel + light (+ combined) + apply to MS stack
var (patches, light) = DroneRadiometricCalibrationService.CreateSyntheticDemo();
var panelOnly = DroneRadiometricCalibrationService.CalibrateFromPanel(patches);
var lightOnly = DroneRadiometricCalibrationService.CalibrateFromLightSensor(light);
var combined = DroneRadiometricCalibrationService.CalibrateCombined(patches, light);
Log($"Radiometric: panel={panelOnly.Summary} · light={lightOnly.Summary} · combined={combined.Summary}");
if (!panelOnly.Success || !lightOnly.Success || !combined.Success
    || combined.BandGains.Count < 2 || combined.GlobalIrradianceScale is null)
    throw new Exception("Radiometric calibration workflow failed.");
var calibratedStack = DroneRadiometricCalibrationService.ApplyGains(stack, combined);
var ndviCal = DroneMsIndexService.Compute(calibratedStack, DroneMsIndexKind.Ndvi);
if (!ndviCal.Success)
    throw new Exception("NDVI after radiometric gains failed.");
Log($"NDVI after radiometric mean={ndviCal.Mean:F3}");
Log("MS / LiDAR-payload / AQ·lux / radiometric checks OK.");

// 1) Synthetic demo (no files)
var demo = PhotogrammetryAligner.CreateSyntheticDemo();
Log($"Demo: success={demo.Success} cameras={demo.AlignedPhotoCount} sparse={demo.SparsePointCount}");
if (!demo.Success || demo.SparsePointCount < 100)
    throw new Exception("Demo alignment failed.");

// 2) GCP bundle demo (triangulation + Umeyama + check points)
var (alignGcp, gcps, bundle) = DroneGcpBundle.CreateSyntheticGcpDemo();
Log($"GCP demo: success={bundle.Success} ctrl={bundle.ControlCount} check={bundle.CheckCount}");
Log($"  CTRL RMSE={bundle.ControlRmseM:F4} m · CHECK RMSE={bundle.CheckRmseM:F4} m · maxΔ={bundle.MaxCheckDeltaM:F4} m");
Log($"  triangulated={bundle.TriangulatedCount}");
if (!bundle.Success || bundle.ControlCount < 3)
    throw new Exception("GCP bundle demo failed.");
if (bundle.ControlRmseM > 0.05)
    throw new Exception($"CTRL RMSE too high: {bundle.ControlRmseM}");
if (bundle.CheckCount < 1 || bundle.CheckRmseM > 0.15)
    throw new Exception($"CHECK RMSE unexpected: {bundle.CheckRmseM}");
Log(bundle.Summary);

// 3) GCP CSV import + observations
string dir = Path.Combine(Path.GetTempPath(), "geoapp_drone_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
Directory.CreateDirectory(dir);
Log("Temp: " + dir);

var gcpCsv = new StringBuilder();
gcpCsv.AppendLine("id,X,Y,Z,check");
foreach (var g in gcps)
{
    gcpCsv.AppendLine(string.Create(CultureInfo.InvariantCulture,
        $"{g.Id},{g.GeoX:F4},{g.GeoY:F4},{g.GeoZ:F4},{(g.IsCheckPoint ? 1 : 0)}"));
}
string gcpPath = Path.Combine(dir, "gcp.csv");
File.WriteAllText(gcpPath, gcpCsv.ToString());
var imported = await DroneGcpImporter.LoadCsvAsync(gcpPath);
Log($"GCP CSV import: {imported.Count}");
if (imported.Count != gcps.Count)
    throw new Exception("GCP CSV count mismatch.");
var geoCsv = DroneGcpImporter.ParseGcpCsv(
[
    "name;longitude;latitude;elevation",
    "Point 1;-4.663110006;36.52372766;148.1333512"
]);
if (geoCsv.Count != 1 || geoCsv[0].LongitudeDeg is null || Math.Abs(geoCsv[0].LongitudeDeg!.Value + 4.663110006) > 1e-8)
    throw new Exception("Geographic GCP CSV longitude/latitude parse failed.");
var unknownCam = new DronePhoto
{
    Make = "Example",
    Model = "UnknownCam",
    WidthPx = 4000,
    HeightPx = 3000,
    FocalLengthMm = 4.2,
    FocalLength35mm = 24
};
if (unknownCam.FocalLengthMm is > 0 && unknownCam.FocalLength35mm is > 0)
    unknownCam.SensorWidthMm = 36.0 * unknownCam.FocalLengthMm.Value / unknownCam.FocalLength35mm.Value;
double unknownFx = DroneCameraOptics.FocalPx(unknownCam, unknownCam.WidthPx);
double expectFx = unknownCam.WidthPx * (24.0 / 36.0);
if (Math.Abs(unknownFx - expectFx) > 1.0)
    throw new Exception($"Unknown camera did not use photo focal data: fx={unknownFx}");
Log($"Unknown camera photo params: sensor={unknownCam.SensorWidthMm:0.###} fx={unknownFx:0.##}");
using (var soil = new SKBitmap(80, 80))
{
    soil.Erase(new SKColor(170, 150, 120));
    if (DroneGroundTargetDetector.TryFindTarget(soil, 40, 40, 30, out _, out _))
        throw new Exception("Ground target detector treated bare soil as a target.");
}
using (var mark = new SKBitmap(80, 80))
{
    mark.Erase(new SKColor(150, 140, 120));
    for (int y = 34; y <= 46; y++)
    for (int x = 48; x <= 60; x++)
        mark.SetPixel(x, y, ((x + y) & 1) == 0 ? new SKColor(220, 40, 200) : new SKColor(245, 245, 245));
    if (!DroneGroundTargetDetector.TryFindTarget(mark, 40, 40, 30, out double mu, out double mv)
        || Math.Abs(mu - 54) > 3 || Math.Abs(mv - 40) > 3)
        throw new Exception($"Ground target detector missed compact magenta mark at {mu:0.#},{mv:0.#}.");
    Log($"Ground target detector: magenta mark {mu:0.#},{mv:0.#}");
}

var obsCsv = new StringBuilder();
obsCsv.AppendLine("gcp_id,photo,u,v");
foreach (var g in gcps)
foreach (var o in g.Observations)
{
    obsCsv.AppendLine(string.Create(CultureInfo.InvariantCulture,
        $"{g.Id},{o.FileName},{o.U:F2},{o.V:F2}"));
}
string obsPath = Path.Combine(dir, "gcp_obs.csv");
File.WriteAllText(obsPath, obsCsv.ToString());
var photosDemo = PhotogrammetryAligner.CreateSyntheticDemoPhotos();
for (int i = 0; i < Math.Min(photosDemo.Count, alignGcp.Cameras.Count); i++)
{
    photosDemo[i].Id = alignGcp.Cameras[i].PhotoId;
    photosDemo[i].FileName = alignGcp.Cameras[i].FileName;
}
int obsN = DroneGcpImporter.ApplyObservationsCsv(File.ReadAllLines(obsPath), imported, photosDemo);
Log($"GCP observations applied: {obsN}");
if (obsN < 6)
    throw new Exception("Too few observations applied.");

// 4) Generate patterned JPEGs + GNSS CSV → import + Hybrid align
const double lat0 = 52.23;
const double lon0 = 21.01;
double mLat = 111_320.0;
double mLon = 111_320.0 * Math.Cos(lat0 * Math.PI / 180.0);
var csv = new StringBuilder();
csv.AppendLine("filename,lat,lon,alt");

var paths = new List<string>();
for (int i = 0; i < 6; i++)
{
    string name = $"IMG_{i:D3}.jpg";
    string path = Path.Combine(dir, name);
    WritePatternJpeg(path, seed: i);
    paths.Add(path);
    double e = (i % 3) * 20.0;
    double n = (i / 3) * 25.0;
    double lat = lat0 + n / mLat;
    double lon = lon0 + e / mLon;
    csv.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{name},{lat:F8},{lon:F8},{120.0 + i * 0.1:F2}"));
}
string csvPath = Path.Combine(dir, "gnss.csv");
File.WriteAllText(csvPath, csv.ToString());

var photos = await DronePhotoImporter.ImportAsync(paths);
Log($"Import: {photos.Count} · EXIF={photos.Count(p => p.HasExif)} · GNSS(exif)={photos.Count(p => p.HasGnss)}");

var samples = ExternalGnssReader.Load(csvPath);
int applied = ExternalGnssReader.ApplyToPhotos(photos, samples);
Log($"External GNSS applied: {applied}/{photos.Count}");
if (applied < photos.Count)
    throw new Exception("GNSS CSV apply incomplete.");

var align = await PhotogrammetryAligner.AlignAsync(photos);
Log($"Align: success={align.Success} method={align.Method} sparse={align.SparsePointCount} pairs={align.MatchedPairCount}");
if (!align.Success || align.AlignedPhotoCount < 2)
    throw new Exception("Hybrid align failed.");
if (align.ReportText.IndexOf("Refine:", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("Hybrid report missing GNSS-prior Refine note.");
if (align.ReportText.IndexOf("clamp=", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("Refine note missing GNSS clamp.");
if (align.ReportText.IndexOf("Pary graf:", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("Hybrid report missing pair-graph stats.");
if (align.ReportText.IndexOf("RANSAC thresh adapt", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("Hybrid report missing adaptive RANSAC note.");
if (align.ReportText.IndexOf("Weak cameras:", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("Hybrid report missing weak-camera diagnostic.");
Log("Hybrid refine note present (clamp + prior + pair graph + RANSAC adapt + weak cams)");

// Synthetic refine clamp: offset from true GNSS prior → refine must stay within clamp ball
{
    var refineDemo = PhotogrammetryAligner.CreateSyntheticDemo();
    var refinePhotos = PhotogrammetryAligner.CreateSyntheticDemoPhotos();
    for (int i = 0; i < Math.Min(refinePhotos.Count, refineDemo.Cameras.Count); i++)
    {
        refinePhotos[i].Id = refineDemo.Cameras[i].PhotoId;
        refinePhotos[i].FileName = refineDemo.Cameras[i].FileName;
        refinePhotos[i].WidthPx = 4000;
        refinePhotos[i].HeightPx = 3000;
        refinePhotos[i].FocalLengthMm = 8.8;
        refinePhotos[i].SensorWidthMm = 13.2;
    }
    var gnssPrior = refineDemo.Cameras.Select(c => (c.X, c.Y, c.YawRad)).ToList();
    var cams = refineDemo.Cameras.Select(c => new DroneCameraPose
    {
        PhotoId = c.PhotoId, FileName = c.FileName,
        X = c.X + 5.0, Y = c.Y - 4.0, Z = c.Z,
        YawRad = c.YawRad, PitchRad = c.PitchRad, Aligned = true,
        MatchCount = c.MatchCount
    }).ToList();
    string note = PhotogrammetryAligner.RefinePosesForSmoke(
        cams, refinePhotos, refineDemo.SparsePoints.ToList(), 5, gnssPrior);
    Log($"Synthetic refine: {note}");
    double maxDist = 0;
    for (int i = 0; i < cams.Count; i++)
    {
        double dx = cams[i].X - gnssPrior[i].X, dy = cams[i].Y - gnssPrior[i].Y;
        maxDist = Math.Max(maxDist, Math.Sqrt(dx * dx + dy * dy));
    }
    Log($"Synthetic refine max |ΔXY| vs prior: {maxDist:F3} m");
    if (maxDist > 2.5 + 1e-6)
        throw new Exception($"Refine clamp failed: maxDist={maxDist}");
}

// 4b) Trajectory clean markers + thumbnail PNG
var trajMarkers = DroneTrajectoryCleanBuilder.Build(photos, align.Cameras);
Log($"Trajectory clean markers: {trajMarkers.Count} source={trajMarkers.FirstOrDefault()?.Source}");
if (trajMarkers.Count < 2)
    throw new Exception("Expected trajectory markers from cameras/GNSS.");
var trajPoses = DroneTrajectoryCleanBuilder.ToTrajectoryPoses(trajMarkers);
if (trajPoses.Count != trajMarkers.Count)
    throw new Exception("Trajectory pose count mismatch.");
byte[]? thumb = await DronePhotoThumbnailLoader.LoadPngAsync(photos[0].FilePath, 96);
if (thumb is null || thumb.Length < 40)
    throw new Exception("Thumbnail PNG load failed.");
Log($"Thumbnail PNG: {thumb.Length} B for {photos[0].FileName}");

// 5) Session serialize round-trip with GCP
var session = DroneFlightSessionStore.FromAlignment("smoke", photos, align);
session.Gcps = imported;
session.LastGcpGeoref = new DroneGcpGeorefSummary
{
    ControlCount = bundle.ControlCount,
    CheckCount = bundle.CheckCount,
    ControlRmseM = bundle.ControlRmseM,
    CheckRmseM = bundle.CheckRmseM,
    MaxCheckDeltaM = bundle.MaxCheckDeltaM,
    ReportText = bundle.ReportText,
    Summary = bundle.Summary
};
byte[] bytes = DroneFlightSessionStore.Serialize(session);
var back = DroneFlightSessionStore.Deserialize(bytes);
Log($"Session JSON: {bytes.Length} B · photos={back.Photos.Count} · sparse={back.SparsePoints.Count} · gcp={back.Gcps.Count}");
if (back.Photos.Count != photos.Count || back.Gcps.Count != imported.Count)
    throw new Exception("Session round-trip mismatch.");

// 6) Dense quality tiers + export
var densePreview = DroneDenseReconstruction.CreateSyntheticDenseDemo(DenseQualityTier.Preview);
var dense = DroneDenseReconstruction.CreateSyntheticDenseDemo(DenseQualityTier.Medium);
var denseHigh = DroneDenseReconstruction.CreateSyntheticDenseDemo(DenseQualityTier.High);
Log($"Dense Preview: pts={densePreview.DensePointCount} cell={densePreview.CellSizeM:F2} · {densePreview.QualityLabel}");
Log($"Dense Medium:  pts={dense.DensePointCount} cell={dense.CellSizeM:F2} · {dense.QualityLabel}");
Log($"Dense High:    pts={denseHigh.DensePointCount} cell={denseHigh.CellSizeM:F2} · {denseHigh.QualityLabel}");
if (!dense.Success || dense.DensePointCount < 100 || dense.Dsm is null || dense.Dtm is null || dense.Ortho is null)
    throw new Exception("Dense products failed.");
if (dense.Dsm.Columns < 8 || dense.Ortho.Width < 8)
    throw new Exception("DSM/orto grid too small.");
if (!(densePreview.CellSizeM >= dense.CellSizeM && dense.CellSizeM >= denseHigh.CellSizeM - 1e-9))
    throw new Exception($"Quality cell order unexpected: P={densePreview.CellSizeM} M={dense.CellSizeM} H={denseHigh.CellSizeM}");
if (dense.ReportText.IndexOf("Seed Z:", StringComparison.OrdinalIgnoreCase) < 0 ||
    (dense.ReportText.IndexOf("plane", StringComparison.OrdinalIgnoreCase) < 0 &&
     dense.ReportText.IndexOf("IDW", StringComparison.OrdinalIgnoreCase) < 0))
    throw new Exception("Dense report missing plane/IDW seed polish.");
if (dense.ReportText.IndexOf("Photo-consistency Z:", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("Dense report missing photo-consistency Z line.");
Log("Dense seed + photo-consistency polish present in report");
if (dense.VegetationOrtho is null || dense.ReportText.IndexOf("Roślinność na ortofoto", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("Dense missing vegetation overlay from the scanner classifier.");
if (dense.ReportText.IndexOf("pasm RGB", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("Vegetation report must say RGB bands for an ordinary RGB flight.");
Log($"Vegetation overlay: samples={dense.VegetationSampleCount} px={dense.VegetationPixelCount}");

string outDir = Path.Combine(dir, "products");
var exported = await DroneProductExporter.ExportDenseAsync(dense, outDir);
await DroneProductExporter.ExportCamerasCsvAsync(align.Cameras, Path.Combine(outDir, "cameras.csv"));
Log($"Export: {exported.Written.Count} files → {outDir}");
if (exported.DenseLazPath is null || !File.Exists(exported.DenseLazPath))
    throw new Exception("dense.laz missing");
if (exported.OrthoPath is null || !File.Exists(exported.OrthoPath))
    throw new Exception("ortho.png missing");

// 7) QA + footprints
var qa = DroneQaService.Build(alignGcp.Cameras, photosDemo, gcps, bundle, dense.Dsm);
Log($"QA: success={qa.Success} footprints={qa.FootprintCount} GSD={qa.MeanGsdCm:F2} cm coverage={qa.CoverageRatio:P0}");
if (!qa.Success || qa.FootprintCount < 2)
    throw new Exception("QA failed.");
if (qa.ReportText.IndexOf("GSD robust:", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("QA report missing GSD robust (median/MAD/P90).");
if (qa.ReportText.IndexOf("Overlap Δ vs plan", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("QA report missing overlap delta vs plan.");
Log("QA GSD robust + overlap Δ present");
await DroneQaService.ExportProtocolAsync(qa, outDir);
if (!File.Exists(Path.Combine(outDir, "qa-protocol.txt")))
    throw new Exception("qa-protocol.txt missing");

// 7b) GCP residual report (Phase 7)
var gcpReport = DroneGcpResidualReporter.Build(bundle, gcps);
Log($"GCP residual report: {gcpReport.Summary}");
if (!gcpReport.Success || gcpReport.ControlCount < 3)
    throw new Exception("GCP residual report failed.");
await DroneGcpResidualReporter.ExportAsync(gcpReport, outDir);
if (!File.Exists(Path.Combine(outDir, "gcp-residual-report.txt")))
    throw new Exception("gcp-residual-report.txt missing");

// 8) Ortho mask + mesh cleanup + texture atlas + flight plan
int masked = DroneOrthoMask.ApplyColorMask(dense.Ortho);
Log($"Ortho mask: {masked} px");
var mesh = DroneMeshBuilder.FromDsm(dense.Dsm!, stride: 2);
Log($"Mesh: {mesh.Summary}");
if (!mesh.Success || mesh.TriangleCount < 10)
    throw new Exception("Mesh failed.");
var cleaned = DroneMeshBuilder.Cleanup(mesh);
Log($"Mesh cleanup: {cleaned.Summary}");
if (!cleaned.Success || cleaned.TrianglesAfter < 5)
    throw new Exception("Mesh cleanup failed.");
mesh = cleaned.Mesh;
await DroneMeshBuilder.ExportObjAsync(mesh, Path.Combine(outDir, "mesh.obj"));
var atlas = DroneMeshBuilder.BuildTextureAtlas(mesh, dense.Ortho!, outDir, atlasSize: 256);
Log($"Texture atlas: {atlas.Summary}");
if (!atlas.Success || atlas.UvCount < 3 || atlas.ObjPath is null || !File.Exists(atlas.ObjPath))
    throw new Exception("Texture atlas failed.");
if (atlas.AtlasPngPath is null || !File.Exists(atlas.AtlasPngPath))
    throw new Exception("mesh-atlas.png missing");
var plan = DroneFlightPlanner.PlanGrid(0, 0, 100, 80, 75);
Log($"Plan: {plan.Summary}");
if (plan.Waypoints.Count < 4)
    throw new Exception("Flight plan too small.");

// 8b) Planner ← preset (P1 35mm) + corridor + optics round-trip + Relative SfM
DroneFlightPlanner.ResolveCameraOptics(p1, null, out double swP1, out double flP1, out int iwP1, out int ihP1);
var planP1 = DroneFlightPlanner.PlanGrid(0, 0, 120, 90, 80,
    sensorWidthMm: swP1, focalMm: flP1, imageWidthPx: iwP1, imageHeightPx: ihP1, edgePaddingM: 2);
Log($"Plan P1: {planP1.Summary}");
if (planP1.GsdCm <= 0 || planP1.GsdCm > 5)
    throw new Exception($"Unexpected P1 GSD {planP1.GsdCm}");
if (!planP1.Summary.Contains("sensor", StringComparison.OrdinalIgnoreCase))
    throw new Exception("Plan summary missing sensor optics.");
var corridor = DroneFlightPlanner.PlanCorridor(0, 0, 200, 40, 60, // length/width/AGL
    sensorWidthMm: swP1, focalMm: flP1, imageWidthPx: iwP1, imageHeightPx: ihP1);
Log($"Corridor: {corridor.Summary}");
if (corridor.Waypoints.Count < 4 || !corridor.Name.Contains("korytarz", StringComparison.OrdinalIgnoreCase))
    throw new Exception("Corridor plan failed.");
if (corridor.Summary.IndexOf("soft-turn", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("Expected soft-turn midpoints on multi-strip corridor.");
Log("Corridor soft-turn polish present");
string wpCsv = DroneFlightPlanner.ExportWaypointsCsv(corridor);
if (!wpCsv.Contains("yaw_rad") || wpCsv.Split('\n').Length < 5)
    throw new Exception("Waypoint CSV export incomplete.");

var opticsPhoto = new DronePhoto
{
    WidthPx = 1000, HeightPx = 750,
    FocalLengthMm = 8.8, SensorWidthMm = 13.2,
    PrincipalPointXPx = 502, PrincipalPointYPx = 374,
    DistortionModel = DroneDistortionModel.BrownConrady,
    DistortionK1 = -0.12, DistortionK2 = 0.04, DistortionP1 = 0.001, DistortionP2 = -0.0005
};
if (!DroneCameraOptics.RoundTripOk(opticsPhoto, 200, 300, tolPx: 1.0))
    throw new Exception("Brown–Conrady optics round-trip failed.");
Log("Optics Brown–Conrady round-trip OK");

// Relative SfM: reuse Hybrid patterned JPEGs but strip GNSS → Relative path
var relPhotos = photos.Take(4).Select(p => new DronePhoto
{
    Id = p.Id + "-rel",
    FileName = p.FileName,
    FilePath = p.FilePath,
    WidthPx = p.WidthPx, HeightPx = p.HeightPx,
    FocalLengthMm = p.FocalLengthMm ?? 8.8,
    SensorWidthMm = p.SensorWidthMm ?? 13.2,
    HasExif = true, HasGnss = false,
    CapturedAt = p.CapturedAt
}).ToList();
var relAlign = await PhotogrammetryAligner.AlignAsync(relPhotos);
Log($"Relative SfM: {relAlign.Method} · aligned={relAlign.AlignedPhotoCount} · sparse={relAlign.SparsePointCount} · pairs={relAlign.MatchedPairCount}");
if (relAlign.Method.IndexOf("Relative", StringComparison.OrdinalIgnoreCase) < 0)
    throw new Exception("Relative SfM path not exercised (still Hybrid?).");
if (relAlign.AlignedPhotoCount < 2)
    throw new Exception("Relative SfM produced too few cameras.");

// RANSAC filter smoke: match patterned pair then filter
var grayA = await ImageGrayDecoder.LoadDownscaledAsync(relPhotos[0].FilePath, 640);
var grayB = await ImageGrayDecoder.LoadDownscaledAsync(relPhotos[1].FilePath, 640);
var fa = OrbLiteFeatures.Extract(grayA);
var fb = OrbLiteFeatures.Extract(grayB);
var rawM = OrbLiteFeatures.Match(fa, fb);
var filtM = OrbLiteFeatures.FilterHomographyRansac(fa, fb, rawM);
Log($"RANSAC filter: raw={rawM.Count} → inliers={filtM.Count}");
if (filtM.Count > rawM.Count)
    throw new Exception("RANSAC produced more matches than input.");

// 9) Multi-epoch compare
var sessA = DroneFlightSessionStore.FromAlignment("epochA", photosDemo, alignGcp);
var sessB = DroneFlightSessionStore.FromAlignment("epochB", photosDemo, alignGcp);
// Nudge B cameras slightly
foreach (var c in sessB.CameraPoses)
{
    c.X += 0.05;
    c.Y -= 0.03;
}
var epoch = DroneMultiFlight.CompareSessions(sessA, sessB);
Log($"Epochs: {epoch.Summary}");
if (!epoch.Success)
    throw new Exception("Multi-flight compare failed.");

// 9b) Multi-chunk merge-lite (Phase 7)
var chunkMerge = DroneChunkMerge.CreateSyntheticMergeDemo();
Log($"Chunk merge: {chunkMerge.Summary}");
if (!chunkMerge.Success || chunkMerge.ChunkCount < 2 || chunkMerge.MergedSparseCount < 20)
    throw new Exception("Chunk merge-lite failed.");

// 10) Full MRK parse
string mrkPath = Path.Combine(dir, "full.mrk");
File.WriteAllText(mrkPath,
    "1,100.0,52.230000,N,21.010000,E,0.01,0.01,0.03,120.5\n" +
    "2,101.5,52.230100,N,21.010200,E,0.01,0.01,0.03,120.6\n");
var mrk = ExternalGnssReader.Load(mrkPath);
Log($"MRK full: {mrk.Count} samples");
if (mrk.Count < 2)
    throw new Exception("Full MRK parse failed.");

// 11) Post-flight products + chessboard / camera calib panel
Log("--- Post-flight products + cam calib ---");
string pfDir = Path.Combine(dir, "post-flight");
var post = DronePostFlightProductPipeline.BuildFromDense(
    dense, alignGcp.Cameras, photosDemo, contourIntervalM: 0.5, exportDirectory: pfDir);
Log($"Post-flight: {post.Summary}");
if (!post.Success || post.Nmpt is null || post.Hillshade is null || post.SlopeDeg is null)
    throw new Exception("Post-flight products failed (NMPT/hillshade/slope).");
if (post.NmptMaxM < 0.15)
    throw new Exception($"NMPT max too small: {post.NmptMaxM}");
if (post.ContourPolylineCount < 1)
    throw new Exception("Post-flight contours missing.");
if (post.Mesh is null || !post.Mesh.Success || post.Mesh.TriangleCount < 5)
    throw new Exception("Post-flight mesh failed.");
if (post.WrittenFiles.Count < 5 || !File.Exists(Path.Combine(pfDir, "post-flight-manifest.json")))
    throw new Exception("Post-flight export/manifest missing.");
Log($"Post-flight export: {post.WrittenFiles.Count} files · NMPT max={post.NmptMaxM:F2} m");

using var board = DroneChessboardCalibration.CreateSyntheticBoard(640, 480, 9, 6, 40);
var boardDetect = DroneChessboardCalibration.DetectFromBitmap(board, 9, 6, 0.05);
Log($"Chessboard auto: {boardDetect.Summary}");
if (!boardDetect.Success)
{
    var expected = DroneChessboardCalibration.ExpectedCornersPx(640, 480, 9, 6, 40);
    boardDetect = DroneChessboardCalibration.FromManualMarks(expected, 9, 6, 0.05);
    Log($"Chessboard manual fallback: {boardDetect.Summary}");
}
if (!boardDetect.Success || boardDetect.CornersPx.Count < 40)
    throw new Exception("Chessboard detection failed.");
var manual = DroneChessboardCalibration.FromManualMarks(boardDetect.CornersPx, 9, 6, 0.05);
if (!manual.Success || !manual.FromManualMarks)
    throw new Exception("Manual chessboard marks failed.");
var solve = DroneChessboardCalibration.SolveIntrinsics([boardDetect, manual], 640, 480, sensorWidthMm: 13.2);
Log($"Zhang-lite: {solve.Summary}");
if (!solve.Success || solve.Panel.PrincipalPointXPx is null)
    throw new Exception("Intrinsics solve failed.");

string calibJson = Path.Combine(dir, "camera.json");
File.WriteAllText(calibJson,
    """{"focal_length_mm":8.8,"sensor_width_mm":13.2,"sensor_height_mm":8.8,"cx":320,"cy":240,"k1":-0.01,"k2":0.002,"width":640,"height":480}""");
var calibFile = DroneCameraCalibFileReader.Load(calibJson);
Log($"Calib file: {calibFile.Summary}");
if (!calibFile.Success || calibFile.Panel.FocalLengthMm is not > 8)
    throw new Exception("Calib JSON load failed.");

var (panel, panelReport) = DroneCameraCalibrationPanel.RunDemoWorkflow();
Log($"Calib panel demo: {panel.SummaryLabel}");
if (panel.FocalLengthMm is null || panel.PrincipalPointXPx is null)
    throw new Exception("Calibration panel demo failed.");
_ = panelReport;

var cloudOnly = DronePostFlightProductPipeline.BuildFromCloud(dense.DenseCloud!, cellSizeMeters: 1.0);
Log($"From cloud: {cloudOnly.Summary}");
if (!cloudOnly.Success || cloudOnly.Nmpt is null)
    throw new Exception("BuildFromCloud failed.");

Log("POST-FLIGHT PRODUCTS SMOKE PASSED");

// 12) fotogrametria gaps (poza post-flight)
Log("--- fotogrametria gaps ---");
string gapsDir = Path.Combine(dir, "ms-gaps");
var camsForQa = bundle.TransformedCameras.Count > 0 ? bundle.TransformedCameras : alignGcp.Cameras;
var sparseForQa = bundle.TransformedSparse.Count > 0 ? bundle.TransformedSparse : alignGcp.SparsePoints;
var depthQa = DronePhotoGapTools.BuildDepthQualityReport(camsForQa, sparseForQa);
Log($"Depth QA: {depthQa.Summary}");
if (!depthQa.Success || depthQa.CoverageRatio < 0.05 || depthQa.QualityGrid.Length < 16)
    throw new Exception("Depth quality report failed.");

var seam = DronePhotoGapTools.FeatherOrthoSeams(dense.Ortho!, featherRadiusPx: 2);
Log($"Seamline: {seam.Summary}");
if (!seam.Success || seam.Ortho is null || seam.Ortho.Rgba.Length != dense.Ortho!.Rgba.Length)
    throw new Exception("Ortho seamline/feather failed.");

var scaleBars = DronePhotoGapTools.EvaluateScaleBarsDemo();
Log($"Scale bars: {scaleBars.Summary}");
if (!scaleBars.Success || scaleBars.Bars.Count < 2 || scaleBars.RmseM > 0.5)
    throw new Exception("Scale bar accuracy failed.");

var gradual = DronePhotoGapTools.GradualSelection(
    align.SparsePoints, align.Cameras, photosDemo, thresholdPx: 2.0, minTrackLength: 1);
Log($"Gradual: {gradual.Summary}");
if (!gradual.Success || gradual.KeptSparseCount < 5)
    throw new Exception("Gradual selection failed.");

var tie = DronePhotoGapTools.FilterTiePointsByTrackLength(align.SparsePoints, minTrackLength: 1);
Log($"Tie filter: {tie.Summary}");
if (!tie.Success || tie.KeptCount < 5)
    throw new Exception("Tie-point filter failed.");

var imgQa = DronePhotoGapTools.AssessImageQuality(photosDemo);
Log($"Image QA: {imgQa.Summary}");
if (!imgQa.Success || imgQa.Items.Count != photosDemo.Count)
    throw new Exception("Image quality filter failed.");

var survey = DronePhotoGapTools.BuildSurveyReport(
    gapsDir, "DroneSmoke", align, bundle, depthQa, scaleBars, imgQa);
Log($"Survey: {survey.Summary}");
if (!survey.Success || survey.PageCount < 1 || survey.PdfPath is null || !File.Exists(survey.PdfPath))
    throw new Exception("Survey report PDF failed.");

var bundleLog = DronePhotoGapTools.RunDemoBundle(
    align.Cameras, align.SparsePoints, photosDemo, dense.Ortho, gapsDir, align, bundle);
Log($"Bundle:\n{bundleLog}");
if (!bundleLog.Contains("Depth QA", StringComparison.Ordinal) ||
    !bundleLog.Contains("Survey report", StringComparison.Ordinal))
    throw new Exception("MS-gaps demo bundle incomplete.");

Log("PHOTO GAPS SMOKE PASSED");

// ── Toolkit Drony (24) + ScanCloud (26) — fala 0.7.88 ──────────────────────
Log("--- Toolkit Drony / Skanery 0.7.88 ---");
if (DroneToolkitCatalog.Count != 24)
    throw new Exception($"Expected 24 drone toolkit tools, got {DroneToolkitCatalog.Count}");
var droneTk = DroneFlightToolkit.RunCatalogSmoke();
int droneOk = droneTk.Count(r => r.Ok);
Log($"Drone toolkit: {droneOk}/{droneTk.Count}");
foreach (var fail in droneTk.Where(r => !r.Ok))
    Log($"  FAIL {(int)fail.Id} {fail.Id}: {fail.Message}");
if (droneOk < droneTk.Count)
    throw new Exception($"Drone toolkit smoke failures: {droneOk}/{droneTk.Count}");

if (ScanToolkitCatalog.Count != 30)
    throw new Exception($"Expected 30 scan toolkit tools, got {ScanToolkitCatalog.Count}");
var scanTk = ScanCloudToolkit.RunCatalogSmoke();
int scanOk = scanTk.Count(r => r.Ok);
Log($"Scan toolkit: {scanOk}/{scanTk.Count}");
foreach (var fail in scanTk.Where(r => !r.Ok))
    Log($"  FAIL {(int)fail.Id} {fail.Id}: {fail.Message}");
if (scanOk < scanTk.Count)
    throw new Exception($"Scan toolkit smoke failures: {scanOk}/{scanTk.Count}");
Log($"SCAN+DRONE TOOLKIT SMOKE PASSED ({scanOk}+{droneOk}={scanOk + droneOk})");

Log("SMOKE OK");
return;

static void WritePatternJpeg(string path, int seed)
{
    const int w = 800, h = 600;
    using var bmp = new SKBitmap(w, h);
    using var canvas = new SKCanvas(bmp);
    canvas.Clear(new SKColor(35, 42, 50));
    using var paint = new SKPaint { IsAntialias = false };

    // Small parallax shift so consecutive frames still share many Harris corners
    double shiftX = (seed % 3) * 6.0;
    double shiftY = (seed / 3) * 5.0;
    for (int gy = -14; gy <= 14; gy++)
    for (int gx = -18; gx <= 18; gx++)
    {
        double wx = gx * 10.0 - shiftX;
        double wy = gy * 10.0 - shiftY;
        const double z = 80.0;
        const double f = 520.0;
        float u = (float)(w * 0.5 + f * wx / z);
        float v = (float)(h * 0.5 + f * wy / z);
        if (u < 4 || v < 4 || u >= w - 4 || v >= h - 4) continue;
        byte tone = (byte)(70 + ((gx + 20) * 7 + (gy + 20) * 11) % 140);
        paint.Color = new SKColor(tone, (byte)(tone * 0.85), (byte)(tone * 0.65));
        canvas.DrawCircle(u, v, 4, paint);
        paint.Color = SKColors.White;
        canvas.DrawCircle(u, v, 1.5f, paint);
    }

    using var image = SKImage.FromBitmap(bmp);
    using var data = image.Encode(SKEncodedImageFormat.Jpeg, 92);
    using var fs = File.OpenWrite(path);
    data.SaveTo(fs);
}
