using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Services.Analysis;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    private double _volumeBaseHeightMeters;
    public double VolumeBaseHeightMeters
    {
        get => _volumeBaseHeightMeters;
        set => SetProperty(ref _volumeBaseHeightMeters, value);
    }

    private double _profileStepMeters = 1.0;
    public double ProfileStepMeters
    {
        get => _profileStepMeters;
        set => SetProperty(ref _profileStepMeters, Math.Max(0.01, value));
    }

    private HeightGrid EnsureDem()
    {
        if (_lastDem is not null) return _lastDem;
        if (ProjectPoints.Count < 3)
            throw new InvalidOperationException("Brak DEM — zbuduj DEM/H lub zaimportuj raster (≥3 punkty z H).");
        _lastDem = DemHeightService.BuildIdwGrid(ProjectPoints.ToList());
        return _lastDem!;
    }

    public void RunSurfaceVolume()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            var report = SurfaceVolumeService.Compute(dem, VolumeBaseHeightMeters);
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in SurfaceVolumeService.ToResultRows(report))
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = report.Summary;
            StatusMessage = report.Summary;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Volume: {ex.Message}";
        }
    }

    public void RunElevationProfile()
    {
        try
        {
            if (InputLayer is null)
            {
                StatusMessage = "Wybierz warstwę z liniami / poliliniami do profilu.";
                return;
            }

            HeightGrid dem = EnsureDem();
            var result = ElevationProfileService.SampleAlongPolylines(
                Document, InputLayer.Id, dem, ProfileStepMeters);

            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in result.Rows)
            {
                if (!string.IsNullOrEmpty(row.EntityId))
                    HighlightedEntityIds.Add(row.EntityId);
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = result.Summary;
            StatusMessage = result.Summary;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Profil: {ex.Message}";
        }
    }

    public void RunHillshade()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            HeightGrid shade = SurfaceVolumeService.ComputeHillshade(dem);
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in SurfaceVolumeService.HillshadeSummary(shade))
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText =
                $"Hillshade: {shade.Columns}×{shade.Rows}, średnia {shade.MinH:F0}…{shade.MaxH:F0} (eksportuj DEM → ASC/TIF jako raster cieni).";
            StatusMessage = SummaryText;
            // keep shade available for export via last dem? store separately
            _lastHillshade = shade;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Hillshade: {ex.Message}";
        }
    }

    private HeightGrid? _lastHillshade;

    public void ExportDemRaster(string filePath, bool hillshade = false)
    {
        try
        {
            HeightGrid? grid = hillshade ? _lastHillshade : _lastDem;
            if (grid is null && !hillshade)
                grid = EnsureDem();
            if (grid is null)
                throw new InvalidOperationException("Brak rastra do eksportu — uruchom DEM/H lub Hillshade.");

            DemRasterIo.Export(grid, filePath);
            StatusMessage = $"Zapisano DEM: {filePath}";
            SummaryText = StatusMessage;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Eksport DEM: {ex.Message}";
        }
    }

    public void ImportDemRaster(string filePath)
    {
        try
        {
            _lastDem = DemRasterIo.Import(filePath);
            var rows = new List<AnalysisResultRow>();
            rows.AddRange(DemHeightService.GridSummary(_lastDem));
            rows.AddRange(DemHeightService.SlopeAspectSummary(_lastDem));

            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText =
                $"Import DEM: {_lastDem.Columns}×{_lastDem.Rows}, cell={_lastDem.CellSize:F2} m, " +
                $"H {_lastDem.MinH:F2}…{_lastDem.MaxH:F2} ({_lastDem.Source}).";
            StatusMessage = SummaryText;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Import DEM: {ex.Message}";
        }
    }
}
