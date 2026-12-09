using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class RysowanieViewModel
{
    public ObservableCollection<CadGmlLayerMapping> CadGmlMappings { get; } = new();

    public ObservableCollection<string> CadGmlPresetNames { get; } = new();

    public IReadOnlyList<string> CadGmlObjectCodeOptions { get; } =
        new[] { "" }.Concat(
                GmlObjectCatalog.All
                    .OrderBy(o => o.Database.ToString(), StringComparer.Ordinal)
                    .ThenBy(o => o.Code, StringComparer.OrdinalIgnoreCase)
                    .Select(o => o.Code))
            .ToList();

    private string _cadGmlSourcePath = "";
    public string CadGmlSourcePath
    {
        get => _cadGmlSourcePath;
        set => SetProperty(ref _cadGmlSourcePath, value ?? "");
    }

    private string _cadGmlPresetName = "domyślny";
    public string CadGmlPresetName
    {
        get => _cadGmlPresetName;
        set => SetProperty(ref _cadGmlPresetName, value ?? "domyślny");
    }

    private string _cadGmlInspectSummary = "Wczytaj DWG/DXF — heurystyki zaproponują mapowanie GML.";
    public string CadGmlInspectSummary
    {
        get => _cadGmlInspectSummary;
        set => SetProperty(ref _cadGmlInspectSummary, value ?? "");
    }

    public void RefreshCadGmlPresetNames()
    {
        CadGmlPresetNames.Clear();
        foreach (CadGmlMappingPreset p in CadGmlMappingPresetStore.LoadAll())
            CadGmlPresetNames.Add(p.Name);
        if (CadGmlPresetNames.Count == 0)
            CadGmlPresetNames.Add("domyślny");
    }

    /// <summary>Krok 1: wczytaj CAD, auto-detect warstw, wypełnij review UI.</summary>
    public void LoadCadForGmlReview(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Brak pliku CAD.", path);

        CadGmlSourcePath = path;
        (List<string> layers, int hatchCount) = CadToGmlOsrodekService.InspectCad(path);
        List<CadGmlLayerMapping> proposed =
            CadGmlLayerHeuristics.ProposeWithPreset(layers, CadGmlMappingPresetStore.Find(CadGmlPresetName));

        CadGmlMappings.Clear();
        foreach (CadGmlLayerMapping row in proposed)
            CadGmlMappings.Add(row);

        int auto = proposed.Count(r => r.Confidence >= 0.7 && !string.IsNullOrWhiteSpace(r.GmlObjectCode));
        CadGmlInspectSummary =
            $"{Path.GetFileName(path)}: {layers.Count} warstw, HATCH={hatchCount}, auto-GML≈{auto}. Sprawdź mapowanie poniżej.";
        StatusMessage = CadGmlInspectSummary;
        RefreshCadGmlPresetNames();
    }

    public void ApplyHeuristicsAgain()
    {
        if (CadGmlMappings.Count == 0)
        {
            StatusMessage = "Najpierw wczytaj plik CAD.";
            return;
        }

        var layers = CadGmlMappings.Select(m => m.SourceLayer).ToList();
        List<CadGmlLayerMapping> proposed = CadGmlLayerHeuristics.ProposeAll(layers);
        CadGmlMappings.Clear();
        foreach (CadGmlLayerMapping row in proposed)
            CadGmlMappings.Add(row);
        StatusMessage = "Przywrócono propozycje (keywords/fragmenty + fuzzy, bez presetu).";
    }

    public string EnsureCadGmlKeywordsFile()
    {
        string path = CadGmlKeywordCatalog.EnsureUserEditableCopy();
        StatusMessage = "Edytowalny katalog keywords: " + path;
        return path;
    }

    public void SaveCadGmlPreset()
    {
        var preset = CadGmlMappingPresetStore.FromRows(CadGmlPresetName, CadGmlMappings);
        CadGmlMappingPresetStore.Save(preset);
        RefreshCadGmlPresetNames();
        StatusMessage = $"Zapisano preset CAD→GML: {preset.Name} ({preset.Rows.Count} warstw).";
    }

    public void LoadCadGmlPreset()
    {
        CadGmlMappingPreset? preset = CadGmlMappingPresetStore.Find(CadGmlPresetName);
        if (preset is null)
        {
            StatusMessage = $"Brak presetu „{CadGmlPresetName}”.";
            return;
        }

        if (CadGmlMappings.Count == 0)
        {
            foreach (CadGmlLayerMapping row in preset.Rows)
                CadGmlMappings.Add(row);
        }
        else
        {
            var layers = CadGmlMappings.Select(m => m.SourceLayer).ToList();
            List<CadGmlLayerMapping> merged = CadGmlLayerHeuristics.ProposeWithPreset(layers, preset);
            CadGmlMappings.Clear();
            foreach (CadGmlLayerMapping row in merged)
                CadGmlMappings.Add(row);
        }

        StatusMessage = $"Wczytano preset: {preset.Name}.";
    }

    /// <summary>Krok 2: zatwierdź mapowanie — import do rysunku + paczka ośrodka.</summary>
    public void ApplyCadGmlToOsrodek(string outputDirectory)
    {
        if (string.IsNullOrWhiteSpace(CadGmlSourcePath) || !File.Exists(CadGmlSourcePath))
            throw new InvalidOperationException("Najpierw wczytaj plik CAD do przeglądu mapowania.");
        if (CadGmlMappings.Count == 0)
            throw new InvalidOperationException("Brak wierszy mapowania.");

        PushUndo();
        var result = CadToGmlOsrodekService.ImportAndBuild(
            CadGmlSourcePath,
            Document,
            CadGmlMappings.ToList(),
            ProjectPoints.ToList(),
            outputDirectory: outputDirectory,
            projectTitle: string.IsNullOrWhiteSpace(PlotTitle)
                ? Path.GetFileNameWithoutExtension(CadGmlSourcePath)
                : PlotTitle,
            officeId: SelectedOffice?.Id,
            dxfVersion: SelectedCadExportVersion.Version,
            mergeIntoDrawing: true);

        RebuildLayerItems();
        FitToContent();
        SaveDrawing();
        StatusMessage = result.Summary;
        RequestMapInvalidate();
    }

    /// <summary>Tylko import szafur (HATCH) z DXF/DWG do warstwy Szafury — bez GML.</summary>
    public void ImportHatchesFromCad(string path)
    {
        using var fs = File.OpenRead(path);
        bool isDwg = path.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase);
        (List<DrawingEntity> entities, _) = DrawingDxfExchange.Import(fs, isDwg, mappings: null, importHatches: true);
        var hatches = entities.Where(e =>
            e.Attributes.GetValueOrDefault("fromCadHatch") == "1" ||
            DrawingSzafurService.IsSzafur(e)).ToList();
        if (hatches.Count == 0)
        {
            StatusMessage = "Brak obiektów HATCH w pliku CAD.";
            return;
        }

        PushUndo();
        if (!Document.Layers.Any(l => l.Name.Equals("Szafury", StringComparison.OrdinalIgnoreCase)))
        {
            Document.Layers.Add(new DrawingLayer
            {
                Name = "Szafury",
                GeometryKind = DrawingGeometryKind.Area,
                DrawOrder = 14,
                GmlDatabase = GmlDatabaseKind.Custom,
                AllowsFreeGeometry = true,
                GroupId = "szkic",
                GroupName = "Warstwy własne",
                Style = new DrawingStyle
                {
                    StrokeColor = "#90A4AE",
                    StrokeWidth = 1.4,
                    FillColor = "#3390A4AE",
                    FillEnabled = true
                }
            });
        }

        string layerId = Document.Layers.First(l =>
            l.Name.Equals("Szafury", StringComparison.OrdinalIgnoreCase)).Id;
        foreach (DrawingEntity e in hatches)
            e.LayerId = layerId;
        Document.Entities.AddRange(hatches);
        RebuildLayerItems();
        FitToContent();
        StatusMessage = $"Import szafur z CAD: {hatches.Count} HATCH → warstwa Szafury.";
        RequestMapInvalidate();
    }
}
