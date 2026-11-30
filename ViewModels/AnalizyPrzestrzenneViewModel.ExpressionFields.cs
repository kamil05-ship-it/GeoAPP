using System;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Services.Analysis;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    private string _expressionText = "area_m2 > 0";
    public string ExpressionText
    {
        get => _expressionText;
        set => SetProperty(ref _expressionText, value ?? "");
    }

    private string _rasterExpression = "A*1";
    public string RasterExpression
    {
        get => _rasterExpression;
        set => SetProperty(ref _rasterExpression, value ?? "A*1");
    }

    private string _reclassRules = "0:1,5:2,10:3";
    public string ReclassRules
    {
        get => _reclassRules;
        set => SetProperty(ref _reclassRules, value ?? "");
    }

    public void RunFieldCalculator()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do field calculator."; return; }
            var r = FieldCalculatorService.ComputeAndStore(Document, InputLayer.Id);
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in r.Rows)
            {
                if (!string.IsNullOrEmpty(row.EntityId)) HighlightedEntityIds.Add(row.EntityId);
                if (!string.IsNullOrEmpty(row.ParcelId)) HighlightedParcelIds.Add(row.ParcelId);
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = r.Summary;
            StatusMessage = r.Summary;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Field calc: {ex.Message}"; }
    }

    public void RunSelectByExpression()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do wyrażenia."; return; }
            var r = ExpressionSelectService.Select(Document, InputLayer.Id, ExpressionText);
            Results.Clear();
            ClearHighlights();
            foreach (string id in r.EntityIds) HighlightedEntityIds.Add(id);
            foreach (AnalysisResultRow row in r.Rows)
            {
                if (!string.IsNullOrEmpty(row.ParcelId)) HighlightedParcelIds.Add(row.ParcelId);
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = r.Summary;
            StatusMessage = r.Summary;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Expression: {ex.Message}"; }
    }

    public void RunJoinByLocation()
    {
        try
        {
            if (InputLayer is null || OverlayLayer is null)
            {
                StatusMessage = "Join: warstwa docelowa (wejście) + join (overlay).";
                return;
            }

            var r = JoinByLocationService.Join(Document, InputLayer.Id, OverlayLayer.Id);
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in r.Rows)
            {
                if (!string.IsNullOrEmpty(row.EntityId)) HighlightedEntityIds.Add(row.EntityId);
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = r.Summary;
            StatusMessage = r.Summary;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Join: {ex.Message}"; }
    }

    public void RunZonalAdvanced()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę stref."; return; }
            HeightGrid dem = EnsureDem();
            var rows = ZonalAdvancedService.Compute(Document, InputLayer.Id, dem);
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in rows)
            {
                if (!string.IsNullOrEmpty(row.EntityId)) HighlightedEntityIds.Add(row.EntityId);
                if (!string.IsNullOrEmpty(row.ParcelId)) HighlightedParcelIds.Add(row.ParcelId);
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = $"Zonal++: {rows.Count} wskaźników.";
            StatusMessage = SummaryText;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Zonal++: {ex.Message}"; }
    }

    public void RunRasterCalc()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            _lastDem = RasterCalcService.Evaluate(dem, RasterExpression);
            ShowDemRows("Calc");
        }
        catch (Exception ex) { StatusMessage = $"Raster calc: {ex.Message}"; }
    }

    public void RunReclassify()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            _lastDem = RasterCalcService.Reclassify(dem, ReclassRules);
            ShowDemRows("Reclass");
        }
        catch (Exception ex) { StatusMessage = $"Reclassify: {ex.Message}"; }
    }

    public void RunClipRasterToMask()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Clip raster: wybierz warstwę maski (poligony)."; return; }
            HeightGrid dem = EnsureDem();
            // build binary mask grid from zones via zonal sampling extent — simple: re-use DEM then zero outside
            // MVP: create mask by sampling polygon coverage onto same grid
            var maskValues = new double[dem.Rows, dem.Columns];
            var maskHas = new bool[dem.Rows, dem.Columns];
            var zones = Document.Entities
                .Where(e => e.LayerId == InputLayer.Id &&
                            (e.Kind is Models.Drawing.DrawingEntityKind.Polygon or Models.Drawing.DrawingEntityKind.Rectangle) &&
                            e.Vertices.Count >= 3)
                .Select(e => e.Vertices)
                .Concat(Document.Parcels.Where(p => p.LayerId == InputLayer.Id && p.Vertices.Count >= 3).Select(p => p.Vertices))
                .ToList();
            if (zones.Count == 0) throw new InvalidOperationException("Maska nie zawiera poligonów.");

            for (int r = 0; r < dem.Rows; r++)
            for (int c = 0; c < dem.Columns; c++)
            {
                double x = dem.OriginX + c * dem.CellSize;
                double y = dem.OriginY + r * dem.CellSize;
                bool inside = zones.Any(z => Services.Drawing.DrawingGeometry.PointInPolygon(new Models.Drawing.MapVertex(x, y), z));
                maskValues[r, c] = inside ? 1 : 0;
                maskHas[r, c] = true;
            }

            var mask = new HeightGrid
            {
                OriginX = dem.OriginX, OriginY = dem.OriginY, CellSize = dem.CellSize,
                Columns = dem.Columns, Rows = dem.Rows, Values = maskValues, HasValue = maskHas,
                MinH = 0, MaxH = 1, Source = "mask"
            };
            _lastDem = RasterCalcService.ClipToMask(dem, mask);
            ShowDemRows("Clip");
        }
        catch (Exception ex) { StatusMessage = $"Clip raster: {ex.Message}"; }
    }

    public void RunDemQa()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            var report = DemQaReportService.Build(dem);
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in report.Rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = report.Summary;
            StatusMessage = report.Summary;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"DEM QA: {ex.Message}"; }
    }

    public void ExportDemQaPack(string directory)
    {
        try
        {
            HeightGrid dem = EnsureDem();
            var report = DemQaReportService.Build(dem);
            DemQaReportService.ExportCsvPack(directory, report, dem);
            string pdf = System.IO.Path.Combine(directory, "dem-qa-protocol.pdf");
            DemQaReportService.ExportProtocolPdf(pdf, report);
            StatusMessage = $"Zapisano pakiet QA: {directory}";
            SummaryText = StatusMessage;
        }
        catch (Exception ex) { StatusMessage = $"QA export: {ex.Message}"; }
    }
}
