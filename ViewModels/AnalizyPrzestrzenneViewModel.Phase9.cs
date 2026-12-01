using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Analysis;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    public void RunStockpileWizard()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            var r = Phase9WrapUpService.StockpileVolume(dem, "min");
            ApplyRowsOnly(SurfaceVolumeService.ToResultRows(r.Volume), r.Summary);
        }
        catch (Exception ex) { StatusMessage = $"Stockpile: {ex.Message}"; }
    }

    public void RunBuildingPad()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            if (InputLayer is null)
            {
                StatusMessage = "Pad: wybierz warstwę poligonu.";
                return;
            }

            var poly = Document.Entities
                .FirstOrDefault(e => e.LayerId == InputLayer.Id && e.Vertices.Count >= 3);
            if (poly is null)
            {
                StatusMessage = "Pad: brak poligonu na warstwie wejściowej.";
                return;
            }

            double z = (dem.MinH + dem.MaxH) * 0.5;
            if (!double.IsFinite(z)) z = MeanDemLocal(dem);
            var r = Phase9WrapUpService.BuildingPadCutFill(dem, poly.Vertices, z);
            ApplyRowsOnly(SurfaceVolumeService.ToResultRows(r.CutFill), r.Summary);
        }
        catch (Exception ex) { StatusMessage = $"Pad: {ex.Message}"; }
    }

    public void RunContoursFromDsmOneClick()
    {
        try
        {
            HeightGrid dem = EnsureDem();
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(
                Document, "ContoursDSM", GeoprocessingOp.Buffer);
            result.Name = "ContoursDSM";
            var r = Phase9WrapUpService.ContoursFromDsm(dem, interval: Math.Max(0.1, ContourIntervalMeters), result.Id);
            foreach (var pl in r.Polylines)
            {
                pl.LayerId = result.Id;
                Document.Entities.Add(pl);
            }

            DrawingLayer labels = AnalysisResultStore.EnsureResultLayer(
                Document, "ContourLabels", GeoprocessingOp.Buffer);
            labels.Name = "ContourLabels";
            int n = Phase9WrapUpService.AddContourLabels(Document, result.Id, labels.Id);
            StatusMessage = $"{r.Summary} · etykiety={n}";
            SummaryText = StatusMessage;
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"Contours DSM: {ex.Message}"; }
    }

    public void RunMapAtlas()
    {
        try
        {
            if (InputLayer is null)
            {
                StatusMessage = "Atlas: wybierz warstwę poligonów.";
                return;
            }

            var r = Phase9WrapUpService.BuildMapAtlasFromPolygons(Document, InputLayer.Id);
            var rows = new List<AnalysisResultRow>();
            int i = 0;
            foreach (var p in r.Pages)
            {
                rows.Add(new AnalysisResultRow
                {
                    Category = "Atlas",
                    Name = p.Name,
                    Value = (++i).ToString(),
                    Details = $"[{p.MinX:F1},{p.MinY:F1}]–[{p.MaxX:F1},{p.MaxY:F1}]"
                });
            }

            ApplyRowsOnly(rows, r.Summary);
        }
        catch (Exception ex) { StatusMessage = $"Atlas: {ex.Message}"; }
    }

    static double MeanDemLocal(HeightGrid g)
    {
        double s = 0;
        int n = 0;
        for (int r = 0; r < g.Rows; r++)
        for (int c = 0; c < g.Columns; c++)
            if (g.HasValue[r, c])
            {
                s += g.Values[r, c];
                n++;
            }

        return n == 0 ? 0 : s / n;
    }
}
