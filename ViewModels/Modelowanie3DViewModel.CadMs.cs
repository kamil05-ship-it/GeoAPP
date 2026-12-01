using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Services;
using GeoAPP.Services.Modeling;

namespace GeoAPP.ViewModels;

public partial class Modelowanie3DViewModel
{
    private CadMsModel _cadMs = new();

    public ObservableCollection<string> CadMsToolNames { get; } = new(
        CadMsToolCatalog.All.Select(e => $"{(int)e.Id:00}. {e.Name}"));

    [ObservableProperty] private string _cadMsSummary = "CAD/MS: pusto";
    [ObservableProperty] private string _cadMsResult = "";
    [ObservableProperty] private int _selectedCadMsToolIndex;

    private void LoadCadMsFromProject()
    {
        if (!EnsureProject(silent: true)) return;
        try
        {
            _cadMs = CadMsStore.Read(_projectPath);
            RefreshCadMsSummary();
        }
        catch
        {
            _cadMs = new CadMsModel();
        }
    }

    private void RefreshCadMsSummary()
    {
        CadMsSummary =
            $"CAD/MS: solids={_cadMs.Solids.Count}, stacje={_cadMs.Stations.Count}, " +
            $"XS={_cadMs.CrossSections.Count}, spots={_cadMs.Spots.Count}, " +
            $"levels={_cadMs.LevelStyles.Count}, last={_cadMs.LastTool}";
    }

    [RelayCommand]
    private void RunSelectedCadMsTool()
    {
        if (SelectedCadMsToolIndex < 0 || SelectedCadMsToolIndex >= CadMsToolCatalog.Count)
        {
            StatusText = "Wybierz narzędzie CAD/MS.";
            return;
        }

        DrawingDocument drawing = EnsureProject(silent: true)
            ? ProjectArchiveStore.ReadDrawing(_projectPath)
            : DrawingDocument.CreateDefault();
        IReadOnlyList<SurveyPoint> points = EnsureProject(silent: true)
            ? ProjectArchiveStore.ReadArchive(_projectPath).Points
            : [];

        var entry = CadMsToolCatalog.All[SelectedCadMsToolIndex];
        var result = CadMsToolkit.Run(entry.Id, _cadMs, drawing, _surfaceA, points);
        CadMsResult = $"{(int)result.Id:00} {entry.Name}: {(result.Ok ? "OK" : "FAIL")} — {result.Message}";
        StatusText = CadMsResult;
        AppendLog(CadMsResult);
        RefreshCadMsSummary();

        if (EnsureProject(silent: true))
        {
            try
            {
                ProjectArchiveStore.SaveDrawing(_projectPath, drawing);
                CadMsStore.Save(_projectPath, _cadMs);
            }
            catch (System.Exception ex)
            {
                AppendLog("CAD/MS save: " + ex.Message);
            }
        }
    }

    [RelayCommand]
    private void RunAllCadMsToolsSmoke()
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
            ]
        };

        var results = CadMsToolkit.RunCatalogSmoke(_cadMs, drawing, surface, points);
        int ok = results.Count(r => r.Ok);
        CadMsResult = $"CAD/MS smoke: {ok}/{results.Count}";
        foreach (var fail in results.Where(r => !r.Ok))
            AppendLog($"  FAIL {(int)fail.Id} {fail.Id}: {fail.Message}");
        StatusText = CadMsResult;
        AppendLog(CadMsResult);
        RefreshCadMsSummary();

        if (EnsureProject(silent: true))
        {
            try
            {
                ProjectArchiveStore.SaveDrawing(_projectPath, drawing);
                CadMsStore.Save(_projectPath, _cadMs);
            }
            catch (System.Exception ex)
            {
                AppendLog("CAD/MS save: " + ex.Message);
            }
        }
    }
}
