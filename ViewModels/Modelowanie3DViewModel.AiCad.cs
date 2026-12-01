using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.ViewModels;

public partial class Modelowanie3DViewModel
{
    private AiProposalSet? _aiSet;
    private BimLiteModel _bim = new();
    private PointCloudBuffer? _lastCloud;

    public ObservableCollection<AiModelingProposal> AiProposals { get; } = new();
    public ObservableCollection<string> AsBuiltToolNames { get; } = new(
        AsBuiltToolCatalog.All.Select(e => $"{(int)e.Id:00}. {e.Name}"));

    [ObservableProperty] private string _aiSummary = "AI: brak propozycji";
    [ObservableProperty] private string _bimSummary = "BIM-lite: pusto";
    [ObservableProperty] private string _asBuiltResult = "";
    [ObservableProperty] private int _selectedAsBuiltToolIndex;
    [ObservableProperty] private AiModelingProposal? _selectedAiProposal;

    [RelayCommand]
    private async Task BuildTinFromDemAsync()
    {
        if (!EnsureProject()) return;
        await RunJobAsync("TIN z DEM", async (progress, ct) =>
        {
            ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
            progress.Report(0.15);
            HeightGrid dem = await Task.Run(() =>
                DemHeightService.BuildIdwGrid(data.Points, cellSizeMeters: 2.0), ct).ConfigureAwait(true);
            progress.Report(0.45);
            var result = await Task.Run(() =>
                TinSurfaceBuilder.FromHeightGrid(dem, "TIN z DEM (IDW)", stride: 1, progress, ct), ct)
                .ConfigureAwait(true);
            _surfaceA = result.Model;
            SurfaceSummary = result.Summary;
            AppendLog(result.Summary);
            await PreviewSurfaceAsCloudAsync(_surfaceA).ConfigureAwait(true);
            SurfaceModelStore.Save(_projectPath, _surfaceA);
            StatusText = result.Summary;
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task TextureMeshOrthoAsync()
    {
        if (_surfaceA is null)
        {
            StatusText = "Brak mesh do teksturowania.";
            return;
        }
        await RunJobAsync("Tekstura orto", async (progress, ct) =>
        {
            progress.Report(0.2);
            string dir = ExportDir();
            string? ortho = null;
            if (EnsureProject(silent: true))
            {
                try
                {
                    DrawingDocument drawing = ProjectArchiveStore.ReadDrawing(_projectPath);
                    if (!string.IsNullOrWhiteSpace(drawing.Raster.FilePath) && File.Exists(drawing.Raster.FilePath))
                        ortho = drawing.Raster.FilePath;
                }
                catch { /* optional */ }
            }
            var tex = await Task.Run(() => MeshTextureLite.ExportTexturedObj(dir, _surfaceA!, ortho), ct)
                .ConfigureAwait(true);
            progress.Report(1);
            _surfaceA = tex.Model;
            SurfaceSummary = $"{_surfaceA.Name}: UV + {(_surfaceA.TexturePath is null ? "bez orto" : "orto")}";
            AppendLog(tex.Summary);
            if (EnsureProject(silent: true))
                SurfaceModelStore.Save(_projectPath, _surfaceA);
            StatusText = tex.Summary;
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task AiProposeAsync()
    {
        await RunJobAsync("AI propozycje", async (progress, ct) =>
        {
            PointCloudBuffer cloud = _lastCloud
                ?? await Task.Run(() => PointCloudBuffer.CreateSynthetic(60_000, kind: ScannerKind.Tls), ct)
                    .ConfigureAwait(true);
            _lastCloud = cloud;
            var result = await Task.Run(() =>
                AiModelingProposer.ProposeFromCloud(cloud, _surfaceA, progress, ct), ct).ConfigureAwait(true);
            _aiSet = result.Set;
            if (_surfaceA is not null)
                _aiSet.SurfaceId = _surfaceA.Id;
            RefreshAiList();
            if (EnsureProject(silent: true))
                AiProposalStore.Save(_projectPath, _aiSet);
            AiSummary = result.Summary;
            AppendLog(result.Summary);
            StatusText = result.Summary;
        }).ConfigureAwait(true);
    }

    [RelayCommand]
    private void AiAcceptSelected()
    {
        if (SelectedAiProposal is null || _aiSet is null)
        {
            StatusText = "Wybierz propozycję AI.";
            return;
        }
        AiModelingProposer.Accept(SelectedAiProposal);
        if (AiModelingProposer.ToSolid(SelectedAiProposal) is { } solid)
        {
            _bim.Solids.Add(solid);
            RefreshBimSummary();
        }
        if (SelectedAiProposal.Kind == AiProposalKind.LevelPlane)
        {
            _bim.Levels.Add(new BimLiteLevel
            {
                Name = SelectedAiProposal.Label,
                Elevation = SelectedAiProposal.ZMin
            });
            RefreshBimSummary();
        }
        if (SelectedAiProposal.Kind == AiProposalKind.Breakline && EnsureProject(silent: true)
            && SelectedAiProposal.Contour.Count >= 2)
        {
            try
            {
                DrawingDocument drawing = ProjectArchiveStore.ReadDrawing(_projectPath);
                drawing.Entities.Add(new DrawingEntity
                {
                    Kind = DrawingEntityKind.Polyline,
                    LayerId = drawing.ActiveLayerId,
                    ObjectCode = "AI_BREAKLINE",
                    Text = SelectedAiProposal.Label,
                    Vertices = SelectedAiProposal.Contour.Select(v => v.Clone()).ToList()
                });
                ProjectArchiveStore.SaveDrawing(_projectPath, drawing);
            }
            catch { /* best-effort */ }
        }
        PersistAiAndBim();
        RefreshAiList();
        StatusText = $"Accepted: {SelectedAiProposal.Label}";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void AiRejectSelected()
    {
        if (SelectedAiProposal is null || _aiSet is null)
        {
            StatusText = "Wybierz propozycję AI.";
            return;
        }
        AiModelingProposer.Reject(SelectedAiProposal);
        PersistAiAndBim();
        RefreshAiList();
        StatusText = $"Rejected: {SelectedAiProposal.Label}";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void AiPinSelected()
    {
        if (SelectedAiProposal is null || !EnsureProject()) return;
        ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
        AiModelingProposer.PinToProjectPoints(SelectedAiProposal, data.Points);
        PersistAiAndBim();
        RefreshAiList();
        StatusText = $"Pinned: {string.Join(',', SelectedAiProposal.PinnedPointNumbers)}";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void AiProvenanceReport()
    {
        if (_aiSet is null || _aiSet.Items.Count == 0)
        {
            StatusText = "Brak zestawu AI.";
            return;
        }
        string report = AiModelingProposer.BuildProvenanceReport(_aiSet);
        string path = Path.Combine(ExportDir(), "ai_modeling_provenance.txt");
        File.WriteAllText(path, report);
        AiSummary = $"Pending={_aiSet.Items.Count(i => i.Status == AiProposalStatus.Pending)} · " +
                    $"OK={_aiSet.Items.Count(i => i.Status == AiProposalStatus.Accepted)} · " +
                    $"NO={_aiSet.Items.Count(i => i.Status == AiProposalStatus.Rejected)} · " +
                    $"ED={_aiSet.Items.Count(i => i.Status == AiProposalStatus.Edited)}";
        StatusText = "Raport AI: " + path;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void RunSelectedAsBuiltTool()
    {
        if (SelectedAsBuiltToolIndex < 0 || SelectedAsBuiltToolIndex >= AsBuiltToolCatalog.Count)
        {
            StatusText = "Wybierz narzędzie as-built.";
            return;
        }
        var entry = AsBuiltToolCatalog.All[SelectedAsBuiltToolIndex];
        DrawingDocument? drawing = null;
        IReadOnlyList<SurveyPoint>? points = null;
        if (EnsureProject(silent: true))
        {
            try { drawing = ProjectArchiveStore.ReadDrawing(_projectPath); } catch { }
            try { points = ProjectArchiveStore.ReadArchive(_projectPath).Points; } catch { }
            try { _bim = BimLiteStore.Read(_projectPath); } catch { _bim = new BimLiteModel(); }
        }
        drawing ??= DrawingDocument.CreateDefault();
        points ??= Array.Empty<SurveyPoint>();

        var result = AsBuiltCadToolkit.Run(
            entry.Id, _bim, drawing, _surfaceA, _lastCloud, points, ExportDir());
        AsBuiltResult = $"{entry.Name}: {(result.Ok ? "OK" : "FAIL")} — {result.Message}";
        StatusText = AsBuiltResult;
        AppendLog(AsBuiltResult);
        RefreshBimSummary();
        if (EnsureProject(silent: true))
        {
            try
            {
                ProjectArchiveStore.SaveDrawing(_projectPath, drawing);
                BimLiteStore.Save(_projectPath, _bim);
            }
            catch (Exception ex)
            {
                AppendLog("Zapis as-built: " + ex.Message);
            }
        }
    }

    [RelayCommand]
    private void RunAllAsBuiltToolsSmoke()
    {
        string dir = Path.Combine(ExportDir(), "asbuilt_smoke");
        Directory.CreateDirectory(dir);
        var drawing = DrawingDocument.CreateDefault();
        var points = new SurveyPoint[]
        {
            new("1", "0", "0", "100", "G"),
            new("2", "40", "0", "101", "G"),
            new("3", "40", "30", "102", "G"),
            new("4", "0", "30", "100.5", "G"),
        };
        var surface = _surfaceA;
        if (surface is null || surface.Triangles.Count == 0)
        {
            var tin = TinSurfaceBuilder.FromSurveyPoints(points, "TIN as-built smoke");
            surface = tin.Model;
            _surfaceA = surface;
        }
        var cloud = _lastCloud ?? PointCloudBuffer.CreateSynthetic(20_000, kind: ScannerKind.Tls);
        _bim = new BimLiteModel { Name = "As-built smoke" };
        var results = AsBuiltCadToolkit.RunCatalogSmoke(_bim, drawing, surface, cloud, points, dir);
        int ok = results.Count(r => r.Ok);
        int fail = results.Count - ok;
        AsBuiltResult = $"As-built catalog: {ok}/{results.Count} OK" + (fail == 0 ? "" : $", FAIL={fail}");
        BimSummary = $"BIM-lite: levels={_bim.Levels.Count} solids={_bim.Solids.Count} blocks={_bim.BlockDefs.Count}/{_bim.BlockInserts.Count} grid={_bim.GridLines.Count}";
        StatusText = AsBuiltResult;
        AppendLog(AsBuiltResult);
        foreach (var r in results.Where(r => !r.Ok))
            AppendLog($"  FAIL {(int)r.Id}: {r.Message}");
        if (EnsureProject(silent: true))
        {
            try { BimLiteStore.Save(_projectPath, _bim); } catch { /* */ }
        }
    }

    partial void OnSelectedAiProposalChanged(AiModelingProposal? value)
    {
        if (value is not null)
            AiSummary = $"{value.Status} · {value.Kind} · {value.Label} · conf={value.Confidence:F2}";
    }

    private void RefreshAiList()
    {
        AiProposals.Clear();
        if (_aiSet is null) return;
        foreach (var p in _aiSet.Items)
            AiProposals.Add(p);
        AiSummary = _aiSet.GeneratorSummary +
                    $" · pending={_aiSet.Items.Count(i => i.Status == AiProposalStatus.Pending)}";
    }

    private void RefreshBimSummary()
    {
        BimSummary =
            $"BIM-lite: L={_bim.Levels.Count} solids={_bim.Solids.Count} grid={_bim.GridLines.Count} " +
            $"blk={_bim.BlockDefs.Count}/{_bim.BlockInserts.Count}" +
            (_bim.ProjectBasePoint is null ? "" : " · PBP") +
            (_bim.SurveyPoint is null ? "" : " · SP") +
            (_bim.SectionBox is null ? "" : " · clip");
    }

    private void PersistAiAndBim()
    {
        if (!EnsureProject(silent: true)) return;
        if (_aiSet is not null)
            AiProposalStore.Save(_projectPath, _aiSet);
        BimLiteStore.Save(_projectPath, _bim);
    }

    /// <summary>Hook z głównego VM po załadowaniu chmury.</summary>
    internal void RememberCloud(PointCloudBuffer cloud) => _lastCloud = cloud;
}
