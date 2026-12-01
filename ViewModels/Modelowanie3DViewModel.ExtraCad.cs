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
    private ExtraCadModel _extraCad = new();

    public ObservableCollection<string> ExtraCadToolNames { get; } = new(
        ExtraCadToolCatalog.All.Select(e => $"{(int)e.Id:00}. {e.Name}"));

    [ObservableProperty] private string _extraCadSummary = "Extra CAD: pusto";
    [ObservableProperty] private string _extraCadResult = "";
    [ObservableProperty] private int _selectedExtraCadToolIndex;

    private void LoadExtraCadFromProject()
    {
        if (!EnsureProject(silent: true)) return;
        try
        {
            _extraCad = ExtraCadStore.Read(_projectPath);
            RefreshExtraCadSummary();
        }
        catch
        {
            _extraCad = new ExtraCadModel();
        }
    }

    private void RefreshExtraCadSummary()
    {
        ExtraCadSummary =
            $"Extra CAD: dims={_extraCad.Dimensions.Count}, solids={_extraCad.Solids.Count}, " +
            $"blocks={_extraCad.BlockInserts.Count}, FP={_extraCad.FloorPlans.Count}, " +
            $"snap={_extraCad.LastSnapKind}";
    }

    [RelayCommand]
    private void RunSelectedExtraCadTool()
    {
        if (SelectedExtraCadToolIndex < 0 || SelectedExtraCadToolIndex >= ExtraCadToolCatalog.Count)
        {
            StatusText = "Wybierz narzędzie Extra CAD.";
            return;
        }

        DrawingDocument drawing = EnsureProject(silent: true)
            ? ProjectArchiveStore.ReadDrawing(_projectPath)
            : DrawingDocument.CreateDefault();
        IReadOnlyList<SurveyPoint> points = EnsureProject(silent: true)
            ? ProjectArchiveStore.ReadArchive(_projectPath).Points
            : [];

        var entry = ExtraCadToolCatalog.All[SelectedExtraCadToolIndex];
        var result = ExtraCadToolkit.Run(entry.Id, _extraCad, drawing, _surfaceA, points);
        ExtraCadResult = $"{(int)result.Id:00} {entry.Name}: {(result.Ok ? "OK" : "FAIL")} — {result.Message}";
        StatusText = ExtraCadResult;
        AppendLog(ExtraCadResult);
        RefreshExtraCadSummary();

        if (EnsureProject(silent: true))
        {
            try
            {
                ProjectArchiveStore.SaveDrawing(_projectPath, drawing);
                ExtraCadStore.Save(_projectPath, _extraCad);
            }
            catch (System.Exception ex)
            {
                AppendLog("Extra CAD save: " + ex.Message);
            }
        }
    }

    [RelayCommand]
    private void RunAllExtraCadToolsSmoke()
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

        var results = ExtraCadToolkit.RunCatalogSmoke(_extraCad, drawing, surface, points);
        int ok = results.Count(r => r.Ok);
        ExtraCadResult = $"Extra CAD smoke: {ok}/{results.Count}";
        foreach (var fail in results.Where(r => !r.Ok))
            AppendLog($"  FAIL {(int)fail.Id} {fail.Id}: {fail.Message}");
        StatusText = ExtraCadResult;
        AppendLog(ExtraCadResult);
        RefreshExtraCadSummary();

        if (EnsureProject(silent: true))
        {
            try
            {
                ProjectArchiveStore.SaveDrawing(_projectPath, drawing);
                ExtraCadStore.Save(_projectPath, _extraCad);
            }
            catch (System.Exception ex)
            {
                AppendLog("Extra CAD save: " + ex.Message);
            }
        }
    }
}
