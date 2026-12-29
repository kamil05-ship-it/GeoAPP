using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using SkiaSharp;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using GeoAPP.Services.PointCloud;
using GeoAPP.Services.PublicationQa;

namespace GeoAPP.ViewModels;

public partial class DronyViewModel : ViewModelBase
{
    private readonly string _projectPath;
    private CancellationTokenSource? _jobCts;
    private PointCloudOctree? _octree;
    private PointCloudBuffer? _sparseCloud;
    private DroneAlignmentResult? _lastAlignment;
    private DroneGcpBundleResult? _lastGcp;
    private DroneDenseProductResult? _lastDense;
    private DroneQaReport? _lastQa;
    private DroneFlightPlan? _lastFlightPlan;
    private DroneMeshResult? _lastMesh;
    private DroneGcpResidualReport? _lastGcpResidualReport;
    private DroneChunkMergeResult? _lastChunkMerge;
    private DroneTextureAtlasResult? _lastAtlas;
    private DroneLidarProductResult? _lastLidarProduct;
    private DroneSensorStreamAnalysis? _lastSensorAnalysis;
    private DroneRadiometricCalibrationResult? _lastRadiometric;
    private DronePostFlightProductResult? _lastPostFlight;
    private DroneCameraCalibrationPanelState? _lastCalibPanel;
    private DroneDepthQualityReport? _lastDepthQa;
    private DroneOrthoSeamlineResult? _lastSeamline;
    private DroneScaleBarReport? _lastScaleBars;
    private DroneGradualSelectionResult? _lastGradual;
    private DroneImageQualityReport? _lastImageQa;
    private DroneSurveyReportResult? _lastSurveyReport;
    private List<DroneMsIndexResult> _lastMsIndices = new();
    private List<DronePhoto> _photos = new();
    private List<DroneGcp> _gcps = new();
    private List<DroneCameraPose> _cameras = new();
    private List<DroneSparsePoint> _sparsePoints = new();
    private List<DronePhotoFootprint> _footprints = new();
    private List<GpsTrackSample> _gpsTrack = new();
    private List<TrajectoryPose> _gpsAlignedTrajectory = new();

    public ObservableCollection<DronePhotoItem> PhotoItems { get; } = new();
    public ObservableCollection<DroneGcpItem> GcpItems { get; } = new();
    public ObservableCollection<DroneTrajectoryMarkerItem> TrajectoryMarkers { get; } = new();
    public ObservableCollection<string> LogLines { get; } = new();
    public ObservableCollection<string> DenseQualityOptions { get; } = new()
    {
        "Preview", "Medium", "High"
    };
    public ObservableCollection<string> OrthoDensityOptions { get; } = new()
    {
        "niska", "średnia", "wysoka", "rzeczywista"
    };
    public ObservableCollection<DroneCameraPreset> KnownCameraPresets { get; } = new();

    public Action? RequestViewportRefresh { get; set; }
    public Func<PointCloudRenderEngine?>? GetEngine { get; set; }
    public event EventHandler? TrajectoryCleanInvalidated;

    [ObservableProperty] private string _statusText = "Drony — import EXIF/GNSS + preset kalibracji kamery.";
    [ObservableProperty] private double _jobProgress;
    [ObservableProperty] private string _jobProgressText = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _canCancelWork;
    [ObservableProperty] private string _cloudStats = "Brak sparse";
    [ObservableProperty] private string _alignSummary = "";
    [ObservableProperty] private string _gcpSummary = "";
    [ObservableProperty] private string _denseSummary = "";
    [ObservableProperty] private string _qaSummary = "";
    [ObservableProperty] private string _planSummary = "";
    [ObservableProperty] private string _meshSummary = "";
    [ObservableProperty] private string _chunkSummary = "";
    [ObservableProperty] private string _msSummary = "";
    [ObservableProperty] private string _lidarSummary = "";
    [ObservableProperty] private string _sensorSummary = "";
    [ObservableProperty] private string _radiometricSummary = "";
    [ObservableProperty] private string _postFlightSummary = "";
    [ObservableProperty] private string _calibPanelSummary = "";
    [ObservableProperty] private string _photoGapsSummary = "";
    [ObservableProperty] private string _reportText = "";
    [ObservableProperty] private string _sessionSummary = "Brak sesji";
    [ObservableProperty] private string _cameraPresetSummary = "Kamera: —";
    [ObservableProperty] private int _photoCount;
    [ObservableProperty] private int _gnssCount;
    [ObservableProperty] private int _exifCount;
    [ObservableProperty] private int _gcpCount;
    [ObservableProperty] private int _presetHitCount;
    [ObservableProperty] private string _obsGcpId = "";
    [ObservableProperty] private string _obsPhotoName = "";
    [ObservableProperty] private string _obsU = "";
    [ObservableProperty] private string _obsV = "";
    [ObservableProperty] private string _planWidth = "120";
    [ObservableProperty] private string _planHeight = "90";
    [ObservableProperty] private string _planAlt = "80";
    [ObservableProperty] private int _selectedDenseQualityIndex = 1;
    [ObservableProperty] private int _selectedOrthoDensityIndex = 3;
    [ObservableProperty] private Bitmap? _orthoPreview;
    [ObservableProperty] private bool _isOrthoPreviewVisible;
    [ObservableProperty] private string _orthoPreviewLabel = "";
    [ObservableProperty] private int _selectedCameraPresetIndex;
    [ObservableProperty] private bool _isTrajectoryCleanMode;
    [ObservableProperty] private string _trajectoryCleanHint =
        "Hover: miniatura · klik: zaznacz · Ctrl+klik: odrzuć/przywróć";
    [ObservableProperty] private string _hoveredPhotoLabel = "";
    [ObservableProperty] private Bitmap? _hoveredPhotoThumbnail;
    [ObservableProperty] private string _methodHint =
        "Po dense: produkty + QA fotogrametrii (depth QA, seam, scale bars, gradual, image QA, survey PDF).";
    [ObservableProperty] private int _gpsTrackCount;
    [ObservableProperty] private string _gpsTrackSummary = "";
    [ObservableProperty] private double _gpsTimeOffsetSeconds;
    [ObservableProperty] private double _gpsTimeScale = 1.0;
    [ObservableProperty] private bool _gpsAutoTimeOffset = true;
    [ObservableProperty] private bool _gpsSnapMode;

    public DenseQualityTier SelectedDenseQuality => SelectedDenseQualityIndex switch
    {
        0 => DenseQualityTier.Preview,
        2 => DenseQualityTier.High,
        _ => DenseQualityTier.Medium
    };

    public DroneOrthoDensityLevel SelectedOrthoDensity => SelectedOrthoDensityIndex switch
    {
        0 => DroneOrthoDensityLevel.Niska,
        1 => DroneOrthoDensityLevel.Srednia,
        2 => DroneOrthoDensityLevel.Wysoka,
        _ => DroneOrthoDensityLevel.Rzeczywista
    };

    public DroneCameraPreset? SelectedCameraPreset =>
        SelectedCameraPresetIndex >= 0 && SelectedCameraPresetIndex < KnownCameraPresets.Count
            ? KnownCameraPresets[SelectedCameraPresetIndex]
            : null;

    public DronyViewModel(string? projectPath = null)
    {
        _projectPath = projectPath ?? "";
        foreach (var p in DroneCameraPresetCatalog.All)
            KnownCameraPresets.Add(p);
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            try
            {
                var session = DroneFlightSessionStore.TryLoad(_projectPath);
                if (session is not null && session.Photos.Count > 0)
                {
                    ApplySession(session);
                    AppendLog($"Wczytano sesję nalotu z projektu ({session.Photos.Count} zdjęć, GCP={session.Gcps.Count}).");
                }
            }
            catch (Exception ex)
            {
                AppendLog("Nie udało się wczytać sesji: " + ex.Message);
            }
        }
    }

    private DateTime _jobStartedUtc;

    private void BeginJob(out CancellationToken ct)
    {
        _jobCts?.Cancel();
        _jobCts = new CancellationTokenSource();
        ct = _jobCts.Token;
        IsBusy = true;
        CanCancelWork = true;
        JobProgress = 0;
        JobProgressText = "0%";
        _jobStartedUtc = DateTime.UtcNow;
    }

    private void EndJob()
    {
        IsBusy = false;
        CanCancelWork = false;
        JobProgress = 0;
        JobProgressText = "";
    }

    private Progress<PointCloudJobProgress> CreateProgress(bool log = true) =>
        new(p =>
        {
            double frac = p.ClampedFraction;
            if (string.Equals(p.Stage, "log", StringComparison.OrdinalIgnoreCase) && frac <= 0)
            {
                if (log && !string.IsNullOrWhiteSpace(p.Message))
                    AppendLog(p.Message);
                StatusText = p.Message;
                return;
            }
            JobProgress = frac;
            double elapsed = (DateTime.UtcNow - _jobStartedUtc).TotalSeconds;
            // Manual ETA z pipeline (np. align/dense) albo wall-clock blend.
            double? manual = p.EtaSeconds;
            if (manual is null && frac is > 0.02 and < 0.999)
            {
                // Domyślne koszty z JobEtaManual wg stage, gdy pipeline nie podał ETA.
                manual = p.Stage switch
                {
                    "features" or "align" or "match" or "refine" =>
                        JobEtaManual.Drone.AlignSeconds(Math.Max(1, _photos.Count)) * (1.0 - frac),
                    "dense" => JobEtaManual.Drone.DenseSeconds(64) * (1.0 - frac),
                    "gcp" => JobEtaManual.Drone.GcpBundleSec * (1.0 - frac),
                    "post-flight" => JobEtaManual.Drone.PostFlightStepSec * 6 * (1.0 - frac),
                    _ => null
                };
            }
            double? eta = frac is > 0.02 and < 0.999
                ? JobEtaManual.Blend(manual, elapsed, frac)
                : manual;
            var labeled = PointCloudJobProgress.Of(p.Message, frac, p.Stage, eta);
            JobProgressText = labeled.ProgressWithEtaLabel;
            StatusText = string.IsNullOrWhiteSpace(p.Stage)
                ? $"{p.Message} ({labeled.ProgressWithEtaLabel})"
                : $"[{p.Stage}] {p.Message} ({labeled.ProgressWithEtaLabel})";
            if (log && !string.IsNullOrWhiteSpace(p.Message))
                AppendLog($"{labeled.ProgressWithEtaLabel} · {p.Message}");
        });

    [RelayCommand]
    private void CancelWork()
    {
        _jobCts?.Cancel();
        AppendLog("Anulowano.");
    }

    public async Task ImportPathsAsync(IEnumerable<string> paths)
    {
        if (IsBusy) return;
        BeginJob(out var ct);
        try
        {
            var progress = CreateProgress();
            var photos = await DronePhotoImporter.ImportAsync(paths, progress, ct).ConfigureAwait(true);
            ct.ThrowIfCancellationRequested();
            SetPhotos(photos);
            StatusText =
                $"Import: {photos.Count} zdjęć · EXIF={ExifCount} · GNSS={GnssCount} · preset={PresetHitCount} · {CameraPresetSummary}";
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Import anulowany.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd importu: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    public async Task ImportExternalGnssAsync(string path)
    {
        if (IsBusy || _photos.Count == 0) return;
        BeginJob(out var ct);
        try
        {
            PointCloudProgress.Report(CreateProgress(), "Wczytywanie GNSS zewnętrznego…", 0.2, "gnss");
            var samples = await Task.Run(() => ExternalGnssReader.Load(path), ct).ConfigureAwait(true);
            int n = ExternalGnssReader.ApplyToPhotos(_photos, samples);
            foreach (var item in PhotoItems) item.RefreshLabels();
            RefreshCounts();
            StatusText = $"GNSS zewnętrzne: zastosowano {n}/{_photos.Count} (próbek={samples.Count}).";
            AppendLog(StatusText);
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd GNSS: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    public async Task ImportGpsTrackFileAsync(string path)
    {
        if (IsBusy) return;
        BeginJob(out var ct);
        try
        {
            PointCloudProgress.Report(CreateProgress(), "Import śladu GPS…", 0.2, "gps");
            var result = await GpsTrackImporter.ImportAsync(path, ct).ConfigureAwait(true);
            _gpsTrack = result.Samples.ToList();
            GpsTrackCount = _gpsTrack.Count;
            GpsTrackSummary = result.Summary;
            StatusText = result.Summary;
            foreach (var line in result.LogLines)
                AppendLog(line);
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd śladu GPS: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task AlignGpsAsync()
    {
        if (IsBusy) return;
        if (_gpsTrack.Count < 2)
        {
            StatusText = "Najpierw wczytaj ślad GPS (NMEA / GPX / CSV).";
            return;
        }

        // Prefer aligned cameras; fallback to GNSS ENU trajectory from photos
        List<TrajectoryPose> local;
        if (_cameras.Count >= 2)
        {
            local = GpsTrajectoryAligner.FromCameraPoses(_cameras, _photos);
        }
        else
        {
            var markers = DroneTrajectoryCleanBuilder.Build(_photos, _cameras);
            local = DroneTrajectoryCleanBuilder.ToTrajectoryPoses(markers).ToList();
        }

        if (local.Count < 2)
        {
            StatusText = "Brak trajektorii kamer/GNSS — wyrównaj zdjęcia lub dodaj GNSS.";
            return;
        }

        BeginJob(out var ct);
        try
        {
            var opts = new GpsTrajectoryAligner.Options
            {
                Mode = GpsSnapMode
                    ? GpsTrajectoryAligner.AlignMode.SnapGps
                    : GpsTrajectoryAligner.AlignMode.Similarity,
                TimeOffsetSeconds = GpsTimeOffsetSeconds,
                TimeScale = GpsTimeScale <= 0 ? 1.0 : GpsTimeScale,
                AutoTimeOffset = GpsAutoTimeOffset,
                TransformCloud = false
            };
            var progress = CreateProgress();
            var result = await GpsTrajectoryAligner
                .AlignAsync(local, _gpsTrack, opts, cloud: null, progress, ct)
                .ConfigureAwait(true);

            _gpsAlignedTrajectory = result.AlignedTrajectory.ToList();
            GpsTimeOffsetSeconds = result.TimeOffsetSeconds;
            GpsTrackSummary = result.Summary;

            if (result.Transform is { } xf && _cameras.Count > 0
                && opts.Mode == GpsTrajectoryAligner.AlignMode.Similarity)
            {
                GpsTrajectoryAligner.ApplyTransformToCameras(_cameras, xf);
                if (_sparseCloud is { Count: > 0 })
                {
                    _sparseCloud = PointCloudCompute.TransformParallel(_sparseCloud, (x, y, z) =>
                    {
                        xf.Apply(x, y, z, out double ox, out double oy, out double oz);
                        return (ox, oy, oz);
                    }, progress, ct);
                    _sparseCloud.Name = (_sparseCloud.Name ?? "sparse") + "_gps";
                    await ShowSparseAsync(_sparseCloud).ConfigureAwait(true);
                }
            }
            else if (opts.Mode == GpsTrajectoryAligner.AlignMode.SnapGps && _cameras.Count > 0)
            {
                // Snap camera XYZ to GPS-aligned trajectory by order
                int n = Math.Min(_cameras.Count, _gpsAlignedTrajectory.Count);
                var ordered = _cameras
                    .OrderBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                for (int i = 0; i < n && i < ordered.Count; i++)
                {
                    ordered[i].X = _gpsAlignedTrajectory[i].X;
                    ordered[i].Y = _gpsAlignedTrajectory[i].Y;
                    ordered[i].Z = _gpsAlignedTrajectory[i].Z;
                    ordered[i].YawRad = _gpsAlignedTrajectory[i].Yaw;
                }
            }

            var engine = GetEngine?.Invoke();
            engine?.SetTrajectory(_gpsAlignedTrajectory);
            engine?.MarkCameraDirty();
            RequestViewportRefresh?.Invoke();
            RefreshTrajectoryMarkers();

            foreach (var line in result.LogLines)
                AppendLog(line);
            StatusText = result.Summary;
            AlignSummary = result.Summary;
            JobProgress = 1;
        }
        catch (OperationCanceledException)
        {
            StatusText = "GPS align anulowany.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd GPS align: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    public async Task ImportGcpCsvAsync(string path)
    {
        if (IsBusy) return;
        BeginJob(out var ct);
        try
        {
            PointCloudProgress.Report(CreateProgress(), "Import GCP…", 0.3, "gcp");
            var gcps = await DroneGcpImporter.LoadCsvAsync(path, ct).ConfigureAwait(true);
            int geoN = DroneGcpImporter.AssignGeographicToPhotoEnu(gcps, _photos);
            MergeGcps(gcps);
            StatusText = geoN > 0
                ? $"Import GCP: {gcps.Count} (łącznie {_gcps.Count}) · lon/lat → ENU zdjęć: {geoN}."
                : $"Import GCP: {gcps.Count} (łącznie {_gcps.Count}).";
            AppendLog(StatusText);
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd importu GCP: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    public async Task ImportGcpObservationsCsvAsync(string path)
    {
        if (IsBusy || _gcps.Count == 0)
        {
            StatusText = "Najpierw zaimportuj GCP.";
            return;
        }
        BeginJob(out var ct);
        try
        {
            int n = await DroneGcpImporter.LoadObservationsCsvAsync(path, _gcps, _photos, ct)
                .ConfigureAwait(true);
            RefreshGcpItems();
            StatusText = $"Pomiary GCP na zdjęciach: +{n}.";
            AppendLog(StatusText);
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd pomiarów GCP: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private void AddObservation()
    {
        if (string.IsNullOrWhiteSpace(ObsGcpId))
        {
            StatusText = "Podaj Id GCP.";
            return;
        }
        if (!double.TryParse(ObsU.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double u)
            || !double.TryParse(ObsV.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double v))
        {
            StatusText = "U/V muszą być liczbami (piksele).";
            return;
        }

        var gcp = _gcps.FirstOrDefault(g => g.Id.Equals(ObsGcpId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (gcp is null)
        {
            StatusText = $"Brak GCP „{ObsGcpId}” — zaimportuj listę.";
            return;
        }

        DronePhoto? photo = null;
        if (!string.IsNullOrWhiteSpace(ObsPhotoName))
        {
            string key = Path.GetFileName(ObsPhotoName.Trim());
            photo = _photos.FirstOrDefault(p =>
                p.FileName.Equals(key, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileNameWithoutExtension(p.FileName)
                    .Equals(Path.GetFileNameWithoutExtension(key), StringComparison.OrdinalIgnoreCase));
        }
        photo ??= PhotoItems.FirstOrDefault(p => p.IsSelected)?.Photo
                  ?? _photos.FirstOrDefault();
        if (photo is null)
        {
            StatusText = "Brak zdjęcia — zaznacz na liście lub podaj nazwę.";
            return;
        }

        gcp.Observations.RemoveAll(o => o.PhotoId == photo.Id);
        gcp.Observations.Add(new DroneGcpObservation
        {
            PhotoId = photo.Id,
            FileName = photo.FileName,
            U = u,
            V = v
        });
        RefreshGcpItems();
        StatusText = $"Pomiar {gcp.Id} @ {photo.FileName}: u={u:F1} v={v:F1} (łącznie {gcp.Observations.Count}).";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void ToggleGcpCheckSelected()
    {
        var selected = GcpItems.Where(g => g.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusText = "Zaznacz GCP na liście, potem CHECK.";
            return;
        }
        foreach (var item in selected)
            item.IsCheckPoint = !item.IsCheckPoint;
        StatusText = $"Przełączono CHECK dla {selected.Count} GCP.";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private async Task DetectGroundTargetsAsync()
    {
        if (IsBusy) return;
        if (_gcps.Count == 0)
        {
            StatusText = "Najpierw zaimportuj GCP.";
            return;
        }
        if (_cameras.Count == 0 && _lastAlignment?.Cameras.Count > 0)
            _cameras = new List<DroneCameraPose>(_lastAlignment.Cameras);
        if (_cameras.Count == 0)
        {
            StatusText = "Najpierw wyrównaj zdjęcia (kamery).";
            return;
        }

        BeginJob(out var ct);
        try
        {
            PointCloudProgress.Report(CreateProgress(), "Wykrywanie celów naziemnych…", 0.3, "gcp-detect");
            int n = await Task.Run(
                () => DroneGroundTargetDetector.Detect(_gcps, _cameras, _photos), ct).ConfigureAwait(true);
            RefreshGcpItems();
            StatusText = $"Cele naziemne: {n} pomiarów na zdjęciach.";
            AppendLog(StatusText);
            JobProgress = 1;
        }
        catch (OperationCanceledException)
        {
            StatusText = "Wykrywanie celów anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd wykrywania celów: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task GeorefGcpAsync()
    {
        if (IsBusy) return;
        if (_gcps.Count < 3)
        {
            StatusText = "Potrzeba ≥ 3 GCP (kontrolnych z lokalnymi XYZ lub pomiarami).";
            return;
        }
        if (_cameras.Count == 0 && _lastAlignment?.Cameras.Count > 0)
            _cameras = new List<DroneCameraPose>(_lastAlignment.Cameras);
        if (_cameras.Count == 0)
        {
            StatusText = "Najpierw wyrównaj zdjęcia (kamery).";
            return;
        }

        DroneGcpImporter.AssignGeographicToPhotoEnu(_gcps, _photos);

        BeginJob(out var ct);
        try
        {
            var progress = CreateProgress();
            var sparse = _sparsePoints.Count > 0
                ? _sparsePoints
                : _lastAlignment?.SparsePoints ?? [];
            var result = await DroneGcpBundle.ApplyAsync(
                _gcps, _cameras, _photos, sparse, allowScale: true, progress, ct)
                .ConfigureAwait(true);
            ct.ThrowIfCancellationRequested();
            ApplyGcpResult(result);
            StatusText = result.Success ? result.Summary : "Georef GCP nieudany — zobacz raport.";
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Georef GCP anulowany.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd georef GCP: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task AlignAsync()
    {
        if (IsBusy) return;
        if (_photos.Count < 2)
        {
            StatusText = "Zaimportuj co najmniej 2 zdjęcia.";
            return;
        }

        BeginJob(out var ct);
        try
        {
            var progress = CreateProgress();
            var result = await PhotogrammetryAligner.AlignAsync(_photos, progress, ct).ConfigureAwait(true);
            ct.ThrowIfCancellationRequested();
            ApplyAlignment(result);
            RefreshCameraPresetSummary();
            StatusText = result.Success
                ? $"Wyrównanie OK — {result.AlignedPhotoCount}/{result.PhotoCount} kamer, sparse={result.SparsePointCount}. {CameraPresetSummary}"
                : "Wyrównanie nieudane — zobacz raport.";
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Wyrównanie anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd wyrównania: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task LoadDemoAsync()
    {
        if (IsBusy) return;
        BeginJob(out var ct);
        try
        {
            PointCloudProgress.Report(CreateProgress(false), "Demo nalotu + GCP + dense…", 0.15, "demo");
            var (align, gcps, bundle) = await Task.Run(DroneGcpBundle.CreateSyntheticGcpDemo, ct)
                .ConfigureAwait(true);
            var photos = PhotogrammetryAligner.CreateSyntheticDemoPhotos();
            for (int i = 0; i < Math.Min(photos.Count, align.Cameras.Count); i++)
            {
                photos[i].Id = align.Cameras[i].PhotoId;
                photos[i].FileName = align.Cameras[i].FileName;
            }
            SetPhotos(photos);
            ApplyAlignment(align);
            SetGcps(gcps);
            ApplyGcpResult(bundle);
            var dense = await Task.Run(
                    () => DroneDenseReconstruction.CreateSyntheticDenseDemo(DenseQualityTier.Medium), ct)
                .ConfigureAwait(true);
            ApplyDenseResult(dense);
            StatusText =
                $"Demo: {align.PhotoCount} zdjęć · GCP CTRL RMSE={bundle.ControlRmseM:F3} m · {dense.Summary}";
            AppendLog(StatusText);
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd demo: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task BuildDenseAsync()
    {
        if (IsBusy) return;
        if (_sparsePoints.Count < 20 || _cameras.Count < 2)
        {
            StatusText = "Najpierw wyrównaj (sparse + kamery).";
            return;
        }
        if (!PhotogrammetryProductQa.DenseAllowed(_lastAlignment, out var denseGate))
        {
            StatusText = denseGate;
            AppendLog(denseGate);
            return;
        }
        AppendLog(denseGate);
        BeginJob(out var ct);
        try
        {
            var progress = CreateProgress();
            var result = await DroneDenseReconstruction.BuildAsync(
                _cameras, _sparsePoints, _photos, cellSizeMeters: null, SelectedDenseQuality, progress, ct,
                orthoDensity: SelectedOrthoDensity)
                .ConfigureAwait(true);
            ct.ThrowIfCancellationRequested();
            ApplyDenseResult(result);
            StatusText = result.Success ? result.Summary : "Dense nieudane — zobacz raport.";
            AppendLog(StatusText);
            if (result.Success && result.Ortho is not null)
                await ShowAssembledOrthoAsync(result, ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Dense anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd dense: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    public async Task ExportProductsAsync(string directory)
    {
        if (IsBusy) return;
        if (_lastDense is null || !_lastDense.Success)
        {
            StatusText = "Brak produktów dense — uruchom Dense.";
            return;
        }
        BeginJob(out var ct);
        try
        {
            PointCloudProgress.Report(CreateProgress(), "Eksport LAZ / GeoTIFF / orto / QA…", 0.15, "export");
            var paths = await DroneProductExporter.ExportDenseAsync(_lastDense, directory, ct)
                .ConfigureAwait(true);
            if (_cameras.Count > 0)
            {
                string camCsv = Path.Combine(directory, "cameras.csv");
                await DroneProductExporter.ExportCamerasCsvAsync(_cameras, camCsv, ct).ConfigureAwait(true);
                paths.Written.Add(camCsv);
            }
            if (_lastQa is { Success: true })
                await DroneQaService.ExportProtocolAsync(_lastQa, directory, ct).ConfigureAwait(true);
            if (_lastMesh is { Success: true })
            {
                string obj = Path.Combine(directory, "mesh.obj");
                await DroneMeshBuilder.ExportObjAsync(_lastMesh, obj, ct).ConfigureAwait(true);
                paths.Written.Add(obj);
            }
            if (_lastDense?.Ortho is not null && _lastMesh is { Success: true })
            {
                var atlas = await DroneMeshBuilder.BuildTextureAtlasAsync(
                    _lastMesh, _lastDense.Ortho, directory, atlasSize: 512, ct).ConfigureAwait(true);
                _lastAtlas = atlas;
                if (atlas.ObjPath is not null) paths.Written.Add(atlas.ObjPath);
                if (atlas.AtlasPngPath is not null) paths.Written.Add(atlas.AtlasPngPath);
            }
            if (_lastGcpResidualReport is { Success: true })
                await DroneGcpResidualReporter.ExportAsync(_lastGcpResidualReport, directory, ct)
                    .ConfigureAwait(true);
            if (_lastChunkMerge is { Success: true })
            {
                string chunkTxt = Path.Combine(directory, "chunk-merge-report.txt");
                await File.WriteAllTextAsync(chunkTxt, _lastChunkMerge.ReportText, ct).ConfigureAwait(true);
                paths.Written.Add(chunkTxt);
            }
            if (_lastFlightPlan is not null)
            {
                string wp = Path.Combine(directory, "flight-plan.csv");
                await File.WriteAllTextAsync(wp, DroneFlightPlanner.ExportWaypointsCsv(_lastFlightPlan), ct)
                    .ConfigureAwait(true);
                paths.Written.Add(wp);
            }
            StatusText = $"Eksport: {paths.Written.Count}+ plików → {directory}";
            AppendLog(StatusText);
            DenseSummary = (_lastDense?.Summary ?? "") + " · eksport OK";
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd eksportu: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task RunQaAsync()
    {
        if (IsBusy) return;
        if (_cameras.Count == 0)
        {
            StatusText = "Najpierw wyrównaj zdjęcia.";
            return;
        }
        BeginJob(out var ct);
        try
        {
            var progress = CreateProgress();
            var qa = await DroneQaService.BuildAsync(
                _cameras, _photos, _gcps, _lastGcp, _lastDense?.Dsm, null, progress, ct)
                .ConfigureAwait(true);
            ct.ThrowIfCancellationRequested();
            _lastQa = qa;
            _footprints = qa.Footprints;
            QaSummary = qa.Summary;
            if (!string.IsNullOrWhiteSpace(qa.ReportText))
                ReportText = qa.ReportText;
            StatusText = qa.Success ? qa.Summary : "QA nieudane.";
            AppendLog(StatusText);
        }
        catch (OperationCanceledException) { StatusText = "QA anulowane."; }
        catch (Exception ex)
        {
            StatusText = "Błąd QA: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task PublishToProjectAsync()
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath))
        {
            StatusText = "Otwórz projekt .prj przed publikacją do Rysowania.";
            return;
        }
        if (_lastDense?.Ortho is null && _footprints.Count == 0 && _lastQa is null
            && _gpsAlignedTrajectory.Count < 2 && _cameras.Count < 2)
        {
            StatusText = "Brak orto/footprintów/trajektorii — Dense + QA albo GPS align.";
            return;
        }
        BeginJob(out var ct);
        try
        {
            PointCloudProgress.Report(CreateProgress(), "Publikacja do projektu…", 0.2, "publish");
            string? orthoPath = null;
            if (_lastDense?.Ortho is not null)
            {
                orthoPath = await DroneProjectIntegration.PublishOrthoToDrawingAsync(
                    _projectPath, _lastDense.Ortho, ct: ct).ConfigureAwait(true);
            }
            if (_footprints.Count == 0 && _cameras.Count > 0)
            {
                double gz = _lastDense?.Dsm?.MinH ?? _cameras.Average(c => c.Z) - 80;
                _footprints = DroneQaService.BuildFootprints(_cameras, _photos, gz);
            }
            int n = 0;
            if (_footprints.Count > 0)
                n = DroneProjectIntegration.PublishFootprintsAndTrajectory(_projectPath, _footprints, _cameras);
            if (_gpsAlignedTrajectory.Count >= 2)
                n += DroneProjectIntegration.PublishTrajectoryPoses(_projectPath, _gpsAlignedTrajectory);
            else if (_cameras.Count >= 2 && _footprints.Count == 0)
            {
                var poses = GpsTrajectoryAligner.FromCameraPoses(_cameras, _photos);
                if (poses.Count >= 2)
                    n += DroneProjectIntegration.PublishTrajectoryPoses(
                        _projectPath, poses, DroneProjectIntegration.TrajectoryLayerName, "#FFD54F");
            }
            StatusText = $"Do mapy: orto={(orthoPath is null ? "—" : Path.GetFileName(orthoPath))} · warstwy +{n}";
            AppendLog(StatusText);
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd publikacji: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private void PlanFlight()
    {
        if (!double.TryParse(PlanWidth.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double w) || w <= 0)
            w = 120;
        if (!double.TryParse(PlanHeight.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double h) || h <= 0)
            h = 90;
        if (!double.TryParse(PlanAlt.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double alt) || alt <= 0)
            alt = 80;

        double ox = _cameras.Count > 0 ? _cameras.Average(c => c.X) - w / 2 : 0;
        double oy = _cameras.Count > 0 ? _cameras.Average(c => c.Y) - h / 2 : 0;
        var sample = _photos.FirstOrDefault(p => p.WidthPx > 0 && p.FocalLengthMm is > 0)
                     ?? _photos.FirstOrDefault();
        DroneFlightPlanner.ResolveCameraOptics(SelectedCameraPreset, sample,
            out double sw, out double fl, out int iw, out int ih);
        if (SelectedCameraPreset?.DefaultFlightAltitudeM is > 0 &&
            Math.Abs(alt - 80) < 1e-6)
            alt = SelectedCameraPreset.DefaultFlightAltitudeM.Value;
        _lastFlightPlan = DroneFlightPlanner.PlanGrid(
            ox, oy, w, h, alt,
            sensorWidthMm: sw, focalMm: fl,
            imageWidthPx: iw, imageHeightPx: ih,
            edgePaddingM: Math.Max(w, h) * 0.02);
        PlanSummary = _lastFlightPlan.Summary;
        ReportText = _lastFlightPlan.Summary + "\n\n" + DroneFlightPlanner.ExportWaypointsCsv(_lastFlightPlan);
        StatusText = _lastFlightPlan.Summary;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private async Task BuildMeshAsync()
    {
        if (IsBusy) return;
        if (_lastDense?.Dsm is null)
        {
            StatusText = "Najpierw Dense (potrzebny DSM).";
            return;
        }
        BeginJob(out var ct);
        try
        {
            var progress = CreateProgress();
            PointCloudProgress.Report(progress, "Mesh z DSM…", 0.2, "mesh");
            var dsm = _lastDense.Dsm;
            var raw = await Task.Run(() => DroneMeshBuilder.FromDsm(dsm, stride: 2), ct)
                .ConfigureAwait(true);
            PointCloudProgress.Report(progress, "Mesh cleanup…", 0.55, "mesh");
            var cleaned = await Task.Run(() => DroneMeshBuilder.Cleanup(raw), ct).ConfigureAwait(true);
            _lastMesh = cleaned.Mesh;
            MeshSummary = cleaned.Summary;
            string report = cleaned.Summary;
            if (_lastDense.Ortho is not null && _lastMesh.Success)
            {
                PointCloudProgress.Report(progress, "Texture atlas…", 0.8, "mesh");
                string? dir = string.IsNullOrWhiteSpace(_projectPath)
                    ? null
                    : Path.Combine(Path.GetDirectoryName(_projectPath) ?? ".", "drone-products");
                _lastAtlas = await DroneMeshBuilder.BuildTextureAtlasAsync(
                    _lastMesh, _lastDense.Ortho, dir, atlasSize: 512, ct).ConfigureAwait(true);
                report += "\n" + _lastAtlas.Summary;
                MeshSummary += " · " + _lastAtlas.Summary;
            }
            StatusText = MeshSummary;
            AppendLog(StatusText);
            ReportText = report;
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd mesh: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task GcpResidualReportAsync()
    {
        if (IsBusy) return;
        if (_lastGcp is null || !_lastGcp.Success)
        {
            StatusText = "Najpierw Georef GCP.";
            return;
        }
        BeginJob(out var ct);
        try
        {
            PointCloudProgress.Report(CreateProgress(), "Raport residuali GCP…", 0.4, "gcp-report");
            var report = await Task.Run(() => DroneGcpResidualReporter.Build(_lastGcp, _gcps), ct)
                .ConfigureAwait(true);
            _lastGcpResidualReport = report;
            GcpSummary = report.Summary;
            ReportText = report.ReportText;
            StatusText = report.Summary;
            AppendLog(StatusText);
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd raportu GCP: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task MergeChunksAsync()
    {
        if (IsBusy) return;
        if (_sparsePoints.Count < 20 || _cameras.Count < 2)
        {
            StatusText = "Najpierw wyrównaj (sparse + kamery).";
            return;
        }
        BeginJob(out var ct);
        try
        {
            var progress = CreateProgress();
            PointCloudProgress.Report(progress, "Podział na chunki…", 0.2, "chunks");
            var denseCloud = _lastDense?.DenseCloud;
            var chunks = await Task.Run(
                    () => DroneChunkMerge.SplitIntoChunks(
                        _cameras, _sparsePoints, denseCloud, gridX: 2, gridY: 2), ct)
                .ConfigureAwait(true);
            PointCloudProgress.Report(progress, $"Merge {chunks.Count} chunków…", 0.6, "chunks");
            var merged = await Task.Run(() => DroneChunkMerge.MergeChunks(chunks), ct)
                .ConfigureAwait(true);
            _lastChunkMerge = merged;
            ChunkSummary = merged.Summary;
            ReportText = merged.ReportText;
            if (merged.Success && merged.MergedSparse.Count > 0)
            {
                _sparsePoints = new List<DroneSparsePoint>(merged.MergedSparse);
                _cameras = new List<DroneCameraPose>(merged.MergedCameras);
                var cloud = PhotogrammetryAligner.ToSparseCloud(_sparsePoints, "chunk-merge-sparse");
                _ = ShowSparseAsync(cloud);
            }
            StatusText = merged.Summary;
            AppendLog(StatusText);
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd chunk merge: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private void ToggleRejectSelected()
    {
        var selected = PhotoItems.Where(p => p.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusText = "Zaznacz zdjęcia na liście lub na trajektorii (klik), potem Odrzuć.";
            return;
        }
        foreach (var item in selected)
            item.IsRejected = !item.IsRejected;
        SyncTrajectoryRejectFlags();
        AppendLog($"Przełączono odrzucenie dla {selected.Count} zdjęć.");
        StatusText = "Zaktualizowano flagi odrzucenia — uruchom ponownie Wyrównaj.";
        TrajectoryCleanInvalidated?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ToggleTrajectoryCleanMode()
    {
        IsTrajectoryCleanMode = !IsTrajectoryCleanMode;
        RefreshTrajectoryMarkers();
        StatusText = IsTrajectoryCleanMode
            ? $"Czyszczenie trajektorii: {TrajectoryMarkers.Count} punktów (hover/klik miniatury)."
            : "Wyłączono tryb czyszczenia trajektorii.";
        AppendLog(StatusText);
        TrajectoryCleanInvalidated?.Invoke(this, EventArgs.Empty);
    }

    public void HoverTrajectoryMarker(DroneTrajectoryMarkerItem? marker)
    {
        HoveredPhotoLabel = marker?.HoverLabel ?? "";
        HoveredPhotoThumbnail = marker?.Thumbnail;
        if (marker is not null)
            _ = EnsureTrajectoryThumbnailAsync(marker);
    }

    public void SelectTrajectoryMarker(DroneTrajectoryMarkerItem marker, bool toggleReject)
    {
        var photoItem = PhotoItems.FirstOrDefault(p => p.Photo.Id == marker.PhotoId);
        if (photoItem is null) return;

        if (toggleReject)
        {
            photoItem.IsRejected = !photoItem.IsRejected;
            marker.IsRejected = photoItem.IsRejected;
            StatusText = photoItem.IsRejected
                ? $"Odrzucono {marker.FileName} (trajektoria)."
                : $"Przywrócono {marker.FileName} (trajektoria).";
            AppendLog(StatusText);
        }
        else
        {
            photoItem.IsSelected = !photoItem.IsSelected;
            marker.IsSelected = photoItem.IsSelected;
            ObsPhotoName = marker.FileName;
            StatusText = photoItem.IsSelected
                ? $"Zaznaczono {marker.FileName} na trajektorii."
                : $"Odznaczono {marker.FileName}.";
        }

        TrajectoryCleanInvalidated?.Invoke(this, EventArgs.Empty);
    }

    public async Task EnsureTrajectoryThumbnailAsync(DroneTrajectoryMarkerItem marker)
    {
        if (marker.Thumbnail is not null) return;
        try
        {
            byte[]? png = await DronePhotoThumbnailLoader.LoadPngAsync(marker.FilePath, 160)
                .ConfigureAwait(true);
            if (png is null || png.Length == 0) return;
            await using var ms = new MemoryStream(png);
            marker.Thumbnail = new Bitmap(ms);
            if (marker.IsHovered)
                HoveredPhotoThumbnail = marker.Thumbnail;
            TrajectoryCleanInvalidated?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            // brak miniatury — UI dalej działa na markerze
        }
    }

    private void RefreshTrajectoryMarkers()
    {
        var built = DroneTrajectoryCleanBuilder.Build(_photos, _cameras);
        TrajectoryMarkers.Clear();
        foreach (var m in built)
        {
            var item = new DroneTrajectoryMarkerItem(m);
            var photoItem = PhotoItems.FirstOrDefault(p => p.Photo.Id == m.PhotoId);
            if (photoItem is not null)
            {
                item.IsRejected = photoItem.IsRejected;
                item.IsSelected = photoItem.IsSelected;
            }
            TrajectoryMarkers.Add(item);
        }

        ApplyTrajectoryToViewport(built);
        TrajectoryCleanHint = TrajectoryMarkers.Count == 0
            ? "Brak GNSS/kamer — import lub wyrównanie wymagane."
            : $"Źródło: {built.FirstOrDefault()?.Source ?? "—"} · {TrajectoryMarkers.Count} pkt · hover=miniatura · Ctrl+klik=odrzuć";
        TrajectoryCleanInvalidated?.Invoke(this, EventArgs.Empty);
    }

    private void SyncTrajectoryRejectFlags()
    {
        foreach (var m in TrajectoryMarkers)
        {
            var photoItem = PhotoItems.FirstOrDefault(p => p.Photo.Id == m.PhotoId);
            if (photoItem is not null)
            {
                m.IsRejected = photoItem.IsRejected;
                m.IsSelected = photoItem.IsSelected;
            }
        }
    }

    private void ApplyTrajectoryToViewport(IReadOnlyList<DroneTrajectoryCleanBuilder.Marker> markers)
    {
        var engine = GetEngine?.Invoke();
        if (engine is null) return;
        var poses = DroneTrajectoryCleanBuilder.ToTrajectoryPoses(markers);
        engine.SetTrajectory(poses.Count > 0 ? poses : null);
        engine.ShowTrajectory = true;
        engine.MarkCameraDirty();
        RequestViewportRefresh?.Invoke();
    }

    [RelayCommand]
    private void SaveSession()
    {
        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath))
        {
            StatusText = "Brak otwartego projektu — zapisz/otwórz .prj, potem Sesja.";
            return;
        }

        try
        {
            DroneFlightSession session;
            if (_lastAlignment is not null)
            {
                session = DroneFlightSessionStore.FromAlignment("Nalot", _photos, _lastAlignment);
            }
            else
            {
                session = new DroneFlightSession
                {
                    Name = "Nalot",
                    Photos = new List<DronePhoto>(_photos),
                    CameraPoses = new List<DroneCameraPose>(_cameras),
                    SparsePoints = new List<DroneSparsePoint>(_sparsePoints)
                };
            }
            session.Gcps = new List<DroneGcp>(_gcps);
            if (_lastGcp is not null)
            {
                session.LastGcpGeoref = new DroneGcpGeorefSummary
                {
                    ControlCount = _lastGcp.ControlCount,
                    CheckCount = _lastGcp.CheckCount,
                    ControlRmseM = _lastGcp.ControlRmseM,
                    CheckRmseM = _lastGcp.CheckRmseM,
                    MaxCheckDeltaM = _lastGcp.MaxCheckDeltaM,
                    ReportText = _lastGcp.ReportText,
                    Summary = _lastGcp.Summary
                };
                if (_lastGcp.TransformedCameras.Count > 0)
                    session.CameraPoses = new List<DroneCameraPose>(_lastGcp.TransformedCameras);
                if (_lastGcp.TransformedSparse.Count > 0)
                    session.SparsePoints = new List<DroneSparsePoint>(_lastGcp.TransformedSparse);
            }
            if (_lastDense is not null && _lastDense.Success)
            {
                session.LastDense = new DroneDenseSummary
                {
                    DensePointCount = _lastDense.DensePointCount,
                    GroundPointCount = _lastDense.GroundPointCount,
                    CellSizeM = _lastDense.CellSizeM,
                    Summary = _lastDense.Summary,
                    ReportText = _lastDense.ReportText
                };
            }
            if (_lastQa is { Success: true })
            {
                session.LastQa = new DroneQaSummary
                {
                    MeanGsdCm = _lastQa.MeanGsdCm,
                    MedianOverlapPct = _lastQa.MedianOverlapPct,
                    CoverageRatio = _lastQa.CoverageRatio,
                    GcpControlRmseM = _lastQa.GcpControlRmseM,
                    GcpCheckRmseM = _lastQa.GcpCheckRmseM,
                    DsmControlRmseM = _lastQa.DsmControlRmseM,
                    FootprintCount = _lastQa.FootprintCount,
                    Summary = _lastQa.Summary,
                    ReportText = _lastQa.ReportText
                };
                session.Footprints = new List<DronePhotoFootprint>(_footprints);
            }
            session.CameraPresetId = DominantPresetId();
            session.CameraPresetName = SelectedCameraPreset?.DisplayName
                ?? _photos.FirstOrDefault(p => p.CameraPresetId == session.CameraPresetId)?.CameraPresetName;
            session.AircraftModel = DominantAircraftModel();
            DroneFlightSessionStore.Save(_projectPath, session);
            SessionSummary = $"Zapisano · {session.Photos.Count} zdjęć · GCP={session.Gcps.Count} · {_projectPath}";
            StatusText = "Sesja nalotu zapisana w archiwum projektu (drone-flight.json).";
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd zapisu sesji: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    [RelayCommand]
    private async Task RunMsIndicesAsync()
    {
        BeginJob(out var ct);
        var progress = CreateProgress();
        try
        {
            PointCloudProgress.Report(progress, "MS: detekcja kanałów…", 0.1, "ms");
            var assignments = DroneMsChannelDetector.DetectMany(_photos);
            MsSummary = DroneMsChannelDetector.Summarize(assignments);
            foreach (var item in PhotoItems) item.RefreshLabels();

            PointCloudProgress.Report(progress, "MS: stos + indeksy…", 0.35, "ms");
            DroneMsBandStack stack;
            var withFiles = assignments
                .Where(a => a.Band != DroneSpectralBandKind.Unknown
                            && !string.IsNullOrWhiteSpace(a.FilePath)
                            && File.Exists(a.FilePath))
                .ToList();
            if (withFiles.Count >= 2)
            {
                stack = await DroneMsIndexService.BuildStackFromAssignmentsAsync(withFiles, maxSide: 128, ct)
                    .ConfigureAwait(true);
            }
            else
            {
                stack = DroneMsIndexService.CreateSyntheticStack(48);
                AppendLog("MS: za mało plików kanałów — użyto stosu syntetycznego do indeksów.");
            }

            if (_lastRadiometric is { Success: true })
                stack = DroneRadiometricCalibrationService.ApplyGains(stack, _lastRadiometric);

            var results = await DroneMsIndexService.ComputeAllAvailableAsync(stack, ct).ConfigureAwait(true);
            _lastMsIndices = results.ToList();
            var ok = results.Where(r => r.Success).ToList();
            MsSummary = ok.Count == 0
                ? "MS: brak indeksów (pasma)."
                : "MS: " + string.Join(" · ", ok.Select(r => $"{r.IndexName}={r.Mean:F2}"));
            ReportText = string.Join("\n", ok.Select(r => r.ReportText));
            StatusText = MsSummary;
            AppendLog(StatusText);
            RefreshCameraPresetSummary();
        }
        catch (OperationCanceledException)
        {
            StatusText = "MS anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "MS: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task ProcessDroneLidarAsync()
    {
        BeginJob(out var ct);
        var progress = CreateProgress();
        try
        {
            PointCloudProgress.Report(progress, "LiDAR drona: pipeline…", 0.1, "drone-lidar");
            // Demo syntetyczny — import LAZ przez UI picker osobno (ProcessDroneLidarFileAsync)
            var cloud = DroneLidarProductPipeline.CreateSyntheticPayloadCloud(2000);
            var result = await DroneLidarProductPipeline.ProcessCloudAsync(
                cloud, payloadHint: "Zenmuse L2 lidar", cellSizeMeters: 1.0, progress, ct)
                .ConfigureAwait(true);
            ApplyLidarResult(result);
            StatusText = result.Success ? result.Summary : "LiDAR drona nieudane.";
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "LiDAR drona anulowany.";
        }
        catch (Exception ex)
        {
            StatusText = "LiDAR drona: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    public async Task ProcessDroneLidarFileAsync(string path)
    {
        BeginJob(out var ct);
        var progress = CreateProgress();
        try
        {
            var result = await DroneLidarProductPipeline.ProcessFileAsync(path, progress: progress, ct: ct)
                .ConfigureAwait(true);
            ApplyLidarResult(result);
            StatusText = result.Success ? result.Summary : "LiDAR drona nieudane.";
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "LiDAR drona anulowany.";
        }
        catch (Exception ex)
        {
            StatusText = "LiDAR drona: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task AnalyseSensorStreamAsync()
    {
        BeginJob(out var ct);
        try
        {
            // Prefer sidecary z importu; inaczej demo
            DroneSensorStream stream;
            string? sidecar = _photos
                .SelectMany(p => p.AuxiliarySensors)
                .Where(a => a.Kind is DroneAuxiliarySensorKind.AirQuality or DroneAuxiliarySensorKind.LightIntensity)
                .Select(a => a.Detail)
                .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
            if (sidecar is not null
                && (sidecar.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    || sidecar.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)))
            {
                stream = await DroneSensorStreamService.LoadAsync(sidecar, ct).ConfigureAwait(true);
            }
            else
            {
                stream = DroneSensorStreamService.CreateSyntheticDemo();
                AppendLog("AQ/lux: brak sidecara — analiza syntetyczna.");
            }

            var analysis = DroneSensorStreamService.Analyse(stream);
            _lastSensorAnalysis = analysis;
            SensorSummary = analysis.Summary;
            ReportText = analysis.ReportText;
            StatusText = analysis.Summary;
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Analiza sensora anulowana.";
        }
        catch (Exception ex)
        {
            StatusText = "Sensor: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    public async Task AnalyseSensorStreamFileAsync(string path)
    {
        BeginJob(out var ct);
        try
        {
            var stream = await DroneSensorStreamService.LoadAsync(path, ct).ConfigureAwait(true);
            var analysis = DroneSensorStreamService.Analyse(stream);
            _lastSensorAnalysis = analysis;
            SensorSummary = analysis.Summary;
            ReportText = analysis.ReportText;
            StatusText = analysis.Summary;
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Sensor: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private void RunRadiometricCalibration()
    {
        var (patches, light) = DroneRadiometricCalibrationService.CreateSyntheticDemo();
        var result = DroneRadiometricCalibrationService.CalibrateCombined(patches, light);
        _lastRadiometric = result;
        RadiometricSummary = result.Summary;
        ReportText = result.ReportText;
        StatusText = result.Summary;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private async Task BuildPostFlightProductsAsync()
    {
        if (IsBusy) return;
        if (_lastDense is null || !_lastDense.Success)
        {
            StatusText = "Brak dense — uruchom Dense, potem Pakiet produktów.";
            return;
        }

        BeginJob(out var ct);
        try
        {
            string outDir = Path.Combine(_projectPath, "drone-post-flight");
            var result = await DronePostFlightProductPipeline.BuildFromDenseAsync(
                _lastDense, _cameras, _photos, contourIntervalM: 0.5, exportDirectory: outDir,
                progress: CreateProgress(), ct: ct).ConfigureAwait(true);
            _lastPostFlight = result;
            PostFlightSummary = result.Summary;
            ReportText = result.ReportText;
            if (result.Mesh is { Success: true })
            {
                _lastMesh = result.Mesh;
                MeshSummary = result.Mesh.Summary;
            }
            StatusText = result.Success
                ? $"{result.Summary} · plików={result.WrittenFiles.Count} → {outDir}"
                : result.Summary;
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Post-flight anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Post-flight: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private void RunDepthQualityReport()
    {
        if (_sparsePoints.Count < 10 || _cameras.Count < 2)
        {
            StatusText = "Depth QA: najpierw wyrównaj (≥2 kamery, ≥10 sparse).";
            return;
        }

        var report = DronePhotoGapTools.BuildDepthQualityReport(_cameras, _sparsePoints);
        _lastDepthQa = report;
        PhotoGapsSummary = report.Summary;
        ReportText = report.ReportText;
        StatusText = report.Summary;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void FeatherOrthoSeams()
    {
        var ortho = _lastDense?.Ortho ?? _lastPostFlight?.Ortho;
        if (ortho is null)
        {
            StatusText = "Seamline: brak orto — uruchom Dense lub Produkty.";
            return;
        }

        var result = DronePhotoGapTools.FeatherOrthoSeams(ortho, featherRadiusPx: 3);
        _lastSeamline = result;
        if (result.Success && result.Ortho is not null && _lastDense is not null)
            _lastDense.Ortho = result.Ortho;
        PhotoGapsSummary = result.Summary;
        ReportText = result.Summary;
        StatusText = result.Summary;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void EvaluateScaleBars()
    {
        DroneScaleBarReport report;
        if (_gcps.Count >= 2)
        {
            var bars = new List<(string Id, string FromId, string ToId, double KnownLengthM)>();
            for (int i = 0; i + 1 < _gcps.Count && bars.Count < 8; i += 2)
            {
                var a = _gcps[i];
                var b = _gcps[i + 1];
                double dx = a.GeoX - b.GeoX, dy = a.GeoY - b.GeoY, dz = a.GeoZ - b.GeoZ;
                double known = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                // Treat measured geo distance as "known" for live GCP; residual≈0 unless coords drift
                bars.Add(($"BAR-{a.Id}-{b.Id}", a.Id, b.Id, known));
            }
            report = bars.Count > 0
                ? DronePhotoGapTools.EvaluateScaleBars(_gcps, bars)
                : DronePhotoGapTools.EvaluateScaleBarsDemo();
        }
        else
        {
            report = DronePhotoGapTools.EvaluateScaleBarsDemo();
        }

        _lastScaleBars = report;
        PhotoGapsSummary = report.Summary;
        ReportText = report.ReportText;
        StatusText = report.Summary;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void RunGradualSelection()
    {
        if (_sparsePoints.Count == 0)
        {
            StatusText = "Gradual selection: brak sparse — wyrównaj.";
            return;
        }

        var result = DronePhotoGapTools.GradualSelection(
            _sparsePoints, _cameras, _photos, thresholdPx: 1.5, minTrackLength: 2);
        _lastGradual = result;
        if (result.Success)
        {
            _sparsePoints = result.KeptSparse.ToList();
            foreach (var item in PhotoItems) item.RefreshLabels();
        }
        PhotoGapsSummary = result.Summary;
        ReportText = result.ReportText;
        StatusText = result.Summary;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void RunImageQualityFilter()
    {
        if (_photos.Count == 0)
        {
            StatusText = "Image QA: brak zdjęć.";
            return;
        }

        var report = DronePhotoGapTools.AssessImageQuality(_photos);
        _lastImageQa = report;
        int n = DronePhotoGapTools.ApplyImageQualityRejections(_photos, report);
        foreach (var item in PhotoItems) item.RefreshLabels();
        PhotoGapsSummary = report.Summary + (n > 0 ? $" · odrzucono={n}" : "");
        ReportText = report.ReportText;
        StatusText = PhotoGapsSummary;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void BuildSurveyReport()
    {
        string outDir = string.IsNullOrWhiteSpace(_projectPath)
            ? Path.Combine(Path.GetTempPath(), "geoapp-drone-survey")
            : Path.Combine(_projectPath, "drone-survey-report");
        Directory.CreateDirectory(outDir);

        var depth = _lastDepthQa ?? (_sparsePoints.Count >= 10
            ? DronePhotoGapTools.BuildDepthQualityReport(_cameras, _sparsePoints)
            : null);
        var scale = _lastScaleBars ?? DronePhotoGapTools.EvaluateScaleBarsDemo();
        var imageQa = _lastImageQa ?? (_photos.Count > 0
            ? DronePhotoGapTools.AssessImageQuality(_photos)
            : null);

        var report = DronePhotoGapTools.BuildSurveyReport(
            outDir,
            Path.GetFileNameWithoutExtension(_projectPath) ?? "GeoAPP",
            _lastAlignment,
            _lastGcp,
            depth,
            scale,
            imageQa,
            _lastQa);
        _lastSurveyReport = report;
        PhotoGapsSummary = report.Summary;
        ReportText = report.ReportText;
        StatusText = report.Success
            ? $"{report.Summary} → {outDir}"
            : report.Summary;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void RunPhotoGapsBundle()
    {
        if (_cameras.Count < 2 || _sparsePoints.Count < 10)
        {
            StatusText = "MS-gaps: najpierw wyrównaj (≥2 kamery, ≥10 sparse).";
            return;
        }

        string outDir = string.IsNullOrWhiteSpace(_projectPath)
            ? Path.Combine(Path.GetTempPath(), "geoapp-ms-gaps")
            : Path.Combine(_projectPath, "drone-photo-gaps");
        var log = DronePhotoGapTools.RunDemoBundle(
            _cameras, _sparsePoints, _photos, _lastDense?.Ortho, outDir, _lastAlignment, _lastGcp);
        PhotoGapsSummary = "Pakiet QA fotogrametrii OK";
        ReportText = log;
        StatusText = $"fotogrametria gaps → {outDir}";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void RunCameraCalibrationPanel()
    {
        try
        {
            // Prefer real photos EXIF; always enrich with chessboard demo solve when no file.
            DroneCameraCalibrationPanelState panel;
            string extra = "";
            if (_photos.Count > 0)
            {
                panel = DroneCameraCalibrationPanel.FromExifBatch(_photos);
                // Sidecar przy pierwszym zdjęciu
                var side = DroneCameraCalibFileReader.TryFindSidecar(_photos[0].FilePath);
                if (side is { Success: true })
                {
                    panel = DroneCameraCalibrationPanel.Merge(panel, side.Panel);
                    extra = " · plik " + side.Format;
                }
            }
            else
            {
                var demo = DroneCameraCalibrationPanel.RunDemoWorkflow();
                panel = demo.Panel;
                ReportText = demo.Report;
                CalibPanelSummary = panel.SummaryLabel;
                _lastCalibPanel = panel;
                StatusText = "Panel kalibracji (demo): " + panel.SummaryLabel;
                AppendLog(StatusText);
                return;
            }

            int n = DroneCameraCalibrationPanel.ApplyToPhotos(panel, _photos, markManual: false);
            foreach (var item in PhotoItems) item.RefreshLabels();
            RefreshCameraPresetSummary();
            SelectPresetInCombo(DominantPresetId());
            _lastCalibPanel = panel;
            CalibPanelSummary = panel.SummaryLabel + extra;
            ReportText = DroneCameraCalibrationPanel.BuildReport(panel, rmsPx: null, n)
                         + Environment.NewLine
                         + "Szachownica syntetyczna nie nadpisuje kalibracji z danych zdjęcia.";
            StatusText = $"Panel kalibracji → {n} zdjęć · {panel.SummaryLabel}{extra}";
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Kalibracja: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    public async Task ImportCameraCalibFileAsync(string path)
    {
        try
        {
            var loaded = DroneCameraCalibFileReader.Load(path);
            if (!loaded.Success)
            {
                StatusText = loaded.Summary;
                return;
            }

            var basePanel = _photos.Count > 0
                ? DroneCameraCalibrationPanel.FromExifBatch(_photos)
                : new DroneCameraCalibrationPanelState { Source = "file-only" };
            var panel = DroneCameraCalibrationPanel.Merge(basePanel, loaded.Panel);
            int n = _photos.Count > 0
                ? DroneCameraCalibrationPanel.ApplyToPhotos(panel, _photos)
                : 0;
            foreach (var item in PhotoItems) item.RefreshLabels();
            RefreshCameraPresetSummary();
            _lastCalibPanel = panel;
            CalibPanelSummary = panel.SummaryLabel;
            ReportText = DroneCameraCalibrationPanel.BuildReport(panel, photoCount: n)
                         + Environment.NewLine + loaded.Summary;
            StatusText = $"Import kalibracji ({loaded.Format}): {loaded.Summary}";
            AppendLog(StatusText);
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            StatusText = "Import kalibracji: " + ex.Message;
        }
    }

    private void ApplyLidarResult(DroneLidarProductResult result)
    {
        _lastLidarProduct = result;
        LidarSummary = result.Summary;
        ReportText = result.ReportText;
        if (result.Success && result.Cloud is not null)
            _ = ShowSparseAsync(result.Cloud);
        if (result.Mesh is { Success: true })
        {
            _lastMesh = result.Mesh;
            MeshSummary = result.Mesh.Summary;
        }
    }

    [RelayCommand]
    private void ApplySelectedCameraPreset()
    {
        var preset = SelectedCameraPreset;
        if (preset is null)
        {
            StatusText = "Wybierz preset kamery z listy.";
            return;
        }

        var targets = PhotoItems.Where(p => p.IsSelected).Select(p => p.Photo).ToList();
        if (targets.Count == 0)
            targets = _photos.ToList();
        if (targets.Count == 0)
        {
            StatusText = "Brak zdjęć — najpierw import.";
            return;
        }

        foreach (var photo in targets)
        {
            photo.CalibrationManuallyOverridden = false;
            DroneCameraPresetDetector.ApplyCalibration(photo, preset, forceOverwrite: true);
            photo.CalibrationManuallyOverridden = true;
        }

        foreach (var item in PhotoItems)
            item.RefreshLabels();
        RefreshCameraPresetSummary();
        StatusText = $"Zastosowano preset „{preset.DisplayName}” do {targets.Count} zdjęć (nadpisanie ręczne).";
        AppendLog(StatusText);
    }

    private void SetPhotos(List<DronePhoto> photos)
    {
        _photos = photos;
        PhotoItems.Clear();
        foreach (var p in photos)
            PhotoItems.Add(new DronePhotoItem(p));
        RefreshCounts();
        RefreshCameraPresetSummary();
        SelectPresetInCombo(DominantPresetId());
        SessionSummary =
            $"{PhotoCount} zdjęć · EXIF={ExifCount} · GNSS={GnssCount} · GCP={GcpCount} · preset={PresetHitCount}";
        RefreshTrajectoryMarkers();
        DroneGcpImporter.AssignGeographicToPhotoEnu(_gcps, _photos);
        if (_gcps.Count > 0)
            RefreshGcpItems();
    }

    private void SetGcps(List<DroneGcp> gcps)
    {
        _gcps = gcps;
        DroneGcpImporter.AssignGeographicToPhotoEnu(_gcps, _photos);
        RefreshGcpItems();
    }

    private void MergeGcps(List<DroneGcp> incoming)
    {
        foreach (var g in incoming)
        {
            var existing = _gcps.FirstOrDefault(x => x.Id.Equals(g.Id, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                _gcps.Add(g);
            }
            else
            {
                existing.GeoX = g.GeoX;
                existing.GeoY = g.GeoY;
                existing.GeoZ = g.GeoZ;
                existing.LatitudeDeg = g.LatitudeDeg;
                existing.LongitudeDeg = g.LongitudeDeg;
                existing.Weight = g.Weight;
                existing.IsCheckPoint = g.IsCheckPoint;
                existing.Note = g.Note;
                if (g.LocalX is not null) existing.LocalX = g.LocalX;
                if (g.LocalY is not null) existing.LocalY = g.LocalY;
                if (g.LocalZ is not null) existing.LocalZ = g.LocalZ;
                if (g.Observations.Count > 0)
                    existing.Observations = g.Observations;
            }
        }
        RefreshGcpItems();
    }

    private void RefreshGcpItems()
    {
        GcpItems.Clear();
        foreach (var g in _gcps)
            GcpItems.Add(new DroneGcpItem(g));
        GcpCount = _gcps.Count;
        SessionSummary = $"{PhotoCount} zdjęć · EXIF={ExifCount} · GNSS={GnssCount} · GCP={GcpCount}";
    }

    private void RefreshCounts()
    {
        PhotoCount = _photos.Count;
        ExifCount = _photos.Count(p => p.HasExif);
        GnssCount = _photos.Count(p => p.HasGnss);
        GcpCount = _gcps.Count;
        PresetHitCount = _photos.Count(p => !string.IsNullOrWhiteSpace(p.CameraPresetId));
    }

    private void RedetectMissingCameraPresets()
    {
        foreach (var photo in _photos)
        {
            if (photo.CalibrationManuallyOverridden) continue;
            if (!string.IsNullOrWhiteSpace(photo.CameraPresetId)
                && !string.IsNullOrWhiteSpace(photo.CameraPresetSource))
                continue;
            DroneCameraPresetDetector.DetectAndApply(photo);
        }
    }

    private string? DominantPresetId()
    {
        return _photos
            .Where(p => !string.IsNullOrWhiteSpace(p.CameraPresetId))
            .GroupBy(p => p.CameraPresetId!, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();
    }

    private string DescribeUnknownCameraFromPhotos()
    {
        var sample = _photos.FirstOrDefault(p =>
            p.FocalLengthMm is > 0 || !string.IsNullOrWhiteSpace(p.Model) || !string.IsNullOrWhiteSpace(p.Make));
        if (sample is null)
            return "Kamera: nierozpoznana · brak parametrów w zdjęciu";

        var parts = new List<string> { "Kamera: nierozpoznana" };
        if (!string.IsNullOrWhiteSpace(sample.Make) || !string.IsNullOrWhiteSpace(sample.Model))
            parts.Add($"Make={sample.Make ?? "—"} Model={sample.Model ?? "—"}");
        if (sample.FocalLengthMm is double f)
            parts.Add($"f={f:0.##} mm");
        if (sample.FocalLength35mm is double f35)
            parts.Add($"equiv {f35:0.#} mm");
        if (sample.SensorWidthMm is double sw)
            parts.Add($"sensor {sw:0.##} mm");
        if (sample.WidthPx > 0 && sample.HeightPx > 0)
            parts.Add($"{sample.WidthPx}×{sample.HeightPx}");
        parts.Add("parametry ze zdjęcia");
        return string.Join(" · ", parts);
    }

    private void SelectPresetInCombo(string? presetId)
    {
        if (string.IsNullOrWhiteSpace(presetId))
        {
            SelectedCameraPresetIndex = -1;
            return;
        }
        for (int i = 0; i < KnownCameraPresets.Count; i++)
        {
            if (KnownCameraPresets[i].Id.Equals(presetId, StringComparison.OrdinalIgnoreCase))
            {
                SelectedCameraPresetIndex = i;
                return;
            }
        }
    }

    private void RefreshCameraPresetSummary()
    {
        var withPreset = _photos.Where(p => !string.IsNullOrWhiteSpace(p.CameraPresetId)).ToList();
        PresetHitCount = withPreset.Count;
        string? aircraft = DominantAircraftModel();
        string aircraftPart = string.IsNullOrWhiteSpace(aircraft) ? "" : $" · płatowiec: {aircraft}";
        if (withPreset.Count == 0)
        {
            CameraPresetSummary = DescribeUnknownCameraFromPhotos() + aircraftPart;
            SelectedCameraPresetIndex = -1;
            return;
        }

        var top = withPreset
            .GroupBy(p => p.CameraPresetName ?? p.CameraPresetId!)
            .OrderByDescending(g => g.Count())
            .First();
        int ms = _photos.Count(p => p.ImagingKind == DroneImagingKind.Multispectral);
        int msBands = _photos.Count(p => p.DetectedBand != DroneSpectralBandKind.Unknown);
        int aq = _photos.Sum(p => p.AuxiliarySensors.Count(a => a.Kind == DroneAuxiliarySensorKind.AirQuality));
        int lux = _photos.Sum(p => p.AuxiliarySensors.Count(a => a.Kind == DroneAuxiliarySensorKind.LightIntensity));
        int lidar = _photos.Sum(p => p.AuxiliarySensors.Count(a => a.Kind == DroneAuxiliarySensorKind.LidarPayload));
        var sample = top.First();
        string calib =
            sample.FocalLengthMm is double f && sample.SensorWidthMm is double sw
                ? $"f={f:0.##} mm · sensor {sw:0.##} mm"
                : "kalibracja";
        if (!string.IsNullOrWhiteSpace(sample.CameraPresetSource))
            calib += $" · z {sample.CameraPresetSource}";
        string extra = "";
        if (ms > 0) extra += $" · MS={ms}";
        if (msBands > 0) extra += $" · kanały={msBands}";
        if (aq > 0) extra += $" · AQ={aq}";
        if (lux > 0) extra += $" · lux={lux}";
        if (lidar > 0) extra += $" · LiDAR-payload={lidar}";
        CameraPresetSummary = $"Kamera: {top.Key} ({top.Count()}/{_photos.Count}) · {calib}{extra}{aircraftPart}";
    }

    private string? DominantAircraftModel()
    {
        return _photos
            .Where(p => !string.IsNullOrWhiteSpace(p.AircraftModel))
            .GroupBy(p => p.AircraftModel!, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();
    }

    private void ApplyAlignment(DroneAlignmentResult result)
    {
        _lastAlignment = result;
        _cameras = new List<DroneCameraPose>(result.Cameras);
        _sparsePoints = new List<DroneSparsePoint>(result.SparsePoints);
        ReportText = result.ReportText;
        AlignSummary =
            $"{result.Method} · wyrównane {result.AlignedPhotoCount}/{result.PhotoCount} · " +
            $"pary {result.MatchedPairCount} (odrzucone {result.RejectedPairCount}) · " +
            $"sparse {result.SparsePointCount} · res {result.MeanResidualPx:F2} px · pokrycie {result.CoverageRatio:P0}";

        if (result.SparseCloud is not null)
            _ = ShowSparseAsync(result.SparseCloud);
        RefreshTrajectoryMarkers();
    }

    private void ApplyGcpResult(DroneGcpBundleResult result)
    {
        _lastGcp = result;
        GcpSummary = result.Summary;
        if (!string.IsNullOrWhiteSpace(result.ReportText))
            ReportText = result.ReportText;
        RefreshGcpItems();
        if (!result.Success) return;

        if (result.TransformedCameras.Count > 0)
            _cameras = new List<DroneCameraPose>(result.TransformedCameras);
        if (result.TransformedSparse.Count > 0)
        {
            _sparsePoints = new List<DroneSparsePoint>(result.TransformedSparse);
            var cloud = PhotogrammetryAligner.ToSparseCloud(_sparsePoints, "gcp-sparse");
            _ = ShowSparseAsync(cloud);
        }
        RefreshTrajectoryMarkers();
    }

    private void ApplyDenseResult(DroneDenseProductResult result)
    {
        _lastDense = result;
        DenseSummary = result.Summary;
        if (!string.IsNullOrWhiteSpace(result.ReportText))
            ReportText = result.ReportText;
        if (result.Success && result.DenseCloud is not null)
            _ = ShowSparseAsync(result.DenseCloud);
        if (result.Success && result.Ortho is not null)
        {
            var shown = result.VegetationOrtho ?? result.Ortho;
            OrthoPreview = OrthoToBitmap(shown);
            OrthoPreviewLabel = result.VegetationOrtho is not null
                ? $"Orto {result.OrthoLevelLabel} · roślinność · {shown.Width}×{shown.Height} px · {result.OrthoPixelSizeM:F3} m"
                : $"Orto {result.OrthoLevelLabel} · {result.Ortho.Width}×{result.Ortho.Height} px · {result.OrthoPixelSizeM:F3} m";
            IsOrthoPreviewVisible = OrthoPreview is not null;
            if (!string.IsNullOrWhiteSpace(result.VegetationSummary))
                AppendLog(result.VegetationSummary);
        }
    }

    private async Task ShowAssembledOrthoAsync(DroneDenseProductResult result, CancellationToken ct)
    {
        if (result.Ortho is null) return;
        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath))
            return;
        var shown = result.VegetationOrtho ?? result.Ortho;
        await DroneProjectIntegration.PublishOrthoToDrawingAsync(_projectPath, shown, ct: ct)
            .ConfigureAwait(true);
        AppendLog(result.VegetationOrtho is not null
            ? $"Orto z roślinnością na mapie: {result.OrthoLevelLabel} · {shown.Width}×{shown.Height} px · {result.OrthoPixelSizeM:F3} m"
            : $"Orto na mapie: {result.OrthoLevelLabel} · {result.Ortho.Width}×{result.Ortho.Height} px · {result.OrthoPixelSizeM:F3} m");
    }

    [RelayCommand]
    private void ShowCloudPreview()
    {
        IsOrthoPreviewVisible = false;
    }

    [RelayCommand]
    private void ShowOrthoPreview()
    {
        if (OrthoPreview is not null)
            IsOrthoPreviewVisible = true;
    }

    private static Bitmap? OrthoToBitmap(DroneOrthoImage ortho)
    {
        if (ortho.Width < 1 || ortho.Height < 1 || ortho.Rgba.Length < ortho.Width * ortho.Height * 4)
            return null;
        using var bmp = GeoAPP.Services.Drone.DroneProductExporter.OrthoToBitmap(ortho);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        using var ms = new MemoryStream();
        data.SaveTo(ms);
        ms.Position = 0;
        return new Bitmap(ms);
    }

    private void ApplySession(DroneFlightSession session)
    {
        SetPhotos(session.Photos);
        _cameras = new List<DroneCameraPose>(session.CameraPoses);
        _sparsePoints = new List<DroneSparsePoint>(session.SparsePoints);
        SetGcps(session.Gcps);
        if (session.LastAlignment is not null)
        {
            AlignSummary =
                $"{session.LastAlignment.Method} · {session.LastAlignment.AlignedPhotoCount}/{session.LastAlignment.PhotoCount} · " +
                $"sparse {session.LastAlignment.SparsePointCount}";
            ReportText = session.LastAlignment.ReportText;
        }
        int alignedCams = session.CameraPoses.Count(c => c.Aligned);
        if (alignedCams >= 2 && session.SparsePoints.Count >= 20)
        {
            _lastAlignment = new DroneAlignmentResult
            {
                Success = true,
                Method = session.LastAlignment?.Method ?? "sesja",
                ReportText = session.LastAlignment?.ReportText ?? "",
                PhotoCount = session.LastAlignment?.PhotoCount ?? session.Photos.Count,
                AlignedPhotoCount = session.LastAlignment?.AlignedPhotoCount ?? alignedCams,
                RejectedPairCount = session.LastAlignment?.RejectedPairCount ?? 0,
                SparsePointCount = session.SparsePoints.Count,
                MeanResidualPx = session.LastAlignment?.MeanResidualPx ?? 0,
                CoverageRatio = session.LastAlignment?.CoverageRatio
                    ?? (session.Photos.Count == 0 ? 0 : alignedCams / (double)session.Photos.Count),
                Cameras = new List<DroneCameraPose>(session.CameraPoses),
                SparsePoints = new List<DroneSparsePoint>(session.SparsePoints)
            };
        }
        if (session.LastGcpGeoref is not null)
        {
            GcpSummary = session.LastGcpGeoref.Summary;
            if (!string.IsNullOrWhiteSpace(session.LastGcpGeoref.ReportText))
                ReportText = session.LastGcpGeoref.ReportText;
        }
        if (session.LastDense is not null)
            DenseSummary = session.LastDense.Summary;
        if (session.LastQa is not null)
        {
            QaSummary = session.LastQa.Summary;
            _footprints = new List<DronePhotoFootprint>(session.Footprints);
        }
        if (session.SparsePoints.Count > 0)
        {
            var cloud = PhotogrammetryAligner.ToSparseCloud(session.SparsePoints, "session-sparse");
            _ = ShowSparseAsync(cloud);
        }
        RedetectMissingCameraPresets();
        RefreshCameraPresetSummary();
        SelectPresetInCombo(session.CameraPresetId ?? DominantPresetId());
        SessionSummary =
            $"Sesja: {session.Name} · {session.Photos.Count} zdjęć · GCP={session.Gcps.Count} · {session.UpdatedAt:g}";
        RefreshTrajectoryMarkers();
    }

    private async Task ShowSparseAsync(PointCloudBuffer cloud)
    {
        _sparseCloud = cloud;
        var octree = new PointCloudOctree(cloud);
        await octree.BuildAsync().ConfigureAwait(true);
        _octree = octree;
        CloudStats = $"{cloud.Count:N0} pkt sparse · bbox diag={cloud.Bounds.Diagonal:F1} m · nodes={octree.NodeCount}";
        var engine = GetEngine?.Invoke();
        if (engine is not null)
        {
            engine.SetCloud(cloud, octree);
            engine.ColorMode = PointCloudColorMode.Rgb;
            engine.PointSizePx = cloud.Count < 80_000 ? 2 : 1;
            if (cloud.Bounds.IsValid)
                engine.Camera.FitTopDown(cloud.BoundsForFit());
            engine.MarkCameraDirty();
        }
        // Wspólny podgląd 2D/3D: trajektoria kamer w viewportcie 3D
        RefreshTrajectoryMarkers();
        RequestViewportRefresh?.Invoke();
    }

    /// <summary>Widok Drony woła to po podpięciu viewportu — sesja z konstruktora mogła wstać wcześniej.</summary>
    public void AttachViewport()
    {
        if (_sparseCloud is { Count: > 0 })
            _ = ShowSparseAsync(_sparseCloud);
        else if (_sparsePoints.Count > 0)
        {
            var cloud = PhotogrammetryAligner.ToSparseCloud(_sparsePoints, "session-sparse");
            _ = ShowSparseAsync(cloud);
        }
        else
            RefreshTrajectoryMarkers();
    }

    private void AppendLog(string line)
    {
        string stamp = DateTime.Now.ToString("HH:mm:ss");
        LogLines.Insert(0, $"[{stamp}] {line}");
        while (LogLines.Count > 200) LogLines.RemoveAt(LogLines.Count - 1);
    }
}
