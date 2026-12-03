using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services;
using GeoAPP.Services.Modeling;

namespace GeoAPP.ViewModels;

public partial class Modelowanie3DViewModel
{
    private ObjectLibModel _objectLib = new();

    public ObservableCollection<string> ObjectLibToolNames { get; } = new(
        ObjectLibToolCatalog.All.Select(e => $"{(int)e.Id:00}. {e.Name}"));

    [ObservableProperty] private string _objectLibSummary = "ObjectLib: pusto";
    [ObservableProperty] private string _objectLibResult = "";
    [ObservableProperty] private int _selectedObjectLibToolIndex;

    private void LoadObjectLibFromProject()
    {
        if (!EnsureProject(silent: true)) return;
        try
        {
            _objectLib = ObjectLibStore.Read(_projectPath);
            RefreshObjectLibSummary();
        }
        catch
        {
            _objectLib = new ObjectLibModel();
        }
    }

    private void RefreshObjectLibSummary()
    {
        ObjectLibSummary =
            $"ObjectLib: tpl={_objectLib.Templates.Count}, inst={_objectLib.Instances.Count}, " +
            $"det={_objectLib.Detections.Count}, solids={_objectLib.Solids.Count}, " +
            $"LOD={_objectLib.LodTarget}, last={_objectLib.LastTool}";
    }

    private PointCloudBuffer? TryGetCloud()
    {
        try
        {
            var engine = GetEngine?.Invoke();
            return engine?.Cloud;
        }
        catch
        {
            return _epochRefCloud ?? _epochMovCloud;
        }
    }

    [RelayCommand]
    private void RunSelectedObjectLibTool()
    {
        if (SelectedObjectLibToolIndex < 0 || SelectedObjectLibToolIndex >= ObjectLibToolCatalog.Count)
        {
            StatusText = "Wybierz narzędzie ObjectLib / BIM / Auto.";
            return;
        }

        DrawingDocument drawing = EnsureProject(silent: true)
            ? ProjectArchiveStore.ReadDrawing(_projectPath)
            : DrawingDocument.CreateDefault();
        IReadOnlyList<SurveyPoint> points = EnsureProject(silent: true)
            ? ProjectArchiveStore.ReadArchive(_projectPath).Points
            : [];

        string workDir = EnsureProject(silent: true)
            ? Path.Combine(Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath(), "objectlib")
            : Path.Combine(Path.GetTempPath(), "geoapp_objectlib");
        Directory.CreateDirectory(workDir);

        var entry = ObjectLibToolCatalog.All[SelectedObjectLibToolIndex];
        var result = ObjectLibToolkit.Run(
            entry.Id, _objectLib, drawing, _surfaceA, TryGetCloud(), points, workDir);
        ObjectLibResult = $"{(int)result.Id:00} {entry.Name}: {(result.Ok ? "OK" : "FAIL")} — {result.Message}";
        StatusText = ObjectLibResult;
        AppendLog(ObjectLibResult);
        RefreshObjectLibSummary();

        if (EnsureProject(silent: true))
        {
            try
            {
                ProjectArchiveStore.SaveDrawing(_projectPath, drawing);
                ObjectLibStore.Save(_projectPath, _objectLib);
            }
            catch (Exception ex)
            {
                AppendLog("ObjectLib save: " + ex.Message);
            }
        }
    }

    [RelayCommand]
    private void RunAllObjectLibToolsSmoke()
    {
        DrawingDocument drawing = EnsureProject(silent: true)
            ? ProjectArchiveStore.ReadDrawing(_projectPath)
            : DrawingDocument.CreateDefault();
        IReadOnlyList<SurveyPoint> points = EnsureProject(silent: true)
            ? ProjectArchiveStore.ReadArchive(_projectPath).Points
            : new SurveyPoint[]
            {
                new("1", "0", "0", "100", "G"),
                new("2", "40", "0", "101", "G"),
                new("3", "40", "30", "102", "G")
            };

        SurfaceModel surface = _surfaceA ?? new SurfaceModel
        {
            Name = "demo",
            Vertices =
            [
                new TinVertex { X = 0, Y = 0, Z = 100 },
                new TinVertex { X = 40, Y = 0, Z = 101 },
                new TinVertex { X = 40, Y = 30, Z = 102 },
                new TinVertex { X = 0, Y = 30, Z = 100 }
            ],
            Triangles =
            [
                new TinTriangle { A = 0, B = 1, C = 2 },
                new TinTriangle { A = 0, B = 2, C = 3 }
            ]
        };

        var cloud = TryGetCloud() ?? PointCloudBuffer.CreateSynthetic(20_000, kind: ScannerKind.Tls);
        string workDir = Path.Combine(Path.GetTempPath(), "geoapp_objectlib_smoke_" + DateTime.Now.ToString("HHmmss"));
        Directory.CreateDirectory(workDir);

        var results = ObjectLibToolkit.RunCatalogSmoke(_objectLib, drawing, surface, cloud, points, workDir);
        int ok = results.Count(r => r.Ok);
        ObjectLibResult = $"ObjectLib smoke: {ok}/{results.Count}";
        foreach (var fail in results.Where(r => !r.Ok))
            AppendLog($"  FAIL {(int)fail.Id} {fail.Id}: {fail.Message}");
        StatusText = ObjectLibResult;
        AppendLog(ObjectLibResult);
        RefreshObjectLibSummary();

        if (EnsureProject(silent: true))
        {
            try
            {
                ProjectArchiveStore.SaveDrawing(_projectPath, drawing);
                ObjectLibStore.Save(_projectPath, _objectLib);
            }
            catch (Exception ex)
            {
                AppendLog("ObjectLib save: " + ex.Message);
            }
        }
    }
}
