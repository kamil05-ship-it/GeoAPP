using System;
using System.IO;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Services;
using GeoAPP.Services.Exchange;

namespace GeoAPP.ViewModels;

public partial class RysowanieViewModel
{
    public void ImportTurboMap(string path)
    {
        var imported = TurboMapExchange.Import(path);

        if (imported.Kind == TurboMapExchange.DetectedKind.NativeKcdUnsupported)
        {
            StatusMessage = "TurboMAP: " + string.Join("; ", imported.Loss.Skipped);
            return;
        }

        foreach (SurveyPoint p in imported.Points)
        {
            if (!ProjectPoints.Any(x => x.Number == p.Number))
                ProjectPoints.Add(p);
        }

        foreach (DrawingLayer layer in imported.Layers)
        {
            if (Document.Layers.Any(l => l.Id == layer.Id ||
                                         string.Equals(l.Name, layer.Name, StringComparison.OrdinalIgnoreCase)))
                continue;
            Document.Layers.Add(layer);
        }

        string fallbackLayerId = Document.ActiveLayerId;
        if (string.IsNullOrWhiteSpace(fallbackLayerId))
            fallbackLayerId = Document.Layers.FirstOrDefault(l => l.AllowsFreeGeometry)?.Id
                              ?? Document.Layers.FirstOrDefault()?.Id
                              ?? "";

        foreach (DrawingEntity e in imported.Entities)
        {
            if (string.IsNullOrWhiteSpace(e.LayerId) ||
                Document.Layers.All(l => l.Id != e.LayerId))
                e.LayerId = fallbackLayerId;
            Document.Entities.Add(e);
        }

        foreach (DrawingParcel par in imported.Parcels)
            Document.Parcels.Add(par);

        if (!string.IsNullOrWhiteSpace(imported.CrsCode))
            Document.CrsCode = imported.CrsCode.StartsWith("EPSG", StringComparison.OrdinalIgnoreCase)
                ? imported.CrsCode
                : "EPSG:" + imported.CrsCode.Trim();

        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            ProjectArchiveStore.SavePoints(_projectPath, ProjectPoints.ToArray());
            ProjectArchiveStore.SaveDrawing(_projectPath, Document);
        }

        MapInvalidated?.Invoke(this, EventArgs.Empty);
        string note = string.IsNullOrWhiteSpace(imported.FormatNote) ? "" : " · " + imported.FormatNote;
        StatusMessage = "TurboMAP: " + imported.Loss.Summary + note;
    }

    public void ExportTurboMap(string path)
    {
        TurboMapExchange.Export(path, ProjectPoints.ToList(), Document, alsoWriteCompanionPikiety: true);
        string companion = Path.ChangeExtension(path, ".txt");
        bool wroteTxt = !string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase)
                        && File.Exists(companion);
        StatusMessage = wroteTxt
            ? $"TurboMAP eksport: {path} + pikiety {Path.GetFileName(companion)}"
            : $"TurboMAP eksport: {path}";
    }
}
