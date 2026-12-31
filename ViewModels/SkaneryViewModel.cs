using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services;
using GeoAPP.Services.PointCloud;
using GeoAPP.Services.PublicationQa;

namespace GeoAPP.ViewModels;

public partial class SkaneryViewModel : ViewModelBase
{
    private readonly string _projectPath;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _processCts;
    private PointCloudOctree? _octree;
    private PointCloudBuffer? _rawCloud;
    private PointCloudBuffer? _processedCloud;
    private PointCloudBuffer? _fineTuneReference;
    private PointCloudBuffer? _fineTuneMoving;
    private PointCloudOctree? _fineTuneMovingOctree;
    private ManualFineTuneTransform _fineTune = new();
    private List<GroundControlPoint> _gcps = new();
    private List<TlsSurveyTarget> _tlsTargets = new();
    private List<(string Id, double A, double B, double H)> _tlsControls = new();
    private List<TlsDiskTargetDetector.Hit> _detectedTlsHits = new();
    private List<TrajectoryPose> _lastTrajectory = new();
    private bool _lastAssembleFromSessionPoses;
    private List<GpsTrackSample> _gpsTrack = new();
    private ClassificationModel? _userModel;
    private IReadOnlyList<ClassificationModel>? _specialistPack;
    private OssClassificationBridge.BridgeContext? _activeOssBridge;
    /// <summary>Ścieżki artefaktów pośrednich (geoapp_assemble, *_trajectory.csv) — kasowane po Export LAZ.</summary>
    private readonly List<string> _processingTempPaths = new();

    public ObservableCollection<string> LogLines { get; } = new();
    public ObservableCollection<RemoteClassificationModelItem> RemoteClassificationModels { get; } = new();
    public ObservableCollection<UserClassificationModelItem> UserClassificationModels { get; } = new();
    public ObservableCollection<SceneAiModelItem> SceneAiModels { get; } = new();
    public IReadOnlyList<string> TrainDataSourceOptions { get; } = ["Aktywna chmura", "Plik LAZ/LAS"];
    public Array ScannerKinds { get; } = Enum.GetValues(typeof(ScannerKind));
    public IReadOnlyList<PointCloudColorModeOption> ColorModeOptions { get; } = PointCloudColorModeCatalog.Modes;
    public Array TlsRegistrationModes { get; } = Enum.GetValues(typeof(TlsRegistrationMode));
    public IReadOnlyList<ClassificationMethodOption> ClassificationMethodOptions { get; } = ClassificationMethodCatalog.Methods;
    public IReadOnlyList<ClassificationPaletteItem> ClassPalette { get; } = AsprsClassification.Palette;
    public ObservableCollection<ClassVisibilityItem> ClassVisibilityItems { get; } = new(
        AsprsClassification.Palette.Select(p => new ClassVisibilityItem(p)));
    public IReadOnlyList<PipelineMethodOption> LioMethodOptions { get; } = PipelineMethodCatalog.LioMethods;
    public IReadOnlyList<PipelineMethodOption> SlamMethodOptions { get; } = PipelineMethodCatalog.SlamMethods;

    public Action? RequestViewportRefresh { get; set; }
    public Func<PointCloudRenderEngine?>? GetEngine { get; set; }
    public Action<ViewportInteractionMode, ManualFineTuneTransform?>? SetViewportInteraction { get; set; }

    [ObservableProperty] private string _statusText = "Gotowy — zaimportuj chmurę lub wczytaj przykład wydajnościowy.";
    [ObservableProperty] private double _jobProgress;
    [ObservableProperty] private string _jobProgressText = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _canCancelWork;
    [ObservableProperty] private ScannerKind _selectedScannerKind = ScannerKind.Auto;
    [ObservableProperty] private PipelineMethodOption _selectedLioMethod = PipelineMethodCatalog.DefaultLio;
    [ObservableProperty] private PipelineMethodOption _selectedSlamMethod = PipelineMethodCatalog.DefaultSlam;
    [ObservableProperty] private TlsRegistrationMode _selectedTlsMode = TlsRegistrationMode.IcpMultiView;
    [ObservableProperty] private PointCloudColorMode _colorMode = PointCloudColorMode.Height;
    [ObservableProperty] private PointCloudColorModeOption _selectedColorMode = PointCloudColorModeCatalog.Default;
    [ObservableProperty] private bool _showClassVisibilityPanel;
    [ObservableProperty] private bool _trainTreesOnly;
    [ObservableProperty] private string _rgbColorizeSummary = "";
    [ObservableProperty] private int _manualStationId;
    [ObservableProperty] private double _manualYawDeg;
    [ObservableProperty] private double _manualPitchDeg;
    [ObservableProperty] private double _manualRollDeg;
    [ObservableProperty] private bool _manualSpherical = true;
    [ObservableProperty] private bool _enableDisplayThinning;
    [ObservableProperty] private int _displayThinningN = 1000;
    [ObservableProperty] private int _maxPointsPerFrame = 450_000;
    [ObservableProperty] private string _cloudStats = "Brak danych";
    [ObservableProperty] private string _pipelineSummary = "";
    [ObservableProperty] private bool _showProcessed = true;
    [ObservableProperty] private int _trajectoryPoseCount;
    [ObservableProperty] private bool _showTrajectoryPath = true;
    [ObservableProperty] private int _gcpCount;
    [ObservableProperty] private int _tlsTargetCount;
    [ObservableProperty] private string _detectedTlsSummary = "";
    [ObservableProperty] private string _georefSummary = "";
    [ObservableProperty] private int _gpsTrackCount;
    [ObservableProperty] private string _gpsTrackSummary = "";
    [ObservableProperty] private double _gpsTimeOffsetSeconds;
    [ObservableProperty] private double _gpsTimeScale = 1.0;
    [ObservableProperty] private bool _gpsAutoTimeOffset = true;
    [ObservableProperty] private bool _gpsSnapMode;
    [ObservableProperty] private bool _isFineTuneMode;
    [ObservableProperty] private string _fineTuneSummary = "";
    [ObservableProperty] private string _projectScanSummary = "";
    [ObservableProperty] private string _methodHint =
        "★ Hybrid LIO + Pose-graph. Nowe: Dense LIO*/Adaptive LIO*/Coarse voxel*/P2P*/LI0*/Survey MLS · Multi-session/pairwise/PG+GNSS. Źródło FOSS: https://github.com/MapsHD/HDMapping";
    [ObservableProperty] private string _lioSlamToolbarCaption =
        $"Pipeline LIO / SLAM ({PipelineMethodCatalog.LioMethods.Count} LIO · {PipelineMethodCatalog.SlamMethods.Count} SLAM · ★ zalecane · ◎ Survey · LI0*)";
    [ObservableProperty] private string _computeBackendLabel =
        PointCloudCompute.BackendName + " · " + PointCloudCompute.HipInstallHintShort;
    [ObservableProperty] private ClassificationMethodOption _selectedClassificationMethod = ClassificationMethodCatalog.Default;
    [ObservableProperty] private ClassificationPaletteItem _selectedPaintClass = AsprsClassification.Palette[1];
    [ObservableProperty] private double _paintRadiusMeters = 2.0;
    [ObservableProperty] private double _paintHalfHeightMeters = 3.0;
    [ObservableProperty] private string _classificationSummary = "";
    [ObservableProperty] private string _assembleSummary = "";
    [ObservableProperty] private string _modelSummary = "Brak modelu — pobierz open weights lub wczytaj/wytrenuj.";
    [ObservableProperty] private string _remoteModelCatalogSummary = "Katalog modeli: nie załadowany";
    [ObservableProperty] private RemoteClassificationModelItem? _selectedRemoteModel;
    [ObservableProperty] private UserClassificationModelItem? _selectedUserModel;
    [ObservableProperty] private string _userModelLibrarySummary = "Biblioteka modeli użytkownika: —";
    [ObservableProperty] private string _specialistPackSummary = "Specjaliści one-class: nie wczytane";
    [ObservableProperty] private string _trainModelName = "user-model";
    [ObservableProperty] private string _selectedTrainDataSource = "Aktywna chmura";
    [ObservableProperty] private int _trainTreeCount = 64;
    [ObservableProperty] private int _trainMaxSamples = 80_000;
    [ObservableProperty] private int _trainSeed = 42;
    [ObservableProperty] private double _trainHoldoutPercent = 20;
    [ObservableProperty] private bool _trainUseGeometricFeatures = true;
    [ObservableProperty] private bool _trainStratifyByClass = true;
    [ObservableProperty] private bool _trainSkipUnlabeled = true;
    [ObservableProperty] private int _trainMaxDepth = 6;
    /// <summary>0 = wszystkie lidar*.laz w folderze (zalecane na długich MLS); &gt;0 = limit.</summary>
    [ObservableProperty] private int _assembleMaxFrames;
    [ObservableProperty] private int _assembleEveryNth = 25;
    /// <summary>Max kąt poprawki ICP vs IMU (°). Domyślnie 20 — powyżej algorytm zwykle się gubi.</summary>
    [ObservableProperty] private double _assembleImuMaxAngleDeg = 20;
    /// <summary>Włącz odrzut poprawek ICP przekraczających kąt IMU (auto ON przy składaniu).</summary>
    [ObservableProperty] private bool _assembleImuAngleGateEnabled = true;
    /// <summary>MLS: Off / Auto / ★ CharacteristicPoint (domyślnie ON — zalecane zamknięcie).</summary>
    [ObservableProperty] private ClosedLoopPolicyCatalog.Item _assembleClosedLoopOption =
        ClosedLoopPolicyCatalog.Find(ClosedLoopPolicy.CharacteristicPoint);
    public IReadOnlyList<ClosedLoopPolicyCatalog.Item> ClosedLoopOptions { get; } = ClosedLoopPolicyCatalog.All;
    public ClosedLoopPolicy AssembleClosedLoop => AssembleClosedLoopOption?.Policy ?? ClosedLoopPolicy.CharacteristicPoint;
    /// <summary>
    /// ★ Domyślnie ON: Składaj raw z session_poses.mrp → remesh RAW×MRP (0.8.46).
    /// OFF = katalog LIO/SLAM z comboboxów (A/B metod nawet gdy MRP jest na dysku).
    /// </summary>
    [ObservableProperty] private bool _assemblePreferRawMrpRemesh = true;
    [ObservableProperty] private string _lastAssembleFolder = "";
    [ObservableProperty] private bool _canReassembleLast;
    /// <summary>Lista lidar*.laz z LastAssembleFolder (kolejność numeryczna) do ręcznego A/B.</summary>
    public ObservableCollection<ManualPairAligner.FrameItem> ManualAlignFrames { get; } = new();
    [ObservableProperty] private ManualPairAligner.FrameItem? _selectedManualFrameA;
    [ObservableProperty] private ManualPairAligner.FrameItem? _selectedManualFrameB;
    /// <summary>4-DOF (Tx,Ty,Tz,Yaw) — domyślnie ON dla MLS.</summary>
    [ObservableProperty] private bool _manualAlignPlanar = true;
    [ObservableProperty] private bool _isManualPairSession;
    [ObservableProperty] private string _manualPairSummary = "Brak ręcznych więzów A↔B";
    private readonly List<ManualPairConstraint> _manualPairConstraints = new();
    private double? _lastManualSnapRmse;
    [ObservableProperty] private SceneAiModelItem? _selectedSceneAiModel;
    [ObservableProperty] private string _sceneAiCatalogSummary = "Scene AI: katalog nie załadowany";
    [ObservableProperty] private string _sceneAiLicenseSummary = "";
    [ObservableProperty] private bool _sceneAiDensify = true;
    [ObservableProperty] private bool _sceneAiStabilize = true;
    [ObservableProperty] private bool _sceneAiDropSky = true;
    [ObservableProperty] private bool _useSceneAiForVideoCloud = true;
    [ObservableProperty] private string _sceneAiCustomPath = "";

    public SkaneryViewModel(string projectPath = "")
    {
        _projectPath = projectPath ?? "";
        foreach (var item in ClassVisibilityItems)
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ClassVisibilityItem.IsVisible))
                    OnClassVisibilityToggled();
            };
        _ = LoadRemoteModelCatalogCoreAsync(preferRemote: false);
        _ = RefreshUserModelLibraryAsync();
        _ = LoadSceneAiCatalogAsync(preferRemote: false);
        RefreshProjectScanSummary();
    }

    partial void OnSelectedSceneAiModelChanged(SceneAiModelItem? value)
    {
        SceneAiLicenseSummary = value is null
            ? ""
            : value.LicenseLine + (string.IsNullOrWhiteSpace(value.Info.HomepageUrl) ? "" : " · " + value.Info.HomepageUrl);
    }

    partial void OnColorModeChanged(PointCloudColorMode value)
    {
        var opt = PointCloudColorModeCatalog.Find(value);
        if (!ReferenceEquals(SelectedColorMode, opt) && SelectedColorMode.Mode != value)
            SelectedColorMode = opt;
        ShowClassVisibilityPanel = value == PointCloudColorMode.Classification;
        ApplyRenderSettings();
    }

    partial void OnSelectedColorModeChanged(PointCloudColorModeOption value)
    {
        if (ColorMode != value.Mode)
            ColorMode = value.Mode;
        else
            ApplyRenderSettings();
    }

    partial void OnEnableDisplayThinningChanged(bool value) => ApplyRenderSettings();
    partial void OnDisplayThinningNChanged(int value) => ApplyRenderSettings();
    partial void OnMaxPointsPerFrameChanged(int value) => ApplyRenderSettings();
    partial void OnShowTrajectoryPathChanged(bool value) => ApplyRenderSettings();
    partial void OnShowProcessedChanged(bool value)
    {
        // Podczas joba rodzic sam woła BuildOctreeAndShowAsync — drugi rebuild (194M pkt) dławi UI / IsBusy.
        if (IsBusy) return;
        PushActiveCloudToViewport();
    }
    partial void OnSelectedLioMethodChanged(PipelineMethodOption value) => RefreshMethodHint();
    partial void OnSelectedSlamMethodChanged(PipelineMethodOption value) => RefreshMethodHint();
    partial void OnSelectedClassificationMethodChanged(ClassificationMethodOption value) => RefreshMethodHint();

    private void RefreshMethodHint()
    {
        var lioOpt = SelectedLioMethod ?? PipelineMethodCatalog.DefaultLio;
        var slamOpt = SelectedSlamMethod ?? PipelineMethodCatalog.DefaultSlam;
        string lio = lioOpt.Description ?? "";
        string slam = slamOpt.Description ?? "";
        string cls = SelectedClassificationMethod?.Description ?? "";
        bool best = lioOpt.IsRecommended && slamOpt.IsRecommended;
        bool leica = lioOpt.LioId == LioMethodId.SurveyMls || slamOpt.SlamId == SlamMethodId.SurveyPairwiseStyle;
        string badge = best ? "★ Zestaw zalecany (najlepsza jakość domyślna)."
            : leica ? "◎ Ścieżka Survey MLS (survey) — inna niż ★ Hybrid."
            : $"Aktywne: {lioOpt.ShortLabel} + {slamOpt.ShortLabel}";

        string profileLine = "";
        if (lioOpt.LioId is LioMethodId lioId)
        {
            var p = LioOdometryProfile.For(lioId);
            profileLine =
                $"\nProfil: IMU blend={p.ImuBlend:F2}, damping={p.MotionDamping:F2}, voxel={p.VoxelSize:F2} m, keyframe≈{p.TargetChunkPoints:N0} pkt" +
                (p.ContinuousTimeSplit ? ", CT-split" : "") +
                (p.AdaptiveVoxel ? ", adaptive voxel" : "") +
                (p.PointToPlane ? ", p2plane" : ", p2point");
        }

        string sources =
            "\nŹródła: źródło FOSS (LI0, pose-graph, multi_session, hd_mapper) · LO/LIO benchmark SoftwareX 35 (2026) 102822 — własne profile C#, nie port 1:1.";
        string probeHint = ProbeBestLioMethod
            ? $"\nProbe→apply ON: metryka mean ICP RMSE (good≤{LioMethodAdvisor.GoodRmseMeters:F2} m) na podzbiorze → zwycięzca na pełne skany."
            : "\nProbe→apply OFF — używana wybrana / auto-wykryta metoda (bez oceny kandydatów).";
        string e2eHint = RunEndToEndMacro
            ? "\nMakro E2E ON: po trajektorii → georef(GCP) → zapis .prj" + (MacroIncludeClassification ? " → klasyfikacja." : ".")
            : "";
        string head = badge + "\n" + lio + "\n" + slam + profileLine + probeHint + e2eHint + sources;
        MethodHint = string.IsNullOrWhiteSpace(cls) ? head : head + "\n\nKlasyfikacja: " + cls;
        LioSlamToolbarCaption =
            $"{lioOpt.ShortLabel} + {slamOpt.ShortLabel} · katalog {PipelineMethodCatalog.LioMethods.Count}/{PipelineMethodCatalog.SlamMethods.Count}" +
            (best ? " · ★" : leica ? " · ◎" : "") +
            (ProbeBestLioMethod ? " · probe" : "") +
            (RunEndToEndMacro ? " · E2E" : "");
    }

    private void ApplyRenderSettings()
    {
        var engine = GetEngine?.Invoke();
        if (engine is null) return;
        engine.ColorMode = ColorMode;
        engine.EnableDisplayThinning = EnableDisplayThinning;
        engine.DisplayThinningN = Math.Max(1, DisplayThinningN);
        engine.MaxPointsPerFrame = Math.Clamp(MaxPointsPerFrame, 50_000, 2_000_000);
        engine.ShowTrajectory = ShowTrajectoryPath;
        if (ColorMode == PointCloudColorMode.Classification)
        {
            var hidden = new HashSet<byte>();
            foreach (var item in ClassVisibilityItems)
            {
                if (!item.IsVisible) hidden.Add(item.Code);
            }
            engine.HiddenClassificationCodes = hidden.Count == 0 ? null : hidden;
        }
        else
            engine.HiddenClassificationCodes = null;
        ApplyScanVisibility();
        engine.MarkCameraDirty();
        RequestViewportRefresh?.Invoke();
    }

    [RelayCommand]
    private void ShowAllClassificationClasses()
    {
        foreach (var item in ClassVisibilityItems) item.IsVisible = true;
        ApplyRenderSettings();
    }

    [RelayCommand]
    private void HideAllClassificationClasses()
    {
        foreach (var item in ClassVisibilityItems) item.IsVisible = false;
        ApplyRenderSettings();
    }

    [RelayCommand]
    private void ShowOnlyBuildingsAndCarsClasses()
    {
        foreach (var item in ClassVisibilityItems)
            item.IsVisible = item.Code is AsprsClassification.Building or AsprsClassification.Vehicle;
        if (ColorMode != PointCloudColorMode.Classification)
            ColorMode = PointCloudColorMode.Classification;
        else
            ApplyRenderSettings();
    }

    /// <summary>Wywołanie z checkboxów widoczności klas.</summary>
    public void OnClassVisibilityToggled() => ApplyRenderSettings();

    private void SetTrajectory(IReadOnlyList<TrajectoryPose>? poses)
    {
        _lastTrajectory = poses is { Count: > 0 } ? poses.ToList() : [];
        TrajectoryPoseCount = _lastTrajectory.Count;
        var engine = GetEngine?.Invoke();
        engine?.SetTrajectory(_lastTrajectory.Count > 0 ? _lastTrajectory : null);
        RequestViewportRefresh?.Invoke();
    }

    private void RefreshProjectScanSummary()
    {
        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath))
        {
            ProjectScanSummary = "Projekt: brak .prj — otwórz projekt, aby zapisać chmurę wynikową.";
            return;
        }
        try
        {
            ProjectScanCloudEntry? latest = ProjectArchiveStore.TryGetLatestScanCloud(_projectPath);
            int n = ProjectArchiveStore.ReadScanIndex(_projectPath).Clouds.Count;
            ProjectScanSummary = latest is null
                ? $"Projekt: {Path.GetFileName(_projectPath)} · brak zapisanych chmur (0)"
                : $"Projekt: {Path.GetFileName(_projectPath)} · chmur: {n} · ostatnia: {latest.Name} ({latest.PointCount:N0} pkt, {latest.SavedAtUtc:yyyy-MM-dd HH:mm} UTC)";
        }
        catch (Exception ex)
        {
            ProjectScanSummary = "Projekt: błąd odczytu indeksu skanowania — " + ex.Message;
        }
    }

    private DateTime _jobStartedUtc = DateTime.UtcNow;

    private void BeginJob(CancellationTokenSource ctsSlotOwner, out CancellationToken ct)
    {
        ct = ctsSlotOwner.Token;
        IsBusy = true;
        CanCancelWork = true;
        JobProgress = 0;
        JobProgressText = "0%";
        _jobStartedUtc = DateTime.UtcNow;
        OnPropertyChanged(nameof(JobBusyLabel));
    }

    partial void OnJobProgressChanged(double value) => OnPropertyChanged(nameof(JobBusyLabel));

    private void EndJob()
    {
        IsBusy = false;
        CanCancelWork = false;
        JobProgress = 0;
        JobProgressText = "";
        OnPropertyChanged(nameof(JobBusyLabel));
    }

    /// <summary>Etykieta paska joba — przy 100% nie mówimy „w toku”, gdy octree już gotowe.</summary>
    public string JobBusyLabel =>
        JobProgress >= 0.999 ? "Job kończy…" : "Job w toku…";

    private Progress<PointCloudJobProgress> CreateJobProgress(bool logMessages = true) =>
        new(p =>
        {
            double frac = p.ClampedFraction;
            // Log-only mostek (fraction=0, stage=log) — nie cofaj paska.
            if (string.Equals(p.Stage, "log", StringComparison.OrdinalIgnoreCase) && frac <= 0)
            {
                if (logMessages && !string.IsNullOrWhiteSpace(p.Message))
                    AppendLog(p.Message);
                StatusText = p.Message;
                return;
            }
            JobProgress = frac;
            double elapsed = (DateTime.UtcNow - _jobStartedUtc).TotalSeconds;
            double? eta = frac is > 0.02 and < 0.999
                ? JobEtaManual.Blend(p.EtaSeconds, elapsed, frac)
                : p.EtaSeconds;
            var labeled = PointCloudJobProgress.Of(p.Message, frac, p.Stage, eta);
            JobProgressText = labeled.ProgressWithEtaLabel;
            StatusText = string.IsNullOrWhiteSpace(p.Stage)
                ? $"{p.Message} ({labeled.ProgressWithEtaLabel})"
                : $"[{p.Stage}] {p.Message} ({labeled.ProgressWithEtaLabel})";
            if (logMessages && !string.IsNullOrWhiteSpace(p.Message))
                AppendLog($"{labeled.ProgressWithEtaLabel} · {p.Message}");
        });

    [RelayCommand]
    private async Task LoadDemoAsync()
    {
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            PointCloudProgress.Report(CreateJobProgress(false), "Generowanie syntetycznej chmury MLS (1.2M pkt)…", 0.05, "demo");
            var cloud = await Task.Run(() => PointCloudBuffer.CreateSynthetic(1_200_000, kind: ScannerKind.Mls), ct)
                .ConfigureAwait(true);
            ct.ThrowIfCancellationRequested();
            await SetRawCloudAsync(cloud, ct).ConfigureAwait(true);
            AppendLog($"Demo: {cloud.Count:N0} punktów (syntetyczny MLS) · {PointCloudCompute.BackendName}.");
            StatusText = "Demo 1.2M gotowe do podglądu.";
            JobProgress = 1;
            JobProgressText = "100%";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Demo anulowane.";
        }
        finally
        {
            EndJob();
        }
    }

    public async Task ImportFilesAsync(string[] paths)
    {
        if (paths.Length == 0 || IsBusy) return;

        // continuousScanning: zapamiętaj folder + pokaż surowe LAZ (BEZ LIO).
        // Przetwórz / Składaj raw uruchamiają assemble dopiero na żądanie.
        string? pendingContinuousFolder = null;
        if (PointCloudIo.TryGetContinuousScanFolder(paths, out string continuousFolder))
        {
            pendingContinuousFolder = continuousFolder;
            LastAssembleFolder = continuousFolder;
            _lastAssembleFromSessionPoses = false;
            CanReassembleLast = Directory.Exists(continuousFolder);
            AssembleSummary = "";
            PipelineSummary = "";
            SetTrajectory(Array.Empty<TrajectoryPose>());
            AppendLog(
                $"Wykryto continuousScanning ({Path.GetFileName(continuousFolder)}): " +
                $"{paths.Count(p => p.EndsWith(".laz", StringComparison.OrdinalIgnoreCase))} LAZ + " +
                $"{paths.Count(p => Path.GetFileName(p).StartsWith("imu", StringComparison.OrdinalIgnoreCase))} IMU CSV — " +
                "import surowych lidar (bez przetwarzania). Przetwórz / Składaj = LIO.");
            StatusText = "ContinuousScanning: import surowych LAZ (Przetwórz = składanie)…";
            RefreshManualAlignFrames();
        }
        else
        {
            // Zwykły import — nie trzymaj starego folderu continuous (Przetwórz ≠ Składaj).
            LastAssembleFolder = "";
            CanReassembleLast = false;
            _lastAssembleFromSessionPoses = false;
            ManualAlignFrames.Clear();
            SelectedManualFrameA = null;
            SelectedManualFrameB = null;
        }

        string[] cloudPaths = paths
            .Where(p => !PointCloudIo.IsPointCloudSidecar(p))
            .ToArray();
        int skipped = paths.Length - cloudPaths.Length;
        if (skipped > 0 && pendingContinuousFolder is null)
            AppendLog($"Pominięto {skipped} sidecar(ów) IMU/GNSS (nie są chmurą XYZ) — użyj „Składaj raw” dla continuousScanning.");
        if (cloudPaths.Length == 0)
        {
            StatusText = "Brak plików chmury po odfiltrowaniu IMU/GNSS. Wybierz lidar*.laz albo folder „Składaj raw”.";
            return;
        }

        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        BeginJob(_loadCts, out var ct);
        ResetScanList();
        try
        {
            PointCloudBuffer? merged = null;
            PointCloudBuffer? assembledRef = null;
            for (int fi = 0; fi < cloudPaths.Length; fi++)
            {
                var path = cloudPaths[fi];
                StatusText = $"Wczytywanie {Path.GetFileName(path)}…";
                var loadProgress = PointCloudProgress.AdaptLoad(new Progress<PointCloudJobProgress>(p =>
                {
                    double fileBase = fi / (double)cloudPaths.Length;
                    double fileSpan = 1.0 / cloudPaths.Length;
                    JobProgress = fileBase + p.ClampedFraction * fileSpan * 0.85;
                    JobProgressText = $"{JobProgress * 100:0}%";
                    StatusText = p.Message;
                }));

                PointCloudBuffer cloud;
                string ext = Path.GetExtension(path).ToLowerInvariant();
                long peeked = 0;
                if (ext is ".laz" or ".las")
                {
                    try { peeked = PointCloudLazIo.PeekPointCount(path); }
                    catch { peeked = 0; }
                }
                if (peeked > 0 && CloudRamBudget.CloudExceedsRam(peeked))
                {
                    AppendLog("Import RAM: " + CloudRamBudget.Describe(peeked, assemble: false) +
                              " — przed otwarciem zapisuję tymczasowe LAZ.");
                    var split = await Task.Run(() => CloudLazSpill.SplitForOpen(path, peeked, ct), ct)
                        .ConfigureAwait(true);
                    cloud = split.Preview;
                    AppendLog($"Import: pełna chmura w {split.TileCount} tymczasowych LAZ ({split.TileDir}); podgląd {cloud.Count:N0} pkt.");
                }
                else
                {
                    cloud = await PointCloudIo.LoadAsync(path, loadProgress, ct, onChunk: partial =>
                    {
                        // progressive: pokaż częściową chmurę bez pełnego oktree (szybki podgląd)
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (merged is null)
                                PreviewWithoutOctree(partial);
                        });
                    }).ConfigureAwait(true);
                }

                cloud.ScannerKind = SelectedScannerKind == ScannerKind.Auto
                    ? PointCloudProcessingPipeline.DetectKind(cloud)
                    : SelectedScannerKind;

                bool assembled = assembledRef is null
                    || pendingContinuousFolder is not null
                    || ScanCloudFitter.SharesProjectedFrame(cloud, assembledRef);
                RegisterLoadedScan(cloud, path, assembled);
                if (assembled)
                    assembledRef = assembledRef is null ? cloud : MergeClouds(assembledRef, cloud);
                AppendLog($"Import TLS: {Path.GetFileName(path)} → stanowisko {_loadedScans[^1].Item.StationId} ({(assembled ? "złożony" : "niezłożony")}).");

                if (merged is null)
                    merged = cloud;
                else
                    merged = MergeClouds(merged, cloud);

                AppendLog($"Import: {Path.GetFileName(path)} → {cloud.Count:N0} pkt ({cloud.ScannerKind}).");
            }

            if (merged is not null)
            {
                RememberImportedScans(cloudPaths);
                await SetRawCloudAsync(merged, ct).ConfigureAwait(true);
                if (pendingContinuousFolder is not null)
                {
                    ShowProcessed = false;
                    StatusText =
                        $"Import continuousScanning: {merged.Count:N0} pkt surowych — kliknij Przetwórz lub Składaj.";
                    AppendLog(StatusText);
                }
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "Wczytywanie anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd importu: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task ProcessAsync()
    {
        if (_rawCloud is null)
        {
            StatusText = "Najpierw zaimportuj chmurę.";
            return;
        }

        if (IsBusy) return;
        bool fromAssemble = !string.IsNullOrWhiteSpace(AssembleSummary) && _lastTrajectory.Count >= 3;
        bool pendingContinuous =
            !fromAssemble
            && !string.IsNullOrWhiteSpace(LastAssembleFolder)
            && Directory.Exists(LastAssembleFolder);

        // Import continuousScanning zostawił surowe LAZ — Przetwórz = pierwsze składanie LIO.
        if (pendingContinuous)
        {
            AppendLog(
                "Przetwórz: continuousScanning (surowy import) → składanie LIO z lidar+IMU" +
                (ProbeBestLioMethod ? " (Probe→best)." : "."));
            StatusText = "Przetwórz → Składanie continuousScanning…";
            await AssembleContinuousFolderAsync(LastAssembleFolder, _lastAssembleFromSessionPoses)
                .ConfigureAwait(true);
            return;
        }

        // Po Składaj chmura jest już w układzie world. ProbeMlsCloud/RunMls bez IMU na takiej
        // chmurze kończy ≥1/3 ICP Inf → RefineRejected → FAIL→Składaj dla Hybrid/survey/LI0
        // i Probe→best (ten sam assemble). Prawdziwa zmiana metody = składanie z lidar+IMU.
        if (fromAssemble
            && !string.IsNullOrWhiteSpace(LastAssembleFolder)
            && Directory.Exists(LastAssembleFolder))
        {
            AppendLog(
                "Przetwórz po Składaj: pomijam refine na chmurze world → Ponów składanie z lidar+IMU" +
                (ProbeBestLioMethod
                    ? " (Probe→best na klatkach continuous, nie na world MLS)."
                    : " (wybrany LIO/SLAM)."));
            StatusText = "Przetwórz → Ponów składanie…";
            await AssembleContinuousFolderAsync(LastAssembleFolder, _lastAssembleFromSessionPoses)
                .ConfigureAwait(true);
            return;
        }

        if (fromAssemble)
        {
            AppendLog(
                "Przetwórz po Składaj: brak folderu continuousScanning do Ponów — " +
                "zostawiam wynik Składaj (bez MLS world-refine → FAIL).");
            PipelineSummary = AssembleSummary + " · Przetwórz=Składaj (brak folderu)";
            StatusText = PipelineSummary;
            ShowProcessed = true;
            return;
        }

        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            var kind = SelectedScannerKind;
            var progress = CreateJobProgress();

            // Auto-detect skanera jeśli nadal generic / Auto
            if (ReferenceEquals(SelectedScannerDevice, ScannerDeviceCatalog.GenericAuto)
                || SelectedScannerKind == ScannerKind.Auto)
            {
                var hit = await ScannerDeviceDetector
                    .DetectAsync(_rawCloud.SourcePath, _rawCloud, ct).ConfigureAwait(true);
                if (hit is not null)
                    ApplyDetection(hit, _rawCloud.SourcePath);
                kind = SelectedScannerKind;
            }

            if (ProbeBestLioMethod && kind is ScannerKind.Mls or ScannerKind.Auto)
            {
                var rec = CurrentRecommendation();
                IReadOnlyList<GpsTrackSample>? gpsProbe =
                    _gpsTrack.Count >= 3 ? _gpsTrack : null;
                AppendLog("Probe→apply: ocena metod na podzbiorze, potem pełna chmura zwycięzcą.");
                var probe = await Task.Run(() =>
                        LioMethodAdvisor.ProbeMlsCloud(_rawCloud, rec, progress: progress, ct: ct, gpsTrack: gpsProbe),
                    ct).ConfigureAwait(true);
                ProbeSummary = probe.Summary;
                foreach (var t in probe.Trials)
                    AppendLog($"  probe {t.Pair.Label}: RMSE={(double.IsInfinity(t.ScoreRmse) ? "FAIL" : t.ScoreRmse.ToString("F4"))} · {t.Summary}");
                AppendLog(probe.Summary);
                ApplyMethodPair(probe.Winner);
            }

            var lio = SelectedLioMethod.LioId ?? LioMethodId.GeoAppHybrid;
            var slam = SelectedSlamMethod.SlamId ?? SlamMethodId.PoseGraphBatch;
            IReadOnlyList<GpsTrackSample>? gpsForSlam =
                slam == SlamMethodId.PoseGraphGnssAware && _gpsTrack.Count >= 3 ? _gpsTrack : null;
            if (gpsForSlam is not null)
                AppendLog($"PG+GNSS: przekażę ślad GPS ({gpsForSlam.Count} próbek) do SLAM.");
            var result = await PointCloudProcessingPipeline
                .ProcessAsync(_rawCloud, kind, lio, slam, SelectedTlsMode,
                    _tlsTargets.Count >= 3 ? _tlsTargets : null, progress, ct, gpsForSlam)
                .ConfigureAwait(true);

            _processedCloud = result.AlignedCloud;
            SetTrajectory(result.Trajectory);
            PipelineSummary = result.Summary;
            if (!string.IsNullOrWhiteSpace(result.LioDisplayName) || !string.IsNullOrWhiteSpace(result.SlamDisplayName))
                AppendLog($"Użyto: {result.LioDisplayName} | {result.SlamDisplayName}");
            ShowProcessed = true;
            await BuildOctreeAndShowAsync(result.AlignedCloud, ct).ConfigureAwait(true);
            StatusText = result.Summary;
            foreach (var line in result.LogLines)
                AppendLog(line);

            // zapisz trajektorię obok źródła jeśli możliwe
            try
            {
                string dir = string.IsNullOrWhiteSpace(_rawCloud.SourcePath)
                    ? Path.GetTempPath()
                    : Path.GetDirectoryName(_rawCloud.SourcePath) ?? Path.GetTempPath();
                string trajPath = Path.Combine(dir, $"{result.AlignedCloud.Name}_trajectory.csv");
                await PointCloudIo.SaveTrajectoryCsvAsync(result.Trajectory, trajPath, ct).ConfigureAwait(true);
                ProcessingTempCleanup.Remember(_processingTempPaths, trajPath);
                AppendLog("Trajektoria: " + trajPath);
            }
            catch (Exception ex)
            {
                AppendLog("Nie zapisano trajektorii: " + ex.Message);
            }

        }
        catch (OperationCanceledException)
        {
            StatusText = "Przetwarzanie anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd pipeline: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }

        // Makro E2E po zwolnieniu IsBusy (georef / zapis / klasyfikacja mają własne joby)
        if (RunEndToEndMacro && _processedCloud is not null
            && !string.Equals(StatusText, "Przetwarzanie anulowane.", StringComparison.Ordinal))
        {
            try { await RunEndToEndFollowUpAsync(CancellationToken.None).ConfigureAwait(true); }
            catch (Exception ex) { AppendLog("Makro E2E: " + ex.Message); }
        }
    }

    [RelayCommand]
    private void FitView()
    {
        var engine = GetEngine?.Invoke();
        var cloud = engine?.Cloud;
        if (engine is null || cloud is null) return;
        var fitBounds = cloud.BoundsForFit();
        if (cloud.Bounds.IsAbsurdSurveySpan)
            AppendLog(
                $"Fit: surowy bbox diag={cloud.Bounds.Diagonal:G4} m (outlier/CRS) → robust diag={fitBounds.Diagonal:F1} m.");
        engine.Camera.Fit(fitBounds);
        engine.MarkCameraDirty();
        RequestViewportRefresh?.Invoke();
    }

    /// <summary>
    /// Top-down jak FLAI/MANUAL: tylko Budynek (czerwony) + Pojazd (zielony), bez gruntu/traj.
    /// Gdy chmura to surowy sesja/assemble (klasa 0/1) — najpierw Auto klasa.
    /// </summary>
    [RelayCommand]
    private async Task ShowBuildingsAndCarsTopViewAsync()
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null)
        {
            StatusText = "Najpierw zaimportuj / złóż chmurę.";
            return;
        }

        if (!PointCloudClassifier.HasSemanticClassification(cloud))
        {
            AppendLog(
                "Widok budynki+auta: chmura bez semantyki (jak scan_lio / assemble klasa 0) — uruchamiam Auto klasę…");
            StatusText = "Klasyfikacja przed widokiem budynki+auta…";
            await ClassifyAutoAsync().ConfigureAwait(true);
            cloud = GetActiveCloudForModeling();
            if (cloud is null || !PointCloudClassifier.HasSemanticClassification(cloud))
            {
                StatusText = "Brak klas budynek/pojazd po klasyfikacji — sprawdź metodę (Hybrid★ / Specjaliści).";
                AppendLog(StatusText);
                return;
            }
        }

        ApplyBuildingsAndCarsTopViewDisplay();
    }

    private void ApplyBuildingsAndCarsTopViewDisplay()
    {
        var engine = GetEngine?.Invoke();
        var cloud = engine?.Cloud ?? GetActiveCloudForModeling();
        if (engine is null || cloud is null) return;

        foreach (var item in ClassVisibilityItems)
            item.IsVisible = item.Code is AsprsClassification.Building or AsprsClassification.Vehicle;

        ColorMode = PointCloudColorMode.Classification;
        ShowTrajectoryPath = false;

        var fitBounds = cloud.BoundsForFit();
        engine.Camera.FitTopDown(fitBounds);
        ApplyRenderSettings();
        engine.MarkCameraDirty();
        RequestViewportRefresh?.Invoke();

        var hist = PointCloudClassifier.CountClasses(cloud);
        hist.TryGetValue(AsprsClassification.Building, out int nBud);
        hist.TryGetValue(AsprsClassification.Vehicle, out int nCar);
        StatusText = $"Widok z góry: budynki (czerwone) + pojazdy (zielone) · {nBud:N0} / {nCar:N0} pkt";
        AppendLog(StatusText + " · kolor=Klasyfikacja · traj OFF · grunt ukryty");
    }

    [RelayCommand]
    private void CancelWork()
    {
        if (!CanCancelWork && !IsBusy) return;
        _loadCts?.Cancel();
        _processCts?.Cancel();
        StatusText = "Anulowanie…";
        AppendLog("Anulowanie joba na żądanie użytkownika.");
    }

    [RelayCommand]
    private void RestoreRecommendedMethods()
    {
        SelectedLioMethod = PipelineMethodCatalog.DefaultLio;
        SelectedSlamMethod = PipelineMethodCatalog.DefaultSlam;
        AssemblePreferRawMrpRemesh = true;
        AppendLog("Przywrócono ★ zalecany zestaw: Hybrid LIO + Pose-graph batch · RAW×MRP ON.");
    }

    [RelayCommand]
    private void ApplySurveyPreset()
    {
        SelectedLioMethod = PipelineMethodCatalog.SurveyLio;
        SelectedSlamMethod = PipelineMethodCatalog.SurveySlam;
        AssemblePreferRawMrpRemesh = false;
        AppendLog("Preset Survey MLS: Survey MLS + Survey pairwise refine (≠ ★ Hybrid) · RAW×MRP OFF.");
    }

    [RelayCommand]
    private void ApplyLi0Preset()
    {
        SelectedLioMethod = PipelineMethodCatalog.FindLio(LioMethodId.Li0ContinuousStyle);
        SelectedSlamMethod = PipelineMethodCatalog.FindSlam(SlamMethodId.MultiSessionStyle);
        AssemblePreferRawMrpRemesh = false;
        AppendLog("Preset sesja FOSS: LI0* + Multi-session (źródło FOSS) · RAW×MRP OFF.");
    }

    public async Task ImportGcpFileAsync(string path)
    {
        try
        {
            _gcps = await PointCloudIo.LoadGcpCsvAsync(path).ConfigureAwait(true);
            GcpCount = _gcps.Count;
            StatusText = $"Wczytano {GcpCount} GCP z {Path.GetFileName(path)}.";
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd GCP: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    public async Task ImportTlsTargetsFileAsync(string path)
    {
        try
        {
            _tlsTargets = await PointCloudIo.LoadTlsTargetsCsvAsync(path).ConfigureAwait(true);
            _tlsControls = new();
            if (_tlsTargets.Count == 0)
            {
                _tlsControls = await PointCloudIo.LoadTlsControlListAsync(path).ConfigureAwait(true);
                StatusText = _tlsControls.Count > 0
                    ? $"Wczytano {_tlsControls.Count} punktów kontrolnych tarcz (bez XYZ skanera). Uruchom Wykryj tarcze."
                    : "Plik tarcz nie zawiera pomiarów skanera ani listy kontrolnej.";
            }
            else
            {
                if (SelectedTlsMode == TlsRegistrationMode.IcpMultiView)
                    SelectedTlsMode = TlsRegistrationMode.TargetsThenIcp;
                StatusText = $"Wczytano {_tlsTargets.Count} pomiarów tarcz TLS.";
            }
            TlsTargetCount = _tlsTargets.Count;
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd tarcz TLS: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    [RelayCommand]
    private async Task DetectTlsTargetsAsync()
    {
        var cloud = ShowProcessed && _processedCloud is not null ? _processedCloud : _rawCloud;
        if (cloud is null)
        {
            StatusText = "Najpierw zaimportuj chmurę TLS.";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            var hits = await Task.Run(() => TlsDiskTargetDetector.DetectOnCloud(cloud), ct).ConfigureAwait(true);
            var stations = NdtAndTlsRegistration.SplitStationsByImport(cloud);
            if (stations.Count < 2)
                stations = [cloud];
            if (_tlsControls.Count > 0)
            {
                var guided = new List<TlsDiskTargetDetector.Hit>();
                for (int s = 0; s < stations.Count; s++)
                    guided.AddRange(TlsDiskTargetDetector.DetectNearControls(stations[s], _tlsControls, s));
                if (guided.Count > 0)
                    hits = guided;
            }
            _detectedTlsHits = hits;
            _tlsTargets = hits.Count > 0
                ? TlsDiskTargetDetector.MatchAcrossStations(hits)
                : TlsDiskTargetDetector.DetectStations(stations);
            if (_tlsControls.Count > 0)
                TlsDiskTargetDetector.AttachControls(_tlsTargets, _tlsControls, cloud);
            TlsTargetCount = _tlsTargets.Count;
            DetectedTlsSummary = hits.Count == 0
                ? "Wykrywanie tarcz: 0 dysków."
                : $"Wykrywanie tarcz: {hits.Count} dysków · " + string.Join("; ", hits.Take(6).Select(h => h.Label));
            if (_tlsTargets.Count >= 3 && SelectedTlsMode == TlsRegistrationMode.IcpMultiView)
                SelectedTlsMode = TlsRegistrationMode.TargetsThenIcp;
            StatusText = DetectedTlsSummary;
            AppendLog(DetectedTlsSummary);
            foreach (var h in hits)
                AppendLog("  " + h.Label + $" @ {h.X:F3},{h.Y:F3},{h.Z:F3}");
            if (hits.Count > 0)
                await PreviewDetectedTargetAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Wykrywanie tarcz anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd wykrywania tarcz: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task PreviewDetectedTargetAsync()
    {
        var cloud = ShowProcessed && _processedCloud is not null ? _processedCloud : _rawCloud;
        if (cloud is null || _detectedTlsHits.Count == 0)
        {
            StatusText = "Brak wykrytej tarczy do podglądu.";
            return;
        }
        var hit = _detectedTlsHits[0];
        var crop = TlsDiskTargetDetector.CropAround(cloud, hit.X, hit.Y, hit.Z, Math.Max(0.35, hit.RadiusMeters * 4));
        if (crop.Count < 8)
        {
            StatusText = "Podgląd tarczy: za mało punktów w wycinku.";
            return;
        }
        ShowProcessed = false;
        await BuildOctreeAndShowAsync(crop, CancellationToken.None).ConfigureAwait(true);
        StatusText = $"Podgląd tarczy {hit.Id}: {crop.Count:N0} pkt, r={hit.RadiusMeters:F3} m.";
        AppendLog(StatusText);
    }

    public async Task ImportGpsTrackFileAsync(string path)
    {
        if (IsBusy) return;
        try
        {
            var result = await GpsTrackImporter.ImportAsync(path).ConfigureAwait(true);
            _gpsTrack = result.Samples.ToList();
            GpsTrackCount = _gpsTrack.Count;
            GpsTrackSummary = result.Summary;
            StatusText = result.Summary;
            foreach (var line in result.LogLines)
                AppendLog(line);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd śladu GPS: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    [RelayCommand]
    private async Task AlignGpsAsync()
    {
        if (_gpsTrack.Count < 2)
        {
            StatusText = "Najpierw wczytaj ślad GPS (NMEA / GPX / CSV).";
            return;
        }
        if (_lastTrajectory.Count < 2)
        {
            StatusText = "Brak trajektorii lokalnej — LIO/SLAM, assemble albo Demo GPS.";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            var cloud = ShowProcessed && _processedCloud is not null ? _processedCloud : _rawCloud;
            var opts = new GpsTrajectoryAligner.Options
            {
                Mode = GpsSnapMode
                    ? GpsTrajectoryAligner.AlignMode.SnapGps
                    : GpsTrajectoryAligner.AlignMode.Similarity,
                TimeOffsetSeconds = GpsTimeOffsetSeconds,
                TimeScale = GpsTimeScale <= 0 ? 1.0 : GpsTimeScale,
                AutoTimeOffset = GpsAutoTimeOffset,
                TransformCloud = cloud is { Count: > 0 }
            };
            var progress = CreateJobProgress();
            var result = await GpsTrajectoryAligner
                .AlignAsync(_lastTrajectory, _gpsTrack, opts, cloud, progress, ct)
                .ConfigureAwait(true);
            SetTrajectory(result.AlignedTrajectory);
            GpsTimeOffsetSeconds = result.TimeOffsetSeconds;
            GeorefSummary = result.Summary;
            PipelineSummary = result.Summary;
            if (result.TransformedCloud is not null)
            {
                _processedCloud = result.TransformedCloud;
                ShowProcessed = true;
                await BuildOctreeAndShowAsync(result.TransformedCloud, ct).ConfigureAwait(true);
            }
            foreach (var line in result.LogLines)
                AppendLog(line);
            StatusText = result.Summary;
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
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task DemoGpsAlignAsync()
    {
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            PointCloudProgress.Report(CreateJobProgress(false), "Demo GPS align…", 0.05, "demo");
            var (local, gps, opts, expected) = await Task.Run(
                () => GpsTrajectoryAligner.CreateSyntheticDemo(48, 7.5), ct).ConfigureAwait(true);
            _gpsTrack = gps;
            GpsTrackCount = gps.Count;
            GpsTrackSummary = $"Demo GPS: {gps.Count} próbek, oczekiwany Δt={expected:F1} s";
            SetTrajectory(local);
            GpsAutoTimeOffset = true;
            GpsSnapMode = false;
            var progress = CreateJobProgress();
            var result = await GpsTrajectoryAligner
                .AlignAsync(local, gps, opts, cloud: null, progress, ct)
                .ConfigureAwait(true);
            SetTrajectory(result.AlignedTrajectory);
            GpsTimeOffsetSeconds = result.TimeOffsetSeconds;
            GeorefSummary = result.Summary;
            PipelineSummary = result.Summary;
            foreach (var line in result.LogLines)
                AppendLog(line);
            StatusText = result.Summary + $" (oczekiwany Δt={expected:F1} s)";
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Demo GPS anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd demo GPS: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task ApplyGeorefAsync()
    {
        var cloud = ShowProcessed && _processedCloud is not null ? _processedCloud : _rawCloud;
        if (cloud is null)
        {
            StatusText = "Najpierw zaimportuj / przetwórz chmurę.";
            return;
        }
        if (_gcps.Count < 3)
        {
            StatusText = "Georef wymaga ≥ 3 GCP (Import GCP) albo uruchom Demo georef.";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            var kind = SelectedScannerKind == ScannerKind.Auto
                ? PointCloudProcessingPipeline.DetectKind(cloud)
                : SelectedScannerKind;
            var progress = CreateJobProgress();
            // Znane XYH / GCP: zawsze po składaniu — nie seed odometrii / IMU.
            bool afterAssemble = !string.IsNullOrWhiteSpace(AssembleSummary)
                                 || kind == ScannerKind.Mls;
            if (afterAssemble)
                AppendLog("Georef znane XYH: PO składaniu (nie mieszać z odometrią continuousScanning).");
            var result = afterAssemble
                ? await PointCloudGeoreferencer
                    .ApplyKnownXyHAfterAssembleAsync(cloud, _gcps, kind, progress, ct)
                    .ConfigureAwait(true)
                : await PointCloudGeoreferencer
                    .ApplyAsync(cloud, _gcps, kind, progress: progress, ct: ct)
                    .ConfigureAwait(true);
            _processedCloud = result.GeoreferencedCloud;
            ShowProcessed = true;
            GeorefSummary = result.Summary + " · " + result.QualityNote;
            PipelineSummary = result.Summary;
            SetTrajectory(result.Trajectory);
            await BuildOctreeAndShowAsync(result.GeoreferencedCloud, ct).ConfigureAwait(true);
            foreach (var line in result.LogLines)
                AppendLog(line);
            AppendLog(result.CrsGapNote);
            StatusText = result.Summary;
        }
        catch (OperationCanceledException)
        {
            StatusText = "Georef anulowany.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd georef: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task DemoGeorefAsync()
    {
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            var kind = SelectedScannerKind == ScannerKind.Auto ? ScannerKind.Mls : SelectedScannerKind;
            PointCloudProgress.Report(CreateJobProgress(false), $"Demo georef {kind}…", 0.05, "demo");
            var (local, gcps, _) = await Task.Run(() =>
                PointCloudGeoreferencer.CreateSyntheticGeorefDemo(kind, 35_000), ct).ConfigureAwait(true);
            _rawCloud = local;
            _gcps = gcps;
            GcpCount = gcps.Count;
            SelectedScannerKind = kind;
            AppendLog($"Demo GCP: {GcpCount} punktów kontrolnych ({kind}).");
            var progress = CreateJobProgress();
            var result = await PointCloudGeoreferencer
                .ApplyAsync(local, gcps, kind, progress: progress, ct: ct)
                .ConfigureAwait(true);
            _processedCloud = result.GeoreferencedCloud;
            ShowProcessed = true;
            GeorefSummary = result.Summary + " · " + result.QualityNote;
            PipelineSummary = result.Summary;
            await BuildOctreeAndShowAsync(result.GeoreferencedCloud, ct).ConfigureAwait(true);
            AppendLog(result.CrsGapNote);
            StatusText = result.Summary;
        }
        catch (OperationCanceledException)
        {
            StatusText = "Demo georef anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd demo georef: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task DemoMlsEpochsAsync()
    {
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            PointCloudProgress.Report(CreateJobProgress(false), "Demo MLS epoki A/B…", 0.05, "demo");
            var (a, b) = await Task.Run(() => MlsEpochAligner.CreateSyntheticEpochPair(60_000), ct)
                .ConfigureAwait(true);
            var progress = CreateJobProgress();
            var result = await MlsEpochAligner.AlignAsync(a, b, progress, ct).ConfigureAwait(true);
            _rawCloud = a;
            _processedCloud = result.AlignedMovingCloud;
            ShowProcessed = true;
            SelectedScannerKind = ScannerKind.Mls;
            PipelineSummary = result.Summary;
            GeorefSummary = $"Δ epok ≈ {result.MeanDisplacementMeters:F3} m";
            foreach (var line in result.LogLines)
                AppendLog(line);
            StatusText = result.Summary + " → włączono ręczne doprecyzowanie.";
            await EnterFineTuneAsync(result.ReferenceCloud, result.AlignedMovingCloud, ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Demo epok anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd epok MLS: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task DemoTlsTargetsAsync()
    {
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            PointCloudProgress.Report(CreateJobProgress(false), "Demo TLS tarcze…", 0.05, "demo");
            var (stations, targets) = await Task.Run(TlsTargetAligner.CreateSyntheticTargetDemo, ct)
                .ConfigureAwait(true);
            _tlsTargets = targets;
            TlsTargetCount = targets.Count;
            SelectedScannerKind = ScannerKind.Tls;
            SelectedTlsMode = TlsRegistrationMode.TargetsThenIcp;
            var progress = CreateJobProgress();
            var result = await TlsTargetAligner.AlignAsync(stations, targets, polishWithIcp: true, progress, ct)
                .ConfigureAwait(true);
            // referencja = stacja 0 w układzie kotwicy; ruchoma = reszta (aligned world minus st0 approx)
            _rawCloud = stations[0];
            _processedCloud = result.AlignedCloud;
            ShowProcessed = true;
            PipelineSummary = result.Summary;
            GeorefSummary = result.AbsoluteGeoref?.Summary ?? "";
            SetTrajectory(result.StationPoses);
            foreach (var line in result.LogLines)
                AppendLog(line);
            StatusText = result.Summary + " → ręczne doprecyzowanie (cała chmura vs stacja 0).";
            await EnterFineTuneAsync(stations[0], result.AlignedCloud, ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Demo TLS anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd tarcz TLS: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task StartFineTuneAsync()
    {
        var reference = _rawCloud;
        var moving = _processedCloud ?? _rawCloud;
        if (reference is null || moving is null)
        {
            StatusText = "Brak chmur do doprecyzowania — uruchom auto (epoki/tarcze/pipeline).";
            return;
        }
        IsManualPairSession = false;
        await EnterFineTuneAsync(reference, moving).ConfigureAwait(true);
    }

    partial void OnLastAssembleFolderChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && Directory.Exists(value))
            RefreshManualAlignFrames();
    }

    [RelayCommand]
    private void RefreshManualAlignFrames()
    {
        ManualAlignFrames.Clear();
        if (string.IsNullOrWhiteSpace(LastAssembleFolder) || !Directory.Exists(LastAssembleFolder))
        {
            SelectedManualFrameA = null;
            SelectedManualFrameB = null;
            return;
        }
        var frames = ManualPairAligner.ListFrames(LastAssembleFolder);
        foreach (var f in frames)
            ManualAlignFrames.Add(f);
        if (frames.Count >= 1)
            SelectedManualFrameA ??= frames[0];
        if (frames.Count >= 2)
            SelectedManualFrameB ??= frames[Math.Min(1, frames.Count - 1)];
        AppendLog($"Manual A/B: {frames.Count} pozycji lidar w {Path.GetFileName(LastAssembleFolder)}.");
    }

    [RelayCommand]
    private async Task PreviewManualPairAsync()
    {
        if (SelectedManualFrameA is null || SelectedManualFrameB is null)
        {
            StatusText = "Wybierz dwie pozycje A i B (Składanie → Manual A/B).";
            return;
        }
        if (SelectedManualFrameA.Ordinal == SelectedManualFrameB.Ordinal)
        {
            StatusText = "A i B muszą być różnymi klatkami.";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            StatusText = $"Podgląd A/B: {SelectedManualFrameA.DisplayName} ↔ {SelectedManualFrameB.DisplayName}…";
            int every = Math.Max(1, AssembleEveryNth);
            var cloudA = await Task.Run(
                () => ManualPairAligner.LoadFramePreview(SelectedManualFrameA.FilePath, every, 30_000), ct)
                .ConfigureAwait(true);
            var cloudB = await Task.Run(
                () => ManualPairAligner.LoadFramePreview(SelectedManualFrameB.FilePath, every, 30_000), ct)
                .ConfigureAwait(true);
            _lastManualSnapRmse = null;
            IsManualPairSession = true;
            await EnterFineTuneAsync(cloudA, cloudB, ct).ConfigureAwait(true);
            if (ManualAlignPlanar)
            {
                _fineTune.Pitch = 0;
                _fineTune.Roll = 0;
                FineTuneSummary = _fineTune.Summary + " [4DOF]";
            }
            StatusText =
                $"Manual A/B: dopasuj B→A (LMB obrót, Shift/MMB przesuw)" +
                (ManualAlignPlanar ? " · 4-DOF" : " · 6-DOF") +
                ", potem Snap ICP / Zapisz T_AB.";
            AppendLog(
                $"Podgląd manual: A={SelectedManualFrameA.DisplayName} ({cloudA.Count:N0}) · " +
                $"B={SelectedManualFrameB.DisplayName} ({cloudB.Count:N0}).");
        }
        catch (OperationCanceledException)
        {
            StatusText = "Podgląd A/B anulowany.";
            IsManualPairSession = false;
        }
        catch (Exception ex)
        {
            StatusText = "Podgląd A/B: " + ex.Message;
            IsManualPairSession = false;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task SnapManualPairIcpAsync()
    {
        if (!IsManualPairSession || _fineTuneReference is null || _fineTuneMoving is null)
        {
            StatusText = "Najpierw Podgląd A/B.";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            StatusText = "Snap ICP A←B (seed = ręczne)…";
            var refCloud = _fineTuneReference;
            var movCloud = _fineTuneMoving;
            var ft = _fineTune;
            bool planar = ManualAlignPlanar;
            var (t, rmse) = await Task.Run(
                () => ManualPairAligner.SnapIcp(refCloud, movCloud, ft, planar), ct)
                .ConfigureAwait(true);
            _lastManualSnapRmse = double.IsFinite(rmse) ? rmse : null;
            var b = movCloud.Bounds;
            double px = b.IsValid ? b.CenterX : 0;
            double py = b.IsValid ? b.CenterY : 0;
            double pz = b.IsValid ? b.CenterZ : 0;
            _fineTune.FromRigid(t.Tx, t.Ty, t.Tz, t.Yaw, planar ? 0 : t.Pitch, planar ? 0 : t.Roll, px, py, pz);
            FineTuneSummary = _fineTune.Summary +
                (double.IsFinite(rmse) ? $" · snap ICP RMSE={rmse:F3} m" : " · snap ICP FAIL");
            GetEngine?.Invoke()?.NotifyFineTuneChanged();
            RequestViewportRefresh?.Invoke();
            StatusText = FineTuneSummary;
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Snap ICP anulowany.";
        }
        catch (Exception ex)
        {
            StatusText = "Snap ICP: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private void SaveManualPair()
    {
        if (SelectedManualFrameA is null || SelectedManualFrameB is null)
        {
            StatusText = "Wybierz A i B.";
            return;
        }
        if (!IsManualPairSession && _fineTune.IsIdentity)
        {
            StatusText = "Najpierw Podgląd A/B i dopasuj (lub Snap ICP).";
            return;
        }
        if (ManualAlignPlanar)
        {
            _fineTune.Pitch = 0;
            _fineTune.Roll = 0;
        }
        var constraint = ManualPairAligner.FromFineTune(
            SelectedManualFrameA.Ordinal,
            SelectedManualFrameB.Ordinal,
            SelectedManualFrameA.NameIndex,
            SelectedManualFrameB.NameIndex,
            _fineTune,
            ManualAlignPlanar,
            hardEdge: true,
            snapRmse: _lastManualSnapRmse);
        // Zamień istniejącą więź dla tej samej pary (kolejność A/B lub odwrotna).
        _manualPairConstraints.RemoveAll(c =>
            (c.FrameOrdinalA == constraint.FrameOrdinalA && c.FrameOrdinalB == constraint.FrameOrdinalB) ||
            (c.FrameOrdinalA == constraint.FrameOrdinalB && c.FrameOrdinalB == constraint.FrameOrdinalA));
        _manualPairConstraints.Add(constraint);
        UpdateManualPairSummary();
        AppendLog("Zapisano T_AB: " + constraint.Summary);
        StatusText = "T_AB zapisane — Składaj użyje hard edge. " + ManualPairSummary;
        ExitFineTuneSession();
        IsManualPairSession = false;
    }

    [RelayCommand]
    private void ClearManualPairs()
    {
        _manualPairConstraints.Clear();
        _lastManualSnapRmse = null;
        UpdateManualPairSummary();
        AppendLog("Wyczyszczono ręczne więzy A↔B.");
        StatusText = ManualPairSummary;
    }

    /// <summary>AI: wykryj kontakty / near-miss na trajektorii → ustaw parę A/B (user: auto-align lub ręcznie).</summary>
    [RelayCommand]
    private void DetectTrajContacts()
    {
        if (_lastTrajectory.Count < 20)
        {
            StatusText = "AI kontakty: najpierw Składaj (trajektoria ≥20 poz).";
            return;
        }
        EnsureManualAlignFrames();
        var contacts = TrajContactDetector.Detect(
            _lastTrajectory,
            contactRadiusMeters: 5.0,
            nearMissRadiusMeters: 14.0,
            minIndexGap: 15,
            maxPairs: 32);
        if (contacts.Count == 0)
        {
            ManualPairSummary = "AI kontakty: brak crossing/near-miss";
            StatusText = ManualPairSummary;
            AppendLog(ManualPairSummary);
            return;
        }
        var top = contacts[0];
        SelectManualFramesByOrdinal(top.IndexA, top.IndexB);
        ManualPairSummary =
            $"AI: {contacts.Count} par — wybrano {top.Label}. Snap ICP / Zapisz T_AB albo „AI wszystko”.";
        AppendLog("AI traj-contacts: " + string.Join("; ", contacts.Take(8).Select(c => c.Label)));
        StatusText = ManualPairSummary;
    }

    /// <summary>AI end-to-end: wykryj kontakty → Snap ICP każdej pary → hard edges → Ponów Składaj.</summary>
    [RelayCommand]
    private async Task AiAutoAlignAllAsync()
    {
        if (string.IsNullOrWhiteSpace(LastAssembleFolder) || !Directory.Exists(LastAssembleFolder))
        {
            StatusText = "AI wszystko: brak folderu continuous (Składaj raw / sesja).";
            return;
        }
        if (_lastTrajectory.Count < 20 && !_lastAssembleFromSessionPoses)
        {
            StatusText = "AI wszystko: najpierw jedno Składaj (trajektoria).";
            return;
        }

        IsBusy = true;
        try
        {
            EnsureManualAlignFrames();
            var traj = _lastTrajectory.Count >= 20
                ? _lastTrajectory
                : null;
            List<TrajContactDetector.Contact> contacts;
            if (traj is not null)
            {
                contacts = TrajContactDetector.Detect(traj, 5.0, 14.0, 15, 20);
            }
            else
            {
                // sesja / brak traj w VM — pary z MRP
                if (!ContinuousScanAssembler.TryResolveSessionPoseBundle(
                        LastAssembleFolder, out string posesPath, out _))
                {
                    StatusText = "AI wszystko: brak traj i brak session_poses.mrp.";
                    return;
                }
                var poses = ContinuousScanAssembler.LoadPosesReg(posesPath);
                contacts = TrajContactDetector.DetectFromPoses(
                    poses.Select(p => p.T).ToList(), 5.0, 14.0, 15, 20);
            }

            if (contacts.Count == 0)
            {
                StatusText = "AI wszystko: brak kontaktów — odpalam Ponów bez nowych T_AB.";
                await ReassembleLastAsync().ConfigureAwait(true);
                return;
            }

            int saved = 0;
            foreach (var c in contacts)
            {
                SelectManualFramesByOrdinal(c.IndexA, c.IndexB);
                if (SelectedManualFrameA is null || SelectedManualFrameB is null) continue;
                StatusText = $"AI wszystko: Snap {c.Label}…";
                JobProgressText = c.Label;
                var every = Math.Max(20, AssembleEveryNth);
                var cloudA = await Task.Run(
                    () => ManualPairAligner.LoadFramePreview(SelectedManualFrameA.FilePath, every, 30_000))
                    .ConfigureAwait(true);
                var cloudB = await Task.Run(
                    () => ManualPairAligner.LoadFramePreview(SelectedManualFrameB.FilePath, every, 30_000))
                    .ConfigureAwait(true);
                var (snapT, snapRmse) = await Task.Run(
                    () => ManualPairAligner.SnapIcp(cloudA, cloudB, new ManualFineTuneTransform(), ManualAlignPlanar))
                    .ConfigureAwait(true);
                if (!double.IsFinite(snapRmse) || snapRmse > 0.85) continue;
                var constraint = ManualPairAligner.FromRigid(
                    SelectedManualFrameA.Ordinal,
                    SelectedManualFrameB.Ordinal,
                    SelectedManualFrameA.NameIndex,
                    SelectedManualFrameB.NameIndex,
                    snapT,
                    planarMotion: ManualAlignPlanar,
                    hardEdge: true,
                    snapRmse: snapRmse);
                _manualPairConstraints.RemoveAll(x =>
                    (x.FrameOrdinalA == constraint.FrameOrdinalA && x.FrameOrdinalB == constraint.FrameOrdinalB) ||
                    (x.FrameOrdinalA == constraint.FrameOrdinalB && x.FrameOrdinalB == constraint.FrameOrdinalA));
                _manualPairConstraints.Add(constraint);
                saved++;
                AppendLog($"AI auto T_AB: {constraint.Summary} RMSE={snapRmse:F3}");
            }
            UpdateManualPairSummary();
            StatusText = $"AI wszystko: {saved}/{contacts.Count} T_AB — Ponów Składaj…";
            await ReassembleLastAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = "AI wszystko: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void EnsureManualAlignFrames()
    {
        if (ManualAlignFrames.Count > 0) return;
        if (string.IsNullOrWhiteSpace(LastAssembleFolder)) return;
        var frames = ManualPairAligner.ListFrames(LastAssembleFolder);
        ManualAlignFrames.Clear();
        foreach (var f in frames) ManualAlignFrames.Add(f);
    }

    private void SelectManualFramesByOrdinal(int ordinalA, int ordinalB)
    {
        EnsureManualAlignFrames();
        SelectedManualFrameA = ManualAlignFrames.FirstOrDefault(f => f.Ordinal == ordinalA)
            ?? ManualAlignFrames.ElementAtOrDefault(ordinalA);
        SelectedManualFrameB = ManualAlignFrames.FirstOrDefault(f => f.Ordinal == ordinalB)
            ?? ManualAlignFrames.ElementAtOrDefault(ordinalB);
    }

    private void UpdateManualPairSummary()
    {
        ManualPairSummary = _manualPairConstraints.Count == 0
            ? "Brak ręcznych więzów A↔B"
            : string.Join(" · ", _manualPairConstraints.Select(c => c.Label + (c.HardEdge ? " hard" : "")));
    }

    private async Task EnterFineTuneAsync(
        PointCloudBuffer reference, PointCloudBuffer moving, CancellationToken ct = default)
    {
        _fineTuneReference = reference;
        _fineTuneMoving = moving;
        _fineTune.ResetTranslationRotation();
        var b = moving.Bounds;
        if (b.IsValid)
        {
            _fineTune.PivotX = b.CenterX;
            _fineTune.PivotY = b.CenterY;
            _fineTune.PivotZ = b.CenterZ;
        }

        StatusText = "Budowa oktree (referencja + ruchoma)…";
        JobProgress = Math.Max(JobProgress, 0.9);
        JobProgressText = $"{JobProgress * 100:0}%";
        var refOctree = new PointCloudOctree(reference);
        await refOctree.BuildAsync(ct).ConfigureAwait(true);
        var movOctree = new PointCloudOctree(moving);
        await movOctree.BuildAsync(ct).ConfigureAwait(true);
        _octree = refOctree;
        _fineTuneMovingOctree = movOctree;

        var engine = GetEngine?.Invoke();
        if (engine is not null)
        {
            engine.SetCloud(reference, refOctree);
            engine.SetFineTuneOverlay(moving, movOctree, _fineTune);
            ApplyRenderSettings();
        }

        IsFineTuneMode = true;
        FineTuneSummary = _fineTune.Summary;
        SetViewportInteraction?.Invoke(ViewportInteractionMode.FineTune, _fineTune);
        RequestViewportRefresh?.Invoke();
        CloudStats =
            $"Fine-tune · ref={reference.Count:N0} (cyjan) · mov={moving.Count:N0} (pomarańcz)";
        AppendLog("Tryb ręcznego doprecyzowania: LMB obrót, Shift/MMB przesuw, Alt+LMB kamera.");
        StatusText = "Doprecyzuj myszką nakładanie skanów, potem „Zastosuj”.";
    }

    [RelayCommand]
    private void ExitFineTuneNavigate()
    {
        if (!IsFineTuneMode) return;
        SetViewportInteraction?.Invoke(ViewportInteractionMode.Navigate, _fineTune);
        AppendLog("Kamera: nawigacja (Alt wyłączony — użyj przycisku Fine-tune aby wrócić do edycji).");
        StatusText = "Nawigacja kamery. Wróć do Fine-tune, by dalej ruszać chmurą.";
    }

    [RelayCommand]
    private void ResumeFineTuneEdit()
    {
        if (_fineTuneReference is null || _fineTuneMoving is null) return;
        IsFineTuneMode = true;
        SetViewportInteraction?.Invoke(ViewportInteractionMode.FineTune, _fineTune);
        StatusText = "Fine-tune: LMB obrót · Shift/MMB przesuw · Alt+LMB kamera.";
    }

    [RelayCommand]
    private void ResetFineTune()
    {
        _fineTune.ResetTranslationRotation();
        FineTuneSummary = _fineTune.Summary;
        GetEngine?.Invoke()?.NotifyFineTuneChanged();
        RequestViewportRefresh?.Invoke();
        AppendLog("Zresetowano ręczną poprawkę.");
    }

    [RelayCommand]
    private async Task ApplyFineTuneAsync()
    {
        if (_fineTuneMoving is null || _fineTuneReference is null)
        {
            StatusText = "Brak sesji fine-tune.";
            return;
        }

        // Sesja Manual A/B: „Zastosuj” = zapisz T_AB (nie merge chmur epok).
        if (IsManualPairSession)
        {
            SaveManualPair();
            return;
        }

        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            var progress = CreateJobProgress(false);
            PointCloudProgress.Report(progress, "Aplikowanie ręcznej poprawki (CPU Parallel)…", 0.1, "fine-tune");
            var ft = _fineTune;
            var baked = await Task.Run(() => PointCloudCompute.TransformParallel(_fineTuneMoving, (x, y, z) =>
            {
                ft.Apply(x, y, z, out double ox, out double oy, out double oz);
                return (ox, oy, oz);
            }, progress, ct), ct).ConfigureAwait(true);
            baked.Name = _fineTuneMoving.Name + "_manual";
            baked.ScannerKind = _fineTuneMoving.ScannerKind;
            var movingScan = _loadedScans.FirstOrDefault(s => ReferenceEquals(s.Cloud, _fineTuneMoving));
            if (movingScan is not null)
            {
                baked.FillStation(movingScan.Item.StationId);
                movingScan.Cloud = baked;
                movingScan.Item.IsAssembled = true;
            }

            var merged = new PointCloudBuffer
            {
                Name = "fine_tune_merged",
                ScannerKind = baked.ScannerKind
            };
            AppendCloudStatic(merged, _fineTuneReference);
            AppendCloudStatic(merged, baked);
            merged.Trim();
            merged.RecalculateBounds();

            _processedCloud = baked;
            ShowProcessed = true;
            PipelineSummary = (PipelineSummary + " · " + ft.Summary).Trim(' ', '·');
            FineTuneSummary = ft.Summary + " → zastosowano";
            AppendLog("Zastosowano ręczną poprawkę: " + ft.Summary);

            ExitFineTuneSession();
            await BuildOctreeAndShowAsync(merged, ct).ConfigureAwait(true);
            StatusText = "Ręczna poprawka włączona do wyniku.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Fine-tune anulowany.";
        }
        finally
        {
            EndJob();
        }
    }

    public void OnFineTuneManipulated()
    {
        FineTuneSummary = _fineTune.Summary;
    }

    private void ExitFineTuneSession()
    {
        IsFineTuneMode = false;
        IsManualPairSession = false;
        GetEngine?.Invoke()?.ClearFineTuneOverlay();
        SetViewportInteraction?.Invoke(ViewportInteractionMode.Navigate, null);
        _fineTuneReference = null;
        _fineTuneMoving = null;
        _fineTuneMovingOctree = null;
    }

    [RelayCommand]
    private async Task ClassifyAutoAsync()
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null)
        {
            StatusText = "Najpierw zaimportuj chmurę.";
            return;
        }
        if (IsBusy) return;
        bool sharp = PublicationQaReports.CloudLooksSharp(cloud, 0.45);
        AppendLog(VehicleAlsUasQa.ClassificationOrderNote(sharp));
        if (!sharp)
        {
            StatusText = "Klasyfikacja wstrzymana: najpierw ostra chmura.";
            return;
        }
        var methodId = SelectedClassificationMethod?.Id ?? ClassificationMethodId.GeoAppHybrid;
        if (methodId == ClassificationMethodId.TrainedModel && _userModel is null)
        {
            StatusText = "Brak modelu — wczytaj lub wytrenuj.";
            return;
        }
        if (methodId == ClassificationMethodId.SpecialistEnsemble
            && (_specialistPack is null || _specialistPack.Count == 0))
        {
            StatusText = "Brak pakietu specjalistów — wczytaj Specjaliści (urban F1≥90%).";
            return;
        }
        if (methodId == ClassificationMethodId.TreesOnly
            && (_specialistPack is null || _specialistPack.Count == 0)
            && (_userModel is null
                || (!_userModel.IsSpecialist
                    && !_userModel.PerClassF1.ContainsKey(AsprsClassification.HighVegetation.ToString()))
                || (_userModel.IsSpecialist
                    && _userModel.SpecialistPositiveClass != AsprsClassification.HighVegetation)))
        {
            // Auto-pick local GT model if present; Classify also falls back to bundled trees specialist.
            try
            {
                string treesId = "trees-only-v1";
                if (File.Exists(UserClassificationModelLibrary.PathForId(treesId)))
                {
                    _userModel = await UserClassificationModelLibrary.LoadAsync(treesId).ConfigureAwait(true);
                    await RefreshUserModelLibraryAsync().ConfigureAwait(true);
                    SelectUserModelById(UserClassificationModelLibrary.SanitizeId(treesId));
                    AppendLog("Tylko drzewa: wczytano trees-only-v1 z biblioteki użytkownika.");
                }
            }
            catch (Exception ex)
            {
                AppendLog("Tylko drzewa: nie udało się wczytać trees-only-v1 — " + ex.Message);
            }
        }
        if (methodId == ClassificationMethodId.VehiclesOnly
            && (_specialistPack is null || _specialistPack.Count == 0)
            && (_userModel is null
                || (_userModel.IsSpecialist
                    && _userModel.SpecialistPositiveClass != AsprsClassification.Vehicle)))
        {
            try
            {
                foreach (var id in new[] { "vehicles-only-v1", "politechnika-car-v2", "politechnika-car-overnight" })
                {
                    if (!File.Exists(UserClassificationModelLibrary.PathForId(id))) continue;
                    _userModel = await UserClassificationModelLibrary.LoadAsync(id).ConfigureAwait(true);
                    await RefreshUserModelLibraryAsync().ConfigureAwait(true);
                    SelectUserModelById(UserClassificationModelLibrary.SanitizeId(id));
                    AppendLog($"Tylko pojazdy: wczytano {id} z biblioteki użytkownika.");
                    break;
                }
            }
            catch (Exception ex)
            {
                AppendLog("Tylko pojazdy: nie udało się wczytać modelu — " + ex.Message);
            }
        }
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            var jobProgress = CreateJobProgress();
            var textProgress = new Progress<string>(msg => { StatusText = msg; AppendLog(msg); });
            var model = _userModel;
            var specialists = _specialistPack;
            var result = await Task.Run(() =>
                PointCloudClassifier.Classify(
                    cloud, methodId, model,
                    progress: textProgress,
                    ct: ct,
                    specialists: specialists,
                    jobProgress: jobProgress),
                ct).ConfigureAwait(true);
            string urbanHint = methodId switch
            {
                ClassificationMethodId.GeoAppHybrid or ClassificationMethodId.EigenGeometric
                    => " · urban: grunt/chodnik/pojazd/płot/słup/pieszy/roślinność/drzewa/budynek",
                ClassificationMethodId.SpecialistEnsemble
                    => " · one-class F1≥90%: grunt/pojazd/niska roślinność/drzewa/budynek/chodnik/płot",
                ClassificationMethodId.TreesOnly
                    => " · tylko ASPRS 5 (Tree); reszta Unclassified",
                ClassificationMethodId.VehiclesOnly
                    => " · tylko ASPRS 19 (Pojazd); reszta Unclassified",
                ClassificationMethodId.FencesOnly
                    => " · tylko ASPRS 13 (Płot); reszta Unclassified",
                ClassificationMethodId.PolesOnly
                    => " · tylko klasa 65 (Słup); reszta Unclassified",
                ClassificationMethodId.PeopleOnly
                    => " · tylko klasa 66 (Pieszy); reszta Unclassified",
                _ => ""
            };
            ClassificationSummary = result.Summary + urbanHint;
            ColorMode = PointCloudColorMode.Classification;
            ApplyRenderSettings();
            RequestViewportRefresh?.Invoke();
            StatusText = ClassificationSummary;
            JobProgress = 1;
            JobProgressText = "100%";
        }
        catch (OperationCanceledException) { StatusText = "Klasyfikacja anulowana."; }
        catch (Exception ex)
        {
            StatusText = "Błąd klasyfikacji: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private void PaintClassAtCloudCenter()
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null) return;
        double cx = (cloud.Bounds.MinX + cloud.Bounds.MaxX) * 0.5;
        double cy = (cloud.Bounds.MinY + cloud.Bounds.MaxY) * 0.5;
        double cz = (cloud.Bounds.MinZ + cloud.Bounds.MaxZ) * 0.5;
        int n = PointCloudClassifier.PaintCylinder(
            cloud, cx, cy, cz, PaintRadiusMeters, PaintHalfHeightMeters, SelectedPaintClass.Code);
        ClassificationSummary = $"Ręcznie: {AsprsClassification.NameFor(SelectedPaintClass.Code)} → {n:N0} pkt (cylinder r={PaintRadiusMeters:F1} m).";
        ColorMode = PointCloudColorMode.Classification;
        ApplyRenderSettings();
        RequestViewportRefresh?.Invoke();
        AppendLog(ClassificationSummary);
        StatusText = ClassificationSummary;
    }

    [RelayCommand]
    private void PaintLowHagAsGround()
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null) return;
        int n = PointCloudClassifier.PaintHeightAboveGround(cloud, -0.2, 0.4, SelectedPaintClass.Code);
        ClassificationSummary = $"Ręcznie HAG: {AsprsClassification.NameFor(SelectedPaintClass.Code)} → {n:N0} pkt.";
        ColorMode = PointCloudColorMode.Classification;
        ApplyRenderSettings();
        RequestViewportRefresh?.Invoke();
        AppendLog(ClassificationSummary);
        StatusText = ClassificationSummary;
    }

    private ClassificationTrainOptions BuildTrainOptions(string? nameOverride = null) => new()
    {
        ModelName = string.IsNullOrWhiteSpace(nameOverride) ? TrainModelName : nameOverride!,
        TreeCount = Math.Clamp(TrainTreeCount, 8, 256),
        MaxSamples = Math.Clamp(TrainMaxSamples, 500, 500_000),
        Seed = TrainSeed,
        ValidationHoldout = Math.Clamp(TrainHoldoutPercent, 0, 50) / 100.0,
        UseGeometricFeatures = TrainUseGeometricFeatures,
        StratifyByClass = TrainStratifyByClass,
        SkipUnlabeled = TrainSkipUnlabeled,
        MaxDepth = Math.Clamp(TrainMaxDepth, 1, 16),
        KeepCreatedAsBackground = null, // auto: CAR 0 vs 19
        // Trees-only: binary Tree vs rest → Unclassified (do treningu na ręcznym GT lokalnym / self-hosted)
        BinaryPositiveClass = TrainTreesOnly ? AsprsClassification.HighVegetation : null,
        BinaryRestClass = AsprsClassification.Unclassified
    };

    [RelayCommand]
    private async Task TrainModelFromActiveCloudAsync()
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null)
        {
            StatusText = "Brak aktywnej chmury — zaimportuj oznaczony LAZ lub wybierz źródło „Plik”.";
            return;
        }
        if (!cloud.HasClassification)
        {
            StatusText = "Aktywna chmura nie ma etykiet — najpierw Auto klasa / malowanie, albo wskaż oznaczony LAZ.";
            return;
        }
        await TrainModelCoreAsync(cloud, TrainModelName).ConfigureAwait(true);
    }

    public async Task TrainModelFromFileAsync(string labeledLazPath)
    {
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            var progress = CreateJobProgress();
            PointCloudProgress.Report(progress, "Wczytywanie chmury treningowej…", 0.05, "train");
            string name = string.IsNullOrWhiteSpace(TrainModelName) || TrainModelName == "user-model"
                ? Path.GetFileNameWithoutExtension(labeledLazPath)
                : TrainModelName;
            TrainModelName = name;
            var labeled = await PointCloudIo.LoadAsync(
                    labeledLazPath,
                    progress: PointCloudProgress.AdaptLoad(progress),
                    ct: ct,
                    everyNth: 10,
                    maxPoints: 250_000)
                .ConfigureAwait(true);
            await TrainModelCoreAsync(labeled, name, alreadyInJob: true, ct: ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Trening anulowany.";
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd treningu: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    private async Task TrainModelCoreAsync(
        PointCloudBuffer labeled,
        string modelName,
        bool alreadyInJob = false,
        CancellationToken ct = default)
    {
        if (!alreadyInJob)
        {
            if (IsBusy) return;
            _processCts?.Cancel();
            _processCts = new CancellationTokenSource();
            BeginJob(_processCts, out ct);
        }
        try
        {
            var opts = BuildTrainOptions(modelName);
            var progress = CreateJobProgress();
            var train = await Task.Run(
                    () => ClassificationModelTrainer.TrainFromLabeledCloud(labeled, opts, progress, ct), ct)
                .ConfigureAwait(true);
            _userModel = train.Model;
            _activeOssBridge = null;
            ModelSummary = train.Summary;
            SelectedClassificationMethod = ClassificationMethodCatalog.Find(ClassificationMethodId.TrainedModel);
            string libPath = await UserClassificationModelLibrary.SaveAsync(train.Model, train.Model.Name, ct)
                .ConfigureAwait(true);
            AppendLog("Zapisano w bibliotece: " + libPath);
            await RefreshUserModelLibraryAsync().ConfigureAwait(true);
            SelectUserModelById(UserClassificationModelLibrary.SanitizeId(train.Model.Name));
            StatusText = train.Summary;
            JobProgress = 1;
            JobProgressText = "100%";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Trening anulowany.";
            AppendLog(StatusText);
            if (alreadyInJob) throw;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd treningu: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            if (!alreadyInJob)
                EndJob();
        }
    }

    public async Task LoadModelFileAsync(string path)
    {
        try
        {
            var imported = await UserClassificationModelLibrary.ImportAsync(path, alsoSaveToLibrary: true)
                .ConfigureAwait(true);
            _userModel = imported.Model;
            _activeOssBridge = null;
            ModelSummary =
                $"Model „{_userModel.Name}”: drzewa={_userModel.Trees.Count}, depth≤{(_userModel.MaxDepth > 0 ? _userModel.MaxDepth : 1)}, feat={_userModel.FeatureCount}, " +
                $"acc≈{_userModel.TrainAccuracy:P1}" +
                (_userModel.ValidationAccuracy > 0 ? $", val≈{_userModel.ValidationAccuracy:P1}" : "");
            SelectedClassificationMethod = ClassificationMethodCatalog.Find(ClassificationMethodId.TrainedModel);
            await RefreshUserModelLibraryAsync().ConfigureAwait(true);
            SelectUserModelById(UserClassificationModelLibrary.SanitizeId(_userModel.Name));
            StatusText = ModelSummary;
            AppendLog(ModelSummary + " ← " + imported.LibraryPath);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd modelu: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    public async Task ExportUserModelAsync(string destinationPath)
    {
        if (_userModel is null)
        {
            StatusText = "Brak aktywnego modelu do eksportu.";
            return;
        }
        try
        {
            string path = await UserClassificationModelLibrary.ExportAsync(_userModel, destinationPath).ConfigureAwait(true);
            StatusText = "Wyeksportowano model: " + path;
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd eksportu modelu: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    [RelayCommand]
    private async Task RefreshUserModelLibraryAsync()
    {
        try
        {
            var entries = await UserClassificationModelLibrary.ListAsync().ConfigureAwait(true);
            string? keepId = SelectedUserModel?.Id;
            UserClassificationModels.Clear();
            UserClassificationModelItem? keep = null;
            foreach (var e in entries)
            {
                var item = new UserClassificationModelItem { Entry = e };
                UserClassificationModels.Add(item);
                if (keepId is not null && e.Id == keepId)
                    keep = item;
            }
            SelectedUserModel = keep ?? UserClassificationModels.FirstOrDefault();
            UserModelLibrarySummary =
                $"Biblioteka użytkownika: {UserClassificationModels.Count} modeli " +
                $"({UserClassificationModelLibrary.LibraryDirectory})";
        }
        catch (Exception ex)
        {
            UserModelLibrarySummary = "Błąd biblioteki: " + ex.Message;
            AppendLog(UserModelLibrarySummary);
        }
    }

    [RelayCommand]
    private async Task UseSelectedUserModelAsync()
    {
        var item = SelectedUserModel;
        if (item is null)
        {
            StatusText = "Wybierz model z biblioteki użytkownika.";
            return;
        }
        try
        {
            _userModel = await UserClassificationModelLibrary.LoadAsync(item.Id).ConfigureAwait(true);
            _activeOssBridge = null;
            TrainModelName = _userModel.Name;
            ModelSummary =
                $"Model „{_userModel.Name}”: drzewa={_userModel.Trees.Count}, depth≤{(_userModel.MaxDepth > 0 ? _userModel.MaxDepth : 1)}, feat={_userModel.FeatureCount}, " +
                $"acc≈{_userModel.TrainAccuracy:P1}" +
                (_userModel.ValidationAccuracy > 0 ? $", val≈{_userModel.ValidationAccuracy:P1}" : "");
            SelectedClassificationMethod = ClassificationMethodCatalog.Find(ClassificationMethodId.TrainedModel);
            StatusText = ModelSummary;
            AppendLog(ModelSummary);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd wczytania modelu: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    [RelayCommand]
    private async Task InferWithUserModelAsync()
    {
        if (_userModel is null)
        {
            if (SelectedUserModel is not null)
                await UseSelectedUserModelAsync().ConfigureAwait(true);
            if (_userModel is null)
            {
                StatusText = "Brak modelu — wytrenuj lub wczytaj.";
                return;
            }
        }
        SelectedClassificationMethod = ClassificationMethodCatalog.Find(ClassificationMethodId.TrainedModel);
        await ClassifyAutoAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task LoadSpecialistPackAsync()
    {
        IsBusy = true;
        try
        {
            StatusText = "Wczytywanie specjalistów one-class…";
            string dir = SpecialistClassification.ResolveBundledPackDir();
            var pack = await Task.Run(() => SpecialistClassification.LoadPackAsync(dir)).ConfigureAwait(true);
            _specialistPack = pack;
            SpecialistPackSummary =
                $"Specjaliści×{pack.Count}: " +
                string.Join(", ", pack.Select(m =>
                    $"{AsprsClassification.NameFor(m.SpecialistPositiveClass ?? 0)} thr={m.DecisionThreshold:F2}"));
            SelectedClassificationMethod = ClassificationMethodCatalog.Find(ClassificationMethodId.SpecialistEnsemble);
            StatusText = SpecialistPackSummary + " · " + dir;
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            SpecialistPackSummary = "Specjaliści: błąd wczytania";
            StatusText = "Specjaliści: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ClassifyWithSpecialistsAsync()
    {
        if (_specialistPack is null || _specialistPack.Count == 0)
            await LoadSpecialistPackAsync().ConfigureAwait(true);
        if (_specialistPack is null || _specialistPack.Count == 0)
            return;
        SelectedClassificationMethod = ClassificationMethodCatalog.Find(ClassificationMethodId.SpecialistEnsemble);
        await ClassifyAutoAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SaveActiveUserModelToLibraryAsync()
    {
        if (_userModel is null)
        {
            StatusText = "Brak aktywnego modelu do zapisu.";
            return;
        }
        try
        {
            if (!string.IsNullOrWhiteSpace(TrainModelName))
                _userModel.Name = TrainModelName.Trim();
            string path = await UserClassificationModelLibrary.SaveAsync(_userModel, _userModel.Name).ConfigureAwait(true);
            await RefreshUserModelLibraryAsync().ConfigureAwait(true);
            SelectUserModelById(UserClassificationModelLibrary.SanitizeId(_userModel.Name));
            StatusText = "Zapisano w bibliotece: " + path;
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd zapisu: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    [RelayCommand]
    private async Task DeleteSelectedUserModelAsync()
    {
        var item = SelectedUserModel;
        if (item is null) return;
        try
        {
            UserClassificationModelLibrary.Delete(item.Id);
            await RefreshUserModelLibraryAsync().ConfigureAwait(true);
            StatusText = "Usunięto model z biblioteki: " + item.Id;
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd usuwania: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    private void SelectUserModelById(string id)
    {
        SelectedUserModel = UserClassificationModels.FirstOrDefault(m => m.Id == id)
                            ?? UserClassificationModels.FirstOrDefault();
    }

    [RelayCommand]
    private Task RefreshRemoteModelCatalogAsync() => LoadRemoteModelCatalogCoreAsync(preferRemote: true);

    private async Task LoadRemoteModelCatalogCoreAsync(bool preferRemote)
    {
        try
        {
            StatusText = preferRemote ? "Pobieranie katalogu modeli…" : "Ładowanie katalogu modeli…";
            var result = await RemoteClassificationModelService.LoadCatalogAsync(preferRemote: preferRemote)
                .ConfigureAwait(true);
            RemoteClassificationModels.Clear();
            RemoteClassificationModelItem? keep = null;
            foreach (var info in result.Models)
            {
                var item = new RemoteClassificationModelItem { Info = info };
                item.RefreshStatus(RemoteClassificationModelService.IsCached(info.Id));
                RemoteClassificationModels.Add(item);
                if (SelectedRemoteModel?.Info.Id == info.Id)
                    keep = item;
            }
            SelectedRemoteModel = keep ?? RemoteClassificationModels.FirstOrDefault();
            string warn = result.Warnings.Count > 0 ? " | " + string.Join("; ", result.Warnings) : "";
            RemoteModelCatalogSummary =
                $"Katalog v{result.CatalogVersion ?? "?"} ({result.Source}): {RemoteClassificationModels.Count} modeli" + warn;
            AppendLog(RemoteModelCatalogSummary);
            if (!string.IsNullOrWhiteSpace(result.Notes))
                AppendLog(result.Notes);
            StatusText = RemoteModelCatalogSummary;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd katalogu modeli: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    [RelayCommand]
    private async Task DownloadSelectedRemoteModelAsync()
    {
        var item = SelectedRemoteModel;
        if (item is null)
        {
            StatusText = "Wybierz model z listy.";
            return;
        }
        if (item.IsDownloading) return;
        item.IsDownloading = true;
        item.StatusText = "Pobieranie…";
        try
        {
            // Prefer lokalny bundled (checkout / output) — działa offline i przed merge na main.
            if (await RemoteClassificationModelService.TrySeedFromBundledAsync(item.Info.Id).ConfigureAwait(true))
            {
                item.RefreshStatus(true);
                StatusText = $"Skopiowano „{item.Info.Name}” z bundled → cache lokalny.";
                AppendLog(StatusText);
                return;
            }
            var progress = new Progress<double>(p =>
            {
                item.DownloadProgress = p;
                item.StatusText = $"Pobieranie {p:P0}";
            });
            var status = new Progress<string>(msg =>
            {
                StatusText = msg;
                AppendLog(msg);
            });
            await RemoteClassificationModelService.DownloadAsync(item.Info, progress, status).ConfigureAwait(true);
            item.RefreshStatus(true);
            StatusText = $"Pobrano „{item.Info.Name}” → cache lokalny.";
        }
        catch (Exception ex)
        {
            item.RefreshStatus(RemoteClassificationModelService.IsCached(item.Info.Id));
            StatusText = "Błąd pobierania modelu: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            item.IsDownloading = false;
        }
    }

    [RelayCommand]
    private async Task UseSelectedRemoteModelAsync()
    {
        var item = SelectedRemoteModel;
        if (item is null)
        {
            StatusText = "Wybierz model z listy.";
            return;
        }
        try
        {
            if (!RemoteClassificationModelService.IsCached(item.Info.Id))
            {
                if (!await RemoteClassificationModelService.TrySeedFromBundledAsync(item.Info.Id).ConfigureAwait(true))
                    await DownloadSelectedRemoteModelAsync().ConfigureAwait(true);
                item.RefreshStatus(RemoteClassificationModelService.IsCached(item.Info.Id));
            }
            if (!RemoteClassificationModelService.IsCached(item.Info.Id))
            {
                StatusText = "Model nie jest w cache — pobierz najpierw.";
                return;
            }

            if (item.Info.NeedsExternalBridge)
            {
                _activeOssBridge = await RemoteClassificationModelService.LoadBridgeAsync(item.Info).ConfigureAwait(true);
                _userModel = null;
                ModelSummary =
                    $"OSS bridge „{item.Info.Name}” ({item.Info.Id}): hub={item.Info.Hub}, " +
                    $"adapter={item.Info.Adapter}, {item.Info.License}. " +
                    $"Wagi={(_activeOssBridge.WeightsPresent ? "OK" : "brak")}, " +
                    $"sidecar={(_activeOssBridge.SidecarPresent ? "OK" : "brak")}.";
                SelectedClassificationMethod = ClassificationMethodCatalog.Find(ClassificationMethodId.GeoAppHybrid);
                AppendLog(_activeOssBridge.AdapterNote);
            }
            else
            {
                _activeOssBridge = null;
                _userModel = await RemoteClassificationModelService.LoadCachedAsync(item.Info.Id).ConfigureAwait(true);
                ModelSummary =
                    $"Open weights „{_userModel.Name}” ({item.Info.Id}): drzewa={_userModel.Trees.Count}, " +
                    $"acc≈{_userModel.TrainAccuracy:P1}, {item.Info.License}";
                SelectedClassificationMethod = ClassificationMethodCatalog.Find(ClassificationMethodId.TrainedModel);
            }
            StatusText = ModelSummary;
            AppendLog(ModelSummary);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd użycia modelu: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    [RelayCommand]
    private async Task DownloadAndClassifyWithRemoteModelAsync()
    {
        await UseSelectedRemoteModelAsync().ConfigureAwait(true);
        var item = SelectedRemoteModel;
        if (item is null) return;

        if (item.Info.NeedsExternalBridge)
        {
            if (_activeOssBridge is null) return;
            var cloud = GetActiveCloudForModeling();
            if (cloud is null)
            {
                StatusText = "Najpierw zaimportuj chmurę.";
                return;
            }
            if (IsBusy) return;
            IsBusy = true;
            try
            {
                var progress = new Progress<string>(msg => { StatusText = msg; AppendLog(msg); });
                var bridge = _activeOssBridge;
                var infer = await Task.Run(() =>
                    OssClassificationBridge.Infer(cloud, bridge, progress), _processCts?.Token ?? default)
                    .ConfigureAwait(true);
                ClassificationSummary = infer.BridgeSummary;
                ColorMode = PointCloudColorMode.Classification;
                ApplyRenderSettings();
                RequestViewportRefresh?.Invoke();
                StatusText = infer.BridgeSummary;
                AppendLog(infer.BridgeSummary);
            }
            catch (Exception ex)
            {
                StatusText = "Błąd bridge inference: " + ex.Message;
                AppendLog(StatusText);
            }
            finally
            {
                IsBusy = false;
            }
            return;
        }

        if (_userModel is null) return;
        await ClassifyAutoAsync().ConfigureAwait(true);
    }

    public async Task AssembleContinuousFolderAsync(string folder, bool fromSessionPoses = false)
    {
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            var progress = CreateJobProgress();
            // Probe / legacy string reporters → ten sam pasek (ETA z wall-clock gdy brak manuala).
            var textProgress = new Progress<string>(msg =>
            {
                if (string.IsNullOrWhiteSpace(msg)) return;
                AppendLog(msg);
                StatusText = msg;
                if (JobProgress is > 0.02 and < 0.90)
                {
                    double elapsed = (DateTime.UtcNow - _jobStartedUtc).TotalSeconds;
                    double? eta = JobEtaManual.Blend(null, elapsed, JobProgress);
                    JobProgressText = PointCloudJobProgress.Of(msg, JobProgress, "probe", eta).ProgressWithEtaLabel;
                }
            });

            await DetectScannerFromPathAsync(folder).ConfigureAwait(true);

            AppendLog(fromSessionPoses
                ? "Składaj: explicit compose sesji (scan_lio × session_poses.mrp) — referencja, nie cel jakości."
                : AssemblePreferRawMrpRemesh
                    ? "Składaj RAW: lidar*.laz → gdy session_poses.mrp: remesh×MRP (1:1 MRP dense-CT×1.25 + mid-fuse + radial-collapse); inaczej wybrany LIO/SLAM. Bez auto scan_lio compose."
                    : "Składaj RAW: PreferRawMrpRemesh=OFF → zawsze wybrany LIO/SLAM (MRP ignorowany dla odometrii).");

            bool preferRemesh = AssemblePreferRawMrpRemesh && !fromSessionPoses;
            if (ProbeBestLioMethod && !fromSessionPoses)
            {
                var rec = CurrentRecommendation();
                IReadOnlyList<GpsTrackSample>? gpsProbe =
                    _gpsTrack.Count >= 3 ? _gpsTrack : null;
                // MaxFrames=0 (wszystkie) → probe cap 16; wcześniej Min(16,0)=0 → Clamp throws.
                int probeCap = AssembleMaxFrames <= 0 ? 16 : Math.Min(16, AssembleMaxFrames);
                int probeN = Math.Clamp(ProbeFrameCount, 3, Math.Max(3, probeCap));
                AppendLog($"Probe→apply continuous: {probeN} klatek na metodę, zwycięzca → pełne MaxFrames={AssembleMaxFrames}.");
                var probe = await LioMethodAdvisor.ProbeContinuousAsync(
                    folder, rec, probeN, AssembleEveryNth, textProgress, ct, gpsProbe).ConfigureAwait(true);
                ProbeSummary = probe.Summary;
                foreach (var t in probe.Trials)
                    AppendLog($"  probe {t.Pair.Label}: RMSE={(double.IsInfinity(t.ScoreRmse) ? "FAIL" : t.ScoreRmse.ToString("F4"))}");
                AppendLog(probe.Summary);
                ApplyMethodPair(probe.Winner);
                // Probe wybiera LIO — nie nadpisuj zwycięzcy remeshem MRP.
                preferRemesh = false;
                AppendLog("Probe→best: PreferRawMrpRemesh wyłączony na ten run (zwycięzca LIO/SLAM).");
            }

            // Domyślnie bramka ON @ 20° — powyżej tego ICP zwykle gubi trajektorię.
            if (AssembleImuAngleGateEnabled && AssembleImuMaxAngleDeg <= 0)
                AssembleImuMaxAngleDeg = 20;

            var slamId = SelectedSlamMethod.SlamId ?? SlamMethodId.PoseGraphBatch;
            var lioId = SelectedLioMethod.LioId ?? LioMethodId.GeoAppHybrid;
            double imuAngle = AssembleImuAngleGateEnabled
                ? Math.Clamp(AssembleImuMaxAngleDeg, 1, 90)
                : 0;
            var opts = new ContinuousScanAssembler.AssembleOptions
            {
                // 0 = wszystkie pliki (pełna trasa jak sesja). Stary cap 200 ucinał 0193 ~1198 m → L≈300–600.
                MaxFrames = AssembleMaxFrames <= 0 ? 0 : Math.Clamp(AssembleMaxFrames, 2, 10_000),
                EveryNthPoint = Math.Max(1, AssembleEveryNth),
                MaxPointsPerFrame = 35_000,
                Lio = lioId,
                Slam = slamId,
                UseImuPrior = true,
                AssembleFromSessionPoses = fromSessionPoses,
                PreferRawMrpRemesh = preferRemesh,
                ImuMaxCorrectionAngleDeg = imuAngle,
                ClosedLoop = AssembleClosedLoop,
                GpsTrack = slamId == SlamMethodId.PoseGraphGnssAware && _gpsTrack.Count >= 3
                    ? _gpsTrack
                    : null,
                ManualPairConstraints = _manualPairConstraints.Count > 0
                    ? _manualPairConstraints.ToList()
                    : null
            };
            AppendLog(
                $"LIO/SLAM: {PipelineMethodCatalog.FindLio(lioId).ShortLabel}+" +
                $"{PipelineMethodCatalog.FindSlam(slamId).ShortLabel} · PreferRawMrpRemesh={(preferRemesh ? "ON" : "OFF")}");
            if (opts.GpsTrack is not null)
            {
                AppendLog($"Continuous + PG+GNSS: ślad GPS {opts.GpsTrack.Count} próbek " +
                          "(soft-pull — to NIE znane XYH osnowy; XYH → Georef po Składaj).");
            }
            if (imuAngle > 0)
                AppendLog($"IMU angle gate: odrzut ICP gdy |kąt| > {imuAngle:0}° względem seeda IMU.");
            AppendLog(
                $"ClosedLoop={AssembleClosedLoop} — {AssembleClosedLoopOption?.Label ?? AssembleClosedLoop.ToString()} " +
                "(★ ICP first↔last + pin; znane XYH = Georef po składaniu).");
            if (_manualPairConstraints.Count > 0)
            {
                AppendLog($"Manual pair: {_manualPairConstraints.Count} więz(ów) A↔B → hard edge Składaj.");
                foreach (var c in _manualPairConstraints)
                    AppendLog("  · " + c.Summary);
            }
            var result = await ContinuousScanAssembler.AssembleAsync(folder, opts, progress, ct).ConfigureAwait(true);
            LastAssembleFolder = folder;
            RefreshManualAlignFrames();
            _lastAssembleFromSessionPoses = fromSessionPoses;
            CanReassembleLast = Directory.Exists(folder);
            _processedCloud = result.Cloud;
            _rawCloud = result.Cloud;
            SetTrajectory(result.Trajectory);
            AssembleSummary = result.Summary;
            PipelineSummary = result.Summary;
            ShowProcessed = true;
            await BuildOctreeAndShowAsync(result.Cloud, ct).ConfigureAwait(true);
            if (result.Cloud.Bounds.IsAbsurdSurveySpan)
                AppendLog($"UWAGA: bbox diag={result.Cloud.Bounds.Diagonal:G4} m — Fit użyje robust bounds.");
            try
            {
                StatusText = "Zapis trajektorii / podglądu XYZ…";
                string outDir = Path.Combine(folder, "geoapp_assemble");
                Directory.CreateDirectory(outDir);
                string trajPath = Path.Combine(outDir, "trajectory_geoapp.csv");
                await PointCloudIo.SaveTrajectoryCsvAsync(result.Trajectory, trajPath, ct).ConfigureAwait(true);
                string xyzPath = Path.Combine(outDir, "assembled_preview.xyz");
                await Task.Run(() =>
                {
                    using var w = new StreamWriter(xyzPath);
                    int step = Math.Max(1, result.Cloud.Count / 200_000);
                    for (int i = 0; i < result.Cloud.Count; i += step)
                        w.WriteLine($"{result.Cloud.OriginX + result.Cloud.X[i]:G} {result.Cloud.OriginY + result.Cloud.Y[i]:G} {result.Cloud.OriginZ + result.Cloud.Z[i]:G}");
                }, ct).ConfigureAwait(true);
                ProcessingTempCleanup.Remember(_processingTempPaths, outDir);
                AppendLog("Wynik: " + outDir);
            }
            catch (Exception ex)
            {
                AppendLog("Zapis wyniku: " + ex.Message);
            }
            StatusText = result.Summary;
            JobProgress = 1;
            JobProgressText = "100%";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Składanie anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd składania: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }

        if (RunEndToEndMacro && _processedCloud is not null
            && !string.Equals(StatusText, "Składanie anulowane.", StringComparison.Ordinal))
        {
            try { await RunEndToEndFollowUpAsync(CancellationToken.None).ConfigureAwait(true); }
            catch (Exception ex) { AppendLog("Makro E2E: " + ex.Message); }
        }
    }

    /// <summary>Ponów składanie ostatniego folderu (po zmianie kąta IMU / MaxFrames) — bez pickera.</summary>
    [RelayCommand(CanExecute = nameof(CanReassembleLast))]
    public async Task ReassembleLastAsync()
    {
        if (string.IsNullOrWhiteSpace(LastAssembleFolder) || !Directory.Exists(LastAssembleFolder))
        {
            StatusText = "Brak ostatniego folderu continuousScanning — użyj „Składaj raw”.";
            CanReassembleLast = false;
            return;
        }
        AppendLog($"Ponowne składanie: {LastAssembleFolder} (IMU gate {(AssembleImuAngleGateEnabled ? $"{AssembleImuMaxAngleDeg:0}°" : "off")}).");
        await AssembleContinuousFolderAsync(LastAssembleFolder, _lastAssembleFromSessionPoses).ConfigureAwait(true);
    }

    partial void OnCanReassembleLastChanged(bool value) => ReassembleLastCommand.NotifyCanExecuteChanged();

    public async Task ExportClassifiedLazAsync(string path)
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null) return;
        try
        {
            await PointCloudLazIo.SaveLazAsync(cloud, path, compress: true).ConfigureAwait(true);
            StatusText = "Zapisano LAZ: " + path;
            AppendLog(StatusText);
            // Po trwałym eksporcie LAZ — posprzątaj podgląd/trajektorie tymczasowe (jeśli były).
            int n = ProcessingTempCleanup.TryDeleteAll(_processingTempPaths, AppendLog);
            if (n > 0)
                AppendLog($"Po eksporcie LAZ usunięto {n} artefakt(ów) tymczasowych przetwarzania.");
        }
        catch (Exception ex)
        {
            StatusText = "Błąd zapisu LAZ: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    private static void AppendCloudStatic(PointCloudBuffer dest, PointCloudBuffer src)
    {
        if (!dest.HasOrigin && src.HasOrigin)
            dest.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        for (int i = 0; i < src.Count; i++)
            dest.AddWorldPoint(src.OriginX + src.X[i], src.OriginY + src.Y[i], src.OriginZ + src.Z[i],
                src.Intensity[i], src.R[i], src.G[i], src.B[i], src.HasTime ? src.Time![i] : null,
                src.HasClassification ? src.Classification[i] : null,
                src.HasStation ? src.Station![i] : null,
                src.HasEpoch ? src.Epoch![i] : null,
                src.HasReturnNumber ? src.ReturnNumber![i] : null,
                src.HasScanAngle ? src.ScanAngle![i] : null);
    }

    private async Task SetRawCloudAsync(PointCloudBuffer cloud, CancellationToken ct = default)
    {
        _rawCloud = cloud;
        _processedCloud = null;
        SetTrajectory(null);
        PipelineSummary = "";
        ShowProcessed = false;
        await BuildOctreeAndShowAsync(cloud, ct).ConfigureAwait(true);
        ApplyScanVisibility();
        try
        {
            var hit = await ScannerDeviceDetector.DetectAsync(cloud.SourcePath, cloud, ct).ConfigureAwait(true);
            if (hit is not null)
                ApplyDetection(hit, string.IsNullOrWhiteSpace(cloud.SourcePath) ? cloud.Name : cloud.SourcePath);
        }
        catch (Exception ex)
        {
            AppendLog("Detekcja skanera: " + ex.Message);
        }

        RefreshScanPhotos();
    }

    [RelayCommand]
    private async Task SaveResultToProjectAsync()
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null)
        {
            StatusText = "Brak chmury do zapisu — zaimportuj lub przetwórz.";
            return;
        }
        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath))
        {
            StatusText = "Brak otwartego projektu (.prj) — utwórz/otwórz projekt w menu głównym.";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            StatusText = "Zapis chmury wynikowej do archiwum projektu…";
            PointCloudProgress.Report(CreateJobProgress(false), StatusText, 0.2, "save-prj");
            string summary = string.IsNullOrWhiteSpace(PipelineSummary) ? CloudStats : PipelineSummary;
            var entry = await ProjectScanCloudStore.SaveAsync(
                _projectPath, cloud,
                _lastTrajectory.Count > 0 ? _lastTrajectory : null,
                summary, ct).ConfigureAwait(true);
            JobProgress = 1;
            JobProgressText = "100%";
            RefreshProjectScanSummary();
            StatusText =
                $"Zapisano do projektu: {entry.Name} → {entry.LazEntry}" +
                (entry.TrajectoryEntry is not null ? $" + {entry.TrajectoryEntry}" : "");
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Zapis do projektu anulowany.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd zapisu do projektu: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    [RelayCommand]
    private async Task LoadLatestFromProjectAsync()
    {
        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath))
        {
            StatusText = "Brak otwartego projektu (.prj).";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            StatusText = "Wczytywanie chmury z archiwum projektu…";
            var loaded = await ProjectScanCloudStore.TryLoadLatestAsync(_projectPath, ct).ConfigureAwait(true);
            if (loaded is null)
            {
                StatusText = "W projekcie nie ma zapisanej chmury wynikowej.";
                RefreshProjectScanSummary();
                return;
            }
            var (cloud, trajectory, entry) = loaded.Value;
            _rawCloud = cloud;
            _processedCloud = cloud;
            ShowProcessed = true;
            SetTrajectory(trajectory);
            PipelineSummary = entry.Summary ?? $"Wczytano z projektu: {entry.Name}";
            await BuildOctreeAndShowAsync(cloud, ct).ConfigureAwait(true);
            RefreshProjectScanSummary();
            StatusText = $"Wczytano z projektu: {entry.Name} ({entry.PointCount:N0} pkt" +
                         (trajectory.Count > 0 ? $", trajektoria {trajectory.Count} poz" : "") + ").";
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Wczytywanie z projektu anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd wczytywania z projektu: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            EndJob();
        }
    }

    private async Task BuildOctreeAndShowAsync(PointCloudBuffer cloud, CancellationToken ct = default)
    {
        StatusText = $"Budowa oktree/LOD ({cloud.Count:N0} pkt)…";
        JobProgress = Math.Max(JobProgress, 0.92);
        JobProgressText = $"{JobProgress * 100:0}%";
        var octree = new PointCloudOctree(cloud);
        await octree.BuildAsync(ct).ConfigureAwait(true);
        _octree = octree;
        CloudStats =
            $"{cloud.Count:N0} pkt · {cloud.ScannerKind} · bbox diag={cloud.Bounds.Diagonal:F1} m · nodes={octree.NodeCount} · {PointCloudCompute.BackendName}";
        PushCloud(cloud, octree);
        StatusText = "Chmura gotowa do podglądu (LOD + frustum + progressive).";
        JobProgress = 1;
        JobProgressText = "100%";
        AppendLog(CloudStats);
    }

    private void PreviewWithoutOctree(PointCloudBuffer partial)
    {
        // tymczasowy mały oktree nie — pokaż stats; pełny build po zakończeniu
        CloudStats = $"Stream: {partial.Count:N0} pkt…";
    }

    private void PushActiveCloudToViewport()
    {
        if (_rawCloud is null && _processedCloud is null) return;
        _ = RebuildForActiveAsync();
    }

    private async Task RebuildForActiveAsync()
    {
        var cloud = ShowProcessed && _processedCloud is not null ? _processedCloud : _rawCloud;
        if (cloud is null) return;
        await BuildOctreeAndShowAsync(cloud).ConfigureAwait(true);
    }

    /// <summary>Eksport klatki podglądu (demo / dowód) — używa tego samego silnika co viewport.</summary>
    public async Task<string?> ExportPreviewPngAsync(string outputPath, int width = 1280, int height = 720)
    {
        var engine = GetEngine?.Invoke();
        if (engine?.Cloud is null || engine.Octree is null)
            return null;
        return await Task.Run(() =>
            PointCloudPreviewExporter.ExportPng(engine, outputPath, width, height)).ConfigureAwait(true);
    }

    private void PushCloud(PointCloudBuffer cloud, PointCloudOctree octree)
    {
        var engine = GetEngine?.Invoke();
        if (engine is null) return;
        engine.SetCloud(cloud, octree);
        engine.SetTrajectory(_lastTrajectory.Count > 0 ? _lastTrajectory : null);
        ApplyRenderSettings();
        RequestViewportRefresh?.Invoke();
    }

    private static PointCloudBuffer MergeClouds(PointCloudBuffer a, PointCloudBuffer b)
    {
        var m = new PointCloudBuffer
        {
            Name = a.Name + "+" + b.Name,
            ScannerKind = a.ScannerKind,
            SourcePath = a.SourcePath
        };
        m.SetOrigin(a.OriginX, a.OriginY, a.OriginZ);
        for (int i = 0; i < a.Count; i++)
            m.AddWorldPoint(a.OriginX + a.X[i], a.OriginY + a.Y[i], a.OriginZ + a.Z[i], a.Intensity[i], a.R[i], a.G[i], a.B[i],
                a.HasTime ? a.Time![i] : null, a.HasClassification ? a.Classification[i] : null,
                a.HasStation ? a.Station![i] : null, a.HasEpoch ? a.Epoch![i] : null,
                a.HasReturnNumber ? a.ReturnNumber![i] : null, a.HasScanAngle ? a.ScanAngle![i] : null);
        for (int i = 0; i < b.Count; i++)
            m.AddWorldPoint(b.OriginX + b.X[i], b.OriginY + b.Y[i], b.OriginZ + b.Z[i], b.Intensity[i], b.R[i], b.G[i], b.B[i],
                b.HasTime ? b.Time![i] : null, b.HasClassification ? b.Classification[i] : null,
                b.HasStation ? b.Station![i] : null, b.HasEpoch ? b.Epoch![i] : null,
                b.HasReturnNumber ? b.ReturnNumber![i] : null, b.HasScanAngle ? b.ScanAngle![i] : null);
        m.Trim();
        return m;
    }

    private void AppendLog(string line)
    {
        string stamped = $"[{DateTime.Now:HH:mm:ss}] {line}";
        if (Dispatcher.UIThread.CheckAccess())
        {
            LogLines.Insert(0, stamped);
            while (LogLines.Count > 200) LogLines.RemoveAt(LogLines.Count - 1);
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                LogLines.Insert(0, stamped);
                while (LogLines.Count > 200) LogLines.RemoveAt(LogLines.Count - 1);
            });
        }
    }

    public PointCloudBuffer? GetActiveCloudForModeling() =>
        ShowProcessed && _processedCloud is not null ? _processedCloud : _rawCloud;

    public async Task ColorizeAlsFromImagesAsync(IReadOnlyList<string> imagePaths)
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null || imagePaths.Count == 0) { StatusText = "ALS RGB: brak chmury lub obrazów."; return; }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            StatusText = "ALS RGB: koloryzacja z orto/zdjęć…";
            var progress = CreateJobProgress(false);
            var result = await PointCloudRgbColorizer.ColorizeAlsFromImageryAsync(cloud, imagePaths, progress: progress, ct: ct)
                .ConfigureAwait(true);
            ApplyColorizeResult(result);
        }
        catch (OperationCanceledException) { StatusText = "ALS RGB anulowane."; }
        catch (Exception ex) { StatusText = "ALS RGB: " + ex.Message; AppendLog(StatusText); }
        finally { EndJob(); }
    }

    public async Task ColorizeTlsFromPanoramaAsync(string panoramaPath)
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null || string.IsNullOrWhiteSpace(panoramaPath))
        {
            StatusText = "TLS RGB: brak chmury lub panoramy.";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            StatusText = "TLS RGB: panorama 360…";
            TrajectoryPose? pose = _lastTrajectory.Count > 0
                ? _lastTrajectory[Math.Clamp(ManualStationId, 0, _lastTrajectory.Count - 1)]
                : null;
            ushort? stationFilter = cloud.HasStation ? (ushort)Math.Max(0, ManualStationId) : null;
            var manual = BuildManualOrientationOrNull(force: false);
            var progress = CreateJobProgress(false);
            var result = await PointCloudRgbColorizer.ColorizeTlsFromPanoramaAsync(
                    cloud, panoramaPath, pose, stationFilter, manual, progress, ct)
                .ConfigureAwait(true);
            ApplyColorizeResult(result);
        }
        catch (OperationCanceledException) { StatusText = "TLS RGB anulowane."; }
        catch (Exception ex) { StatusText = "TLS RGB: " + ex.Message; AppendLog(StatusText); }
        finally { EndJob(); }
    }

    public async Task ColorizeMlsFromMediaAsync(IReadOnlyList<string> framePaths, string? videoPath)
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null)
        {
            StatusText = "MLS RGB: brak chmury.";
            return;
        }
        if (IsBusy) return;
        var colorGate = PublicationQaReports.CheckColorizeReadiness(
            boresightKnown: BuildManualOrientationOrNull(force: false) is not null,
            manualMode: BuildManualOrientationOrNull(force: false) is not null,
            cloudSharpEnough: PublicationQaReports.CloudLooksSharp(cloud, 0.45));
        AppendLog(colorGate.Reason);
        if (!colorGate.Allowed)
        {
            StatusText = colorGate.Reason;
            return;
        }
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            StatusText = "MLS RGB: trajektoria + 360/MP4…";
            var progress = CreateJobProgress(false);
            var result = await PointCloudRgbColorizer.ColorizeMlsFromTrajectoryMediaAsync(
                    cloud, _lastTrajectory, framePaths, videoPath,
                    BuildManualOrientationOrNull(force: false),
                    cloud.HasStation ? (ushort)Math.Max(0, ManualStationId) : null,
                    progress, ct)
                .ConfigureAwait(true);
            ApplyColorizeResult(result);
        }
        catch (OperationCanceledException) { StatusText = "MLS RGB anulowane."; }
        catch (Exception ex) { StatusText = "MLS RGB: " + ex.Message; AppendLog(StatusText); }
        finally { EndJob(); }
    }

    public async Task ColorizeManualAsync(string imagePath)
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null || string.IsNullOrWhiteSpace(imagePath))
        {
            StatusText = "RGB ręczny: brak chmury lub klatki.";
            return;
        }
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            StatusText = "RGB ręczny: orientacja…";
            TrajectoryPose? pose = _lastTrajectory.Count > 0
                ? _lastTrajectory[Math.Clamp(ManualStationId, 0, _lastTrajectory.Count - 1)]
                : null;
            var orient = BuildManualOrientationOrNull(force: true)!;
            var progress = CreateJobProgress(false);
            var result = await PointCloudRgbColorizer.ColorizeManualAsync(
                    cloud, imagePath, pose, orient,
                    cloud.HasStation ? (ushort)Math.Max(0, ManualStationId) : null,
                    treatAsSpherical: ManualSpherical,
                    progress: progress, ct: ct)
                .ConfigureAwait(true);
            ApplyColorizeResult(result);
        }
        catch (OperationCanceledException) { StatusText = "RGB ręczny anulowany."; }
        catch (Exception ex) { StatusText = "RGB ręczny: " + ex.Message; AppendLog(StatusText); }
        finally { EndJob(); }
    }

    public async Task BuildVideoPointCloudAsync(string videoOrFramesPath)
    {
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            if (_lastTrajectory.Count == 0)
            {
                StatusText = "Video→chmura: najpierw pipeline z trajektorią (MLS/TLS).";
                return;
            }

            if (UseSceneAiForVideoCloud)
            {
                StatusText = "EKSPERYMENTALNE: AI video/360 → chmura…";
                var progress = CreateJobProgress(false);
                var model = ResolveSelectedSceneAiModel();
                var result = await VideoAiPointCloudService.BuildAsync(
                        _lastTrajectory,
                        videoOrFramesPath,
                        new VideoAiPointCloudService.Options
                        {
                            Model = model,
                            Densify = SceneAiDensify,
                            Stabilize = SceneAiStabilize,
                            DropSky = SceneAiDropSky,
                            DepthProxyCloud = GetActiveCloudForModeling(),
                            AutoDownload = true
                        },
                        progress,
                        ct)
                    .ConfigureAwait(true);
                foreach (var line in result.LogLines) AppendLog(line);
                RgbColorizeSummary = result.Summary;
                await SetRawCloudAsync(result.Cloud, ct).ConfigureAwait(true);
                ColorMode = PointCloudColorMode.Rgb;
                StatusText = result.Summary;
                AppendLog(StatusText);
                return;
            }

            StatusText = "EKSPERYMENTALNE: video/360 → chmura…";
            var progressLite = CreateJobProgress(false);
            var lite = await VideoToPointCloudService.BuildAsync(
                    _lastTrajectory, videoOrFramesPath, GetActiveCloudForModeling(),
                    progress: progressLite, ct: ct)
                .ConfigureAwait(true);
            foreach (var line in lite.LogLines) AppendLog(line);
            RgbColorizeSummary = lite.Summary;
            await SetRawCloudAsync(lite.Cloud, ct).ConfigureAwait(true);
            ColorMode = PointCloudColorMode.Rgb;
            StatusText = lite.Summary;
            AppendLog(StatusText);
        }
        catch (OperationCanceledException) { StatusText = "Video→chmura anulowane."; }
        catch (Exception ex) { StatusText = "Video→chmura: " + ex.Message; AppendLog(StatusText); }
        finally { EndJob(); }
    }

    private SceneAiModelInfo ResolveSelectedSceneAiModel()
    {
        if (!string.IsNullOrWhiteSpace(SceneAiCustomPath) && File.Exists(SceneAiCustomPath))
            return SceneAiModelCatalogService.CreateLocalCustom(SceneAiCustomPath);
        return SelectedSceneAiModel?.Info
               ?? SceneAiModelCatalogService.BuiltInCatalog().FirstOrDefault(m => m.IsClassical)
               ?? SceneAiModelCatalogService.BuiltInCatalog()[0];
    }

    [RelayCommand]
    private async Task RefreshSceneAiCatalogAsync() => await LoadSceneAiCatalogAsync(preferRemote: true);

    private async Task LoadSceneAiCatalogAsync(bool preferRemote)
    {
        try
        {
            var loaded = await SceneAiModelCatalogService.LoadCatalogAsync(preferRemote).ConfigureAwait(true);
            SceneAiModels.Clear();
            SceneAiModelItem? keep = null;
            foreach (var info in loaded.Models)
            {
                var item = new SceneAiModelItem { Info = info };
                item.RefreshStatus(SceneAiModelCatalogService.IsCached(info));
                SceneAiModels.Add(item);
                if (SelectedSceneAiModel is not null &&
                    string.Equals(SelectedSceneAiModel.Info.Id, info.Id, StringComparison.OrdinalIgnoreCase))
                    keep = item;
            }
            SelectedSceneAiModel = keep
                                   ?? SceneAiModels.FirstOrDefault(i => i.Info.IsClassical)
                                   ?? SceneAiModels.FirstOrDefault();
            SceneAiCatalogSummary =
                $"Scene AI: {SceneAiModels.Count} presetów ({loaded.Source})" +
                (string.IsNullOrWhiteSpace(loaded.Notes) ? "" : " — " + loaded.Notes);
            foreach (var w in loaded.Warnings) AppendLog("Scene AI katalog: " + w);
        }
        catch (Exception ex)
        {
            SceneAiCatalogSummary = "Scene AI katalog: " + ex.Message;
            AppendLog(SceneAiCatalogSummary);
        }
    }

    [RelayCommand]
    private async Task DownloadSelectedSceneAiModelAsync()
    {
        if (SelectedSceneAiModel is null) return;
        if (IsBusy) return;
        var item = SelectedSceneAiModel;
        if (item.Info.IsClassical)
        {
            StatusText = "Preset classical — bez pobierania.";
            return;
        }
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            item.IsDownloading = true;
            item.StatusText = "Pobieranie…";
            var progress = new Progress<double>(p =>
            {
                item.DownloadProgress = p;
                JobProgress = p;
                JobProgressText = $"{p:P0}";
            });
            var status = new Progress<string>(s => StatusText = s);
            await SceneAiModelCatalogService.DownloadAsync(item.Info, progress, status, ct).ConfigureAwait(true);
            item.RefreshStatus(true);
            StatusText = $"Scene AI w cache: {item.Info.Name} ({item.Info.License})";
            AppendLog(StatusText);
        }
        catch (OperationCanceledException) { StatusText = "Pobieranie scene AI anulowane."; }
        catch (Exception ex)
        {
            item.StatusText = "Błąd";
            StatusText = "Scene AI download: " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            item.IsDownloading = false;
            EndJob();
        }
    }

    public void SetSceneAiCustomPath(string path)
    {
        SceneAiCustomPath = path ?? "";
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        try
        {
            var info = SceneAiModelCatalogService.CreateLocalCustom(path);
            var existing = SceneAiModels.FirstOrDefault(i =>
                string.Equals(i.Info.Id, SceneAiModelCatalogService.CustomLocalId, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) SceneAiModels.Remove(existing);
            var item = new SceneAiModelItem { Info = info };
            item.RefreshStatus(true);
            SceneAiModels.Insert(0, item);
            SelectedSceneAiModel = item;
            StatusText = "Ustawiono lokalny model scene AI: " + Path.GetFileName(path);
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Lokalny model scene AI: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    [RelayCommand]
    private async Task TrainSceneAiFromActiveCloudAsync()
    {
        if (IsBusy) return;
        var cloud = GetActiveCloudForModeling();
        if (cloud is null || !cloud.HasClassification)
        {
            StatusText = "Trening scene AI: potrzeba aktywnej oznaczonej chmury.";
            return;
        }
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            StatusText = "Trening modelu scene AI (.geoapp-v2c)…";
            var progress = CreateJobProgress(false);
            var trained = await Task.Run(
                    () => SceneAiCustomModelTrainer.TrainFromLabeledCloud(cloud, "scene-user", progress: progress, ct: ct),
                    ct)
                .ConfigureAwait(true);
            string path = await SceneAiCustomModelTrainer.SaveToLibraryAsync(trained.Model, ct).ConfigureAwait(true);
            SetSceneAiCustomPath(path);
            StatusText = trained.Summary + " → " + path;
            AppendLog(StatusText);
        }
        catch (OperationCanceledException) { StatusText = "Trening scene AI anulowany."; }
        catch (Exception ex) { StatusText = "Trening scene AI: " + ex.Message; AppendLog(StatusText); }
        finally { EndJob(); }
    }

    public async Task TrainSceneAiFromFramesAsync(string framesDir)
    {
        if (IsBusy) return;
        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        try
        {
            StatusText = "Trening scene AI z klatek…";
            var progress = CreateJobProgress(false);
            var trained = await SceneAiCustomModelTrainer.TrainFromFramesAsync(
                    framesDir, "scene-frames", progress: progress, ct: ct)
                .ConfigureAwait(true);
            string path = await SceneAiCustomModelTrainer.SaveToLibraryAsync(trained.Model, ct).ConfigureAwait(true);
            SetSceneAiCustomPath(path);
            StatusText = trained.Summary + " → " + path;
            AppendLog(StatusText);
        }
        catch (OperationCanceledException) { StatusText = "Trening scene AI anulowany."; }
        catch (Exception ex) { StatusText = "Trening scene AI: " + ex.Message; AppendLog(StatusText); }
        finally { EndJob(); }
    }

    private void ApplyColorizeResult(PointCloudRgbColorizer.ColorizeResult result)
    {
        foreach (var line in result.LogLines) AppendLog(line);
        RgbColorizeSummary = result.Summary;
        StatusText = result.Summary;
        if (result.ColoredPoints > 0)
        {
            ColorMode = PointCloudColorMode.Rgb;
            var engine = GetEngine?.Invoke();
            engine?.MarkCameraDirty();
            RequestViewportRefresh?.Invoke();
        }
    }

    private PointCloudRgbColorizer.ManualOrientation? BuildManualOrientationOrNull(bool force)
    {
        bool any = force || Math.Abs(ManualYawDeg) > 1e-6 || Math.Abs(ManualPitchDeg) > 1e-6 || Math.Abs(ManualRollDeg) > 1e-6;
        if (!any) return null;
        const double d2r = Math.PI / 180.0;
        return new PointCloudRgbColorizer.ManualOrientation
        {
            YawRad = ManualYawDeg * d2r,
            PitchRad = ManualPitchDeg * d2r,
            RollRad = ManualRollDeg * d2r
        };
    }
}
