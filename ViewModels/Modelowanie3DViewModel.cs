using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services;
using GeoAPP.Models.Monitoring;
using GeoAPP.Models.Operaty;
using GeoAPP.Services.Drawing;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.Monitoring;
using GeoAPP.Services.Operaty;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.ViewModels;

/// <summary>
/// Modelowanie 3D — TIN / przekroje / objętości / eksport (osobny pipeline od Skanerów).
/// Inspiracja fotogrametria/fotogrametria/GIS — nie port 1:1.
/// </summary>
public partial class Modelowanie3DViewModel : ViewModelBase
{
    private readonly string _projectPath;
    private CancellationTokenSource? _jobCts;
    private SurfaceModel? _surfaceA;
    private SurfaceModel? _surfaceB;
    private SurfaceSectionService.SectionResult? _lastSection;

    public Func<PointCloudRenderEngine?>? GetEngine { get; set; }
    public Action? RequestViewportRefresh { get; set; }

    public ObservableCollection<string> LogLines { get; } = new();

    [ObservableProperty] private string _statusText = "Modelowanie 3D — TIN / przekroje / monitoring epok.";
    [ObservableProperty] private string _cloudStats = "Brak modelu";
    [ObservableProperty] private PointCloudColorMode _colorMode = PointCloudColorMode.Height;
    [ObservableProperty] private PointCloudColorModeOption _selectedColorMode = PointCloudColorModeCatalog.Default;
    [ObservableProperty] private bool _enableDisplayThinning;
    [ObservableProperty] private int _displayThinningN = 1000;
    [ObservableProperty] private bool _showTrajectoryPath = true;
    [ObservableProperty] private double _jobProgress;
    [ObservableProperty] private string _jobProgressText = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _canCancelWork;
    [ObservableProperty] private string _surfaceSummary = "Brak TIN";
    [ObservableProperty] private string _sectionText = "";
    [ObservableProperty] private string _volumeSummary = "";
    [ObservableProperty] private string _sectionStep = "2";
    [ObservableProperty] private string _decimateRatio = "0.5";
    [ObservableProperty] private bool _useBreaklines;
    [ObservableProperty] private string _monitoringSummary = "";
    [ObservableProperty] private string _deltaHThreshold = "0.15";

    public IReadOnlyList<PointCloudColorModeOption> ColorModeOptions { get; } = PointCloudColorModeCatalog.Modes;

    private PointCloudBuffer? _epochRefCloud;
    private PointCloudBuffer? _epochMovCloud;
    private EpochCompareService.DeltaHMap? _lastDeltaH;
    private EpochCompareService.ControlPointReport? _lastControl;
    private MlsEpochAligner.EpochAlignmentResult? _lastAlign;

    public Modelowanie3DViewModel(string? projectPath = null)
    {
        _projectPath = projectPath ?? "";
        LoadExtraCadFromProject();
        LoadCadMsFromProject();
        LoadObjectLibFromProject();
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            try
            {
                SurfaceModelIndex index = SurfaceModelStore.ReadIndex(_projectPath);
                if (index.Items.Count > 0)
                {
                    var latest = index.Items.OrderByDescending(i => i.UpdatedAt).First();
                    _surfaceA = SurfaceModelStore.Read(_projectPath, latest.Id);
                    if (_surfaceA is not null)
                        SurfaceSummary = $"{_surfaceA.Name}: {_surfaceA.Vertices.Count} vtx / {_surfaceA.Triangles.Count} tris";
                    try
                    {
                        _aiSet = AiProposalStore.Read(_projectPath);
                        RefreshAiList();
                    }
                    catch { /* optional */ }
                    try
                    {
                        _bim = BimLiteStore.Read(_projectPath);
                        RefreshBimSummary();
                    }
                    catch { /* optional */ }
                }
            }
            catch (Exception ex)
            {
                StatusText = "Odczyt modelu: " + ex.Message;
            }
        }
    }

    partial void OnColorModeChanged(PointCloudColorMode value)
    {
        var opt = PointCloudColorModeCatalog.Find(value);
        if (SelectedColorMode.Mode != value)
            SelectedColorMode = opt;
        ApplySettings();
    }

    partial void OnSelectedColorModeChanged(PointCloudColorModeOption value)
    {
        if (ColorMode != value.Mode)
            ColorMode = value.Mode;
        else
            ApplySettings();
    }

    partial void OnEnableDisplayThinningChanged(bool value) => ApplySettings();
    partial void OnDisplayThinningNChanged(int value) => ApplySettings();
    partial void OnShowTrajectoryPathChanged(bool value) => ApplySettings();

    private void ApplySettings()
    {
        var engine = GetEngine?.Invoke();
        if (engine is null) return;
        engine.ColorMode = ColorMode;
        engine.EnableDisplayThinning = EnableDisplayThinning;
        engine.DisplayThinningN = Math.Max(1, DisplayThinningN);
        engine.ShowTrajectory = ShowTrajectoryPath;
        engine.MarkCameraDirty();
        RequestViewportRefresh?.Invoke();
    }

    [RelayCommand]
    private void CancelWork()
    {
        _jobCts?.Cancel();
        CanCancelWork = false;
        StatusText = "Anulowano…";
    }

    [RelayCommand]
    private async Task LoadDemoMeshCloudAsync()
    {
        StatusText = "Generowanie chmury demo…";
        var cloud = await Task.Run(() => PointCloudBuffer.CreateSynthetic(120_000, kind: ScannerKind.Tls)).ConfigureAwait(true);
        await LoadCloudAsync(cloud).ConfigureAwait(true);
        await BuildTinFromCloudAsync(cloud, "TIN demo TLS").ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task BuildTinFromProjectPointsAsync()
    {
        if (!EnsureProject()) return;
        await RunJobAsync("TIN z punktów", async (progress, ct) =>
        {
            ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
            IReadOnlyList<IReadOnlyList<MapVertex>>? breaks = UseBreaklines ? LoadBreaklines() : null;
            var result = await Task.Run(() =>
                TinSurfaceBuilder.FromSurveyPoints(data.Points, "TIN punkty projektu", breaks,
                    new Progress<double>(p => progress.Report(p)), ct), ct).ConfigureAwait(true);
            _surfaceA = result.Model;
            SurfaceSummary = result.Summary;
            AppendLog(result.Summary);
            await PreviewSurfaceAsCloudAsync(_surfaceA).ConfigureAwait(true);
            if (File.Exists(_projectPath))
                SurfaceModelStore.Save(_projectPath, _surfaceA);
            StatusText = result.Summary;
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task BuildTinFromLatestScanAsync()
    {
        if (!EnsureProject()) return;
        await RunJobAsync("TIN z chmury skanu", async (progress, ct) =>
        {
            var loaded = await ProjectScanCloudStore.TryLoadLatestAsync(_projectPath, ct).ConfigureAwait(true)
                         ?? throw new InvalidOperationException("Brak chmury w archiwum skanowania.");
            await BuildTinFromCloudAsync(loaded.Cloud, "TIN ze skanu " + loaded.Entry.Name, progress, ct)
                .ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task DecimateAsync()
    {
        if (_surfaceA is null)
        {
            StatusText = "Brak powierzchni do decimate.";
            return;
        }
        if (!double.TryParse(DecimateRatio.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double ratio))
            ratio = 0.5;
        await RunJobAsync("Decimate", async (progress, ct) =>
        {
            progress.Report(0.2);
            _surfaceA = await Task.Run(() => TinSurfaceBuilder.Decimate(_surfaceA!, ratio), ct).ConfigureAwait(true);
            progress.Report(1);
            SurfaceSummary = $"{_surfaceA.Name}: {_surfaceA.Vertices.Count} vtx / {_surfaceA.Triangles.Count} tris · {_surfaceA.Notes}";
            AppendLog(SurfaceSummary);
            await PreviewSurfaceAsCloudAsync(_surfaceA).ConfigureAwait(true);
            if (EnsureProject(silent: true))
                SurfaceModelStore.Save(_projectPath, _surfaceA);
            StatusText = SurfaceSummary;
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ComputeSectionAsync()
    {
        if (_surfaceA is null)
        {
            StatusText = "Najpierw zbuduj TIN.";
            return;
        }
        await RunJobAsync("Przekrój", async (progress, ct) =>
        {
            progress.Report(0.2);
            var axis = BuildDefaultAxis(_surfaceA);
            if (!double.TryParse(SectionStep.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double step))
                step = 2;
            _lastSection = await Task.Run(() =>
                SurfaceSectionService.SampleAlongAxis(_surfaceA!, axis, step), ct).ConfigureAwait(true);
            progress.Report(1);
            SectionText = _lastSection.Summary + "\n\n" + _lastSection.ChartText + "\n\n" +
                          string.Join('\n', _lastSection.Samples.Take(12).Select(s =>
                              $"st={s.Station:F1} H={s.Z:F2}"));
            AppendLog(_lastSection.Summary);
            StatusText = _lastSection.Summary;
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ComputeVolumeABAsync()
    {
        if (_surfaceA is null)
        {
            StatusText = "Brak powierzchni A.";
            return;
        }
        // Surface B: jeśli brak — zbuduj lekko przesuniętą kopię (demo as-built)
        _surfaceB ??= MakeOffsetSurface(_surfaceA, dz: 0.15);
        await RunJobAsync("Objętość A↔B", async (progress, ct) =>
        {
            progress.Report(0.3);
            var report = await Task.Run(() =>
                SurfaceVolumeBetween.Compute(_surfaceA!, _surfaceB!, cellSize: 2.0), ct).ConfigureAwait(true);
            progress.Report(1);
            VolumeSummary = report.Summary;
            AppendLog(report.Summary);
            StatusText = report.Summary;
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private void PromoteAtoB()
    {
        if (_surfaceA is null) return;
        _surfaceB = TinSurfaceBuilder.Decimate(_surfaceA, 1.0, _surfaceA.Name + " (B)");
        StatusText = "Skopiowano A → B (referencja objętości).";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void ExportMeshObj()
    {
        if (_surfaceA is null) { StatusText = "Brak TIN."; return; }
        string dir = ExportDir();
        string path = Path.Combine(dir, Sanitize(_surfaceA.Name) + ".obj");
        MeshExport.WriteObj(path, _surfaceA);
        StatusText = "OBJ: " + path;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void ExportMeshPly()
    {
        if (_surfaceA is null) { StatusText = "Brak TIN."; return; }
        string dir = ExportDir();
        string path = Path.Combine(dir, Sanitize(_surfaceA.Name) + ".ply");
        MeshExport.WritePly(path, _surfaceA);
        StatusText = "PLY: " + path;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void ExportSectionCsvDxf()
    {
        if (_lastSection is null) { StatusText = "Najpierw oblicz przekrój."; return; }
        string dir = ExportDir();
        string csv = Path.Combine(dir, "przekroj.csv");
        string dxf = Path.Combine(dir, "przekroj.dxf");
        File.WriteAllText(csv, SurfaceSectionService.ToCsv(_lastSection.Samples));
        File.WriteAllText(dxf, SurfaceSectionService.ToDxfLwPolyline(_lastSection.Samples));
        StatusText = $"Przekrój CSV+DXF: {dir}";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void SaveSurface()
    {
        if (_surfaceA is null || !EnsureProject()) return;
        SurfaceModelStore.Save(_projectPath, _surfaceA);
        StatusText = "Zapisano powierzchnię w archiwum (modeling/).";
        AppendLog(StatusText);
    }

    /// <summary>BIM-lite: ekstruduj pierwszy poligon/działkę z rysunku do bryły (BIM Extrude wzorzec).</summary>
    [RelayCommand]
    private async Task ExtrudeFootprintFromDrawingAsync()
    {
        if (!EnsureProject()) return;
        try
        {
            var drawing = DrawingDocumentStore.LoadFromProject(_projectPath);
            DrawingEntity? poly = drawing.Entities.FirstOrDefault(e =>
                e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle && e.Vertices.Count >= 3);
            if (poly is null && drawing.Parcels.Count > 0)
            {
                var p = drawing.Parcels[0];
                poly = new DrawingEntity
                {
                    Kind = DrawingEntityKind.Polygon,
                    Vertices = p.Vertices.Select(v => v.Clone()).ToList(),
                    Text = p.Number
                };
            }

            if (poly is null)
            {
                StatusText = "Extrude: brak footprintu (poligon/działka) na rysunku.";
                return;
            }

            var result = SolidExtrudeService.ExtrudeEntity(poly, baseZ: 0, heightMeters: 3.0);
            _surfaceA = result.Model;
            SurfaceModelStore.Save(_projectPath, _surfaceA);
            SurfaceSummary = $"{_surfaceA.Name}: {_surfaceA.Vertices.Count} vtx / {_surfaceA.Triangles.Count} tris · V={result.VolumeM3:F1} m³";
            StatusText = result.Summary;
            AppendLog(StatusText);
            await PreviewSurfaceAsCloudAsync(_surfaceA).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StatusText = "Extrude: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    [RelayCommand]
    private void FitView()
    {
        var engine = GetEngine?.Invoke();
        if (engine?.Cloud is null) return;
        engine.Camera.Fit(engine.Cloud.Bounds);
        engine.MarkCameraDirty();
        RequestViewportRefresh?.Invoke();
    }

    [RelayCommand]
    private async Task MonitoringSeedEpochsAsync()
    {
        await RunJobAsync("Monitoring: epoki demo", async (progress, ct) =>
        {
            progress.Report(0.2);
            var (a, b) = await Task.Run(() => MlsEpochAligner.CreateSyntheticEpochPair(50_000), ct).ConfigureAwait(true);
            _epochRefCloud = a;
            _epochMovCloud = b;
            if (EnsureProject(silent: true))
            {
                var reg = EpochRegistryStore.Read(_projectPath);
                reg.Items.RemoveAll(x => x.Notes.Contains("demo", StringComparison.OrdinalIgnoreCase));
                reg.Items.Add(new EpochRecord
                {
                    EpochDate = DateTimeOffset.Now.AddMonths(-6),
                    Source = EpochSourceKind.Mls,
                    Notes = "Epoka referencyjna (demo)"
                });
                reg.Items.Add(new EpochRecord
                {
                    EpochDate = DateTimeOffset.Now,
                    Source = EpochSourceKind.Mls,
                    Notes = "Epoka ruchoma (demo)"
                });
                EpochRegistryStore.Save(_projectPath, reg);
            }
            progress.Report(1);
            MonitoringSummary = $"Rejestr: 2 epoki demo MLS, chmury A={a.Count:N0} B={b.Count:N0}";
            AppendLog(MonitoringSummary);
            StatusText = MonitoringSummary;
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task MonitoringAlignEpochsAsync()
    {
        if (_epochRefCloud is null || _epochMovCloud is null)
        {
            var (a, b) = MlsEpochAligner.CreateSyntheticEpochPair(40_000);
            _epochRefCloud = a;
            _epochMovCloud = b;
        }
        await RunJobAsync("Monitoring: wyrównanie", async (progress, ct) =>
        {
            _lastAlign = await EpochCompareService.AlignCloudsAsync(_epochRefCloud!, _epochMovCloud!, ct).ConfigureAwait(true);
            progress.Report(0.6);
            _lastDeltaH = EpochCompareService.ComputeDeltaHMap(_epochRefCloud!, _lastAlign.AlignedMovingCloud);
            if (double.TryParse(DeltaHThreshold.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double thr))
            {
                var alarm = EpochCompareService.CheckThreshold(_lastDeltaH, thr);
                MonitoringSummary = _lastAlign.Summary + "\n" + _lastDeltaH.Summary + "\n" + alarm.Message;
            }
            else
                MonitoringSummary = _lastAlign.Summary + "\n" + _lastDeltaH.Summary;
            await LoadCloudAsync(_lastAlign.MergedPreview).ConfigureAwait(true);
            progress.Report(1);
            AppendLog(_lastAlign.Summary);
            StatusText = _lastAlign.Summary;
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task MonitoringControlReportAsync()
    {
        if (!EnsureProject()) return;
        await RunJobAsync("Monitoring: PK", async (progress, ct) =>
        {
            progress.Report(0.3);
            ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
            var refPts = data.Points.ToList();
            if (refPts.Count < 2)
            {
                refPts =
                [
                    new SurveyPoint("PK1", "100", "200", "105.0", "PK"),
                    new SurveyPoint("PK2", "150", "250", "106.2", "PK"),
                    new SurveyPoint("PK3", "120", "220", "105.5", "PK")
                ];
            }
            var movPts = refPts.Select(p => new SurveyPoint(p.Number, p.X, p.Y,
                (double.Parse(p.H.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) + 0.03).ToString("F3", System.Globalization.CultureInfo.InvariantCulture),
                p.Code)).ToList();
            _lastControl = await Task.Run(() => EpochCompareService.CompareControlPoints(refPts, movPts), ct).ConfigureAwait(true);
            progress.Report(1);
            MonitoringSummary = (MonitoringSummary.Length > 0 ? MonitoringSummary + "\n" : "") + _lastControl.Summary;
            AppendLog(_lastControl.Summary);
            StatusText = _lastControl.Summary;
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private void MonitoringExportProtocol()
    {
        string dir = ExportDir();
        string proto = Path.Combine(dir, "monitoring_protokol.txt");
        var reg = EnsureProject(silent: true) ? EpochRegistryStore.Read(_projectPath) : new EpochRegistry();
        EpochRecord? refEp = reg.Items.OrderBy(e => e.EpochDate).FirstOrDefault();
        EpochRecord? movEp = reg.Items.OrderByDescending(e => e.EpochDate).FirstOrDefault();
        string text = EpochCompareService.BuildProtocolText(refEp, movEp, _lastControl, _lastDeltaH, null, null);
        File.WriteAllText(proto, text);
        if (_lastDeltaH is not null)
            File.WriteAllText(Path.Combine(dir, "monitoring_deltaH.csv"), EpochCompareService.ExportDeltaHCsv(_lastDeltaH));
        if (_lastControl is not null)
            File.WriteAllText(Path.Combine(dir, "monitoring_pk.csv"), EpochCompareService.ExportControlCsv(_lastControl));
        StatusText = "Protokół monitoring: " + proto;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void MonitoringDiffSection()
    {
        if (_surfaceA is null || _surfaceB is null)
        {
            StatusText = "Ustaw powierzchnie A i B (lub Promote A→B + objętość).";
            return;
        }
        var axis = BuildDefaultAxis(_surfaceA);
        var diff = EpochCompareService.ComputeDifferentialSection(_surfaceA, _surfaceB, axis, 2.0);
        MonitoringSummary = diff.Summary;
        SectionText = diff.Summary + "\n" + string.Join('\n', diff.Delta.Take(15).Select(d => $"st={d.Station:F1} ΔH={d.DeltaH:F3}"));
        AppendLog(diff.Summary);
        StatusText = diff.Summary;
    }

    [RelayCommand]
    private void MonitoringCheckAlarm()
    {
        if (_lastDeltaH is null)
        {
            StatusText = "Najpierw wyrównaj epoki (mapa ΔH).";
            return;
        }
        if (!double.TryParse(DeltaHThreshold.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double thr))
            thr = 0.05;
        var alarm = EpochCompareService.CheckThreshold(_lastDeltaH, thr);
        MonitoringSummary = (MonitoringSummary.Length > 0 ? MonitoringSummary + "\n" : "") + alarm.Message;
        StatusText = alarm.Message;
        AppendLog(alarm.Message);
    }

    [RelayCommand]
    private void MonitoringInsertIntoOperat()
    {
        if (!EnsureProject()) return;
        try
        {
            var reg = EpochRegistryStore.Read(_projectPath);
            EpochRecord? refEp = reg.Items.OrderBy(e => e.EpochDate).FirstOrDefault();
            EpochRecord? movEp = reg.Items.OrderByDescending(e => e.EpochDate).FirstOrDefault();
            string text = EpochCompareService.BuildProtocolText(refEp, movEp, _lastControl, _lastDeltaH, null, null);
            var index = OperatDocumentStore.ReadIndex(_projectPath);
            OperatDocument? doc = index.Items.Count > 0
                ? OperatDocumentStore.ReadDocument(_projectPath, index.Items[0].Id)
                : null;
            if (doc is null)
            {
                doc = OperatDocumentStore.CreateFromTemplate(
                    OperatType.Inwentaryzacja, "Operat monitoringu epok",
                    "Monitoring", "", "GeoAPP", "PL-2000", "PL-EVRF2007-NH");
            }
            OperatComposer.InsertMonitoringSection(doc, text);
            OperatDocumentStore.SaveDocument(_projectPath, doc);
            StatusText = $"Wstawiono sekcję monitoringu do operatu „{doc.Title}”.";
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Operaty: " + ex.Message;
        }
    }

    public async Task LoadCloudAsync(PointCloudBuffer cloud)
    {
        var octree = new PointCloudOctree(cloud);
        await octree.BuildAsync().ConfigureAwait(true);
        var engine = GetEngine?.Invoke();
        if (engine is null) return;
        engine.SetCloud(cloud, octree);
        ApplySettings();
        CloudStats = $"{cloud.Count:N0} pkt · {cloud.ScannerKind}";
        StatusText = "Chmura załadowana.";
        RememberCloud(cloud);
        RequestViewportRefresh?.Invoke();
    }

    private async Task BuildTinFromCloudAsync(
        PointCloudBuffer cloud,
        string name,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        IReadOnlyList<IReadOnlyList<MapVertex>>? breaks = UseBreaklines ? LoadBreaklines() : null;
        var result = await Task.Run(() =>
            TinSurfaceBuilder.FromPointCloud(cloud, name, 3500, breaks, progress, ct), ct).ConfigureAwait(true);
        _surfaceA = result.Model;
        SurfaceSummary = result.Summary;
        AppendLog(result.Summary);
        await PreviewSurfaceAsCloudAsync(_surfaceA).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
            SurfaceModelStore.Save(_projectPath, _surfaceA);
        StatusText = result.Summary;
    }

    private async Task PreviewSurfaceAsCloudAsync(SurfaceModel model)
    {
        // Podgląd wierzchołków TIN jako chmura (reuse viewport)
        var cloud = new PointCloudBuffer { Name = model.Name, ScannerKind = ScannerKind.Tls };
        cloud.EnsureCapacity(model.Vertices.Count);
        cloud.EnableClassificationChannel(2);
        foreach (TinVertex v in model.Vertices)
            cloud.AddWorldPoint(v.X, v.Y, v.Z, intensity: 200f, classification: 2);
        cloud.Trim();
        await LoadCloudAsync(cloud).ConfigureAwait(true);
        CloudStats = $"TIN preview · {model.Vertices.Count:N0} vtx · {model.Triangles.Count:N0} tris";
    }

    private async Task RunJobAsync(string title, Func<IProgress<double>, CancellationToken, Task> work)
    {
        if (IsBusy)
        {
            StatusText = "Job już trwa.";
            return;
        }
        _jobCts?.Cancel();
        _jobCts = new CancellationTokenSource();
        IsBusy = true;
        CanCancelWork = true;
        JobProgress = 0;
        JobProgressText = title;
        var started = DateTime.UtcNow;
        // Szacunek z manuala — TIN / przekrój / kontury wg tytułu.
        double manualTotal = title.Contains("TIN", StringComparison.OrdinalIgnoreCase)
                || title.Contains("powierzchn", StringComparison.OrdinalIgnoreCase)
            ? JobEtaManual.Modeling.TinSeconds(_surfaceA?.Vertices.Count ?? 5_000)
            : title.Contains("przekr", StringComparison.OrdinalIgnoreCase)
                ? JobEtaManual.Modeling.SectionSec * 3
                : title.Contains("kontur", StringComparison.OrdinalIgnoreCase)
                    ? JobEtaManual.Modeling.ContourPassSec * 4
                    : title.Contains("extrud", StringComparison.OrdinalIgnoreCase)
                      || title.Contains("brył", StringComparison.OrdinalIgnoreCase)
                        ? JobEtaManual.Modeling.SolidExtrudeSec * 2
                        : 8.0;
        var progress = new Progress<double>(p =>
        {
            JobProgress = Math.Clamp(p, 0, 1);
            double elapsed = (DateTime.UtcNow - started).TotalSeconds;
            double? manualRem = JobEtaManual.Modeling.RemainingFraction(JobProgress, manualTotal);
            double? eta = JobProgress is > 0.02 and < 0.999
                ? JobEtaManual.Blend(manualRem, elapsed, JobProgress)
                : null;
            string label = eta is double e
                ? $"{title} · {JobProgress:P0} · ETA {PointCloudJobProgress.FormatEta(e)}"
                : $"{title} · {JobProgress:P0}";
            JobProgressText = label;
            StatusText = label;
        });
        try
        {
            await work(progress, _jobCts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            StatusText = title + " anulowany.";
        }
        catch (Exception ex)
        {
            StatusText = title + ": " + ex.Message;
            AppendLog(StatusText);
        }
        finally
        {
            IsBusy = false;
            CanCancelWork = false;
            JobProgressText = "";
        }
    }

    private List<MapVertex> BuildDefaultAxis(SurfaceModel surface)
    {
        double minX = surface.Vertices.Min(v => v.X), maxX = surface.Vertices.Max(v => v.X);
        double minY = surface.Vertices.Min(v => v.Y), maxY = surface.Vertices.Max(v => v.Y);
        double midY = (minY + maxY) * 0.5;
        return [new MapVertex(minX, midY), new MapVertex(maxX, midY)];
    }

    private static SurfaceModel MakeOffsetSurface(SurfaceModel src, double dz)
    {
        var m = TinSurfaceBuilder.Decimate(src, 1.0, src.Name + " +ΔH");
        foreach (TinVertex v in m.Vertices) v.Z += dz;
        m.Notes = $"Offset Z={dz:F3} m (as-built demo)";
        return m;
    }

    private IReadOnlyList<IReadOnlyList<MapVertex>>? LoadBreaklines()
    {
        if (!File.Exists(_projectPath)) return null;
        try
        {
            DrawingDocument drawing = ProjectArchiveStore.ReadDrawing(_projectPath);
            var lines = new List<IReadOnlyList<MapVertex>>();
            foreach (DrawingEntity e in drawing.Entities.Where(x =>
                         x.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline && x.Vertices.Count >= 2))
                lines.Add(e.Vertices.ToList());
            return lines.Count == 0 ? null : lines;
        }
        catch { return null; }
    }

    private string ExportDir()
    {
        string dir = !string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath)
            ? Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath()
            : Path.GetTempPath();
        return dir;
    }

    private bool EnsureProject(bool silent = false)
    {
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath)) return true;
        if (!silent) StatusText = "Otwórz projekt (.prj).";
        return false;
    }

    private void AppendLog(string line)
    {
        LogLines.Insert(0, DateTime.Now.ToString("HH:mm:ss") + " · " + line);
        while (LogLines.Count > 80) LogLines.RemoveAt(LogLines.Count - 1);
    }

    private static string Sanitize(string name) =>
        string.Join("_", (name ?? "surface").Split(Path.GetInvalidFileNameChars()));
}
