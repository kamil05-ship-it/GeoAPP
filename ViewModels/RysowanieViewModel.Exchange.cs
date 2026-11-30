using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Services;
using GeoAPP.Services.Exchange;
using GeoAPP.Services.Modeling;

namespace GeoAPP.ViewModels;

public partial class RysowanieViewModel
{
    public IReadOnlyList<string> ExchangeProfileOptions { get; } = ["road", "rail", "building"];
    private string _exchangeProfile = "road";
    public string ExchangeProfile
    {
        get => _exchangeProfile;
        set => SetProperty(ref _exchangeProfile, value ?? "road");
    }

    public string ExchangeSchemaVersion { get; } = "0.7.0";

    public void ImportLandXml(string path)
    {
        var imported = LandXmlExchange.Import(path);
        foreach (SurveyPoint p in imported.Points)
            if (!ProjectPoints.Any(x => x.Number == p.Number))
                ProjectPoints.Add(p);
        foreach (var par in imported.Parcels)
            Document.Parcels.Add(par);
        foreach (var ent in imported.Alignments)
            Document.Entities.Add(ent);
        if (imported.CrsNote.Length > 0)
            Document.CrsCode = imported.CrsNote.StartsWith("EPSG", StringComparison.OrdinalIgnoreCase)
                ? imported.CrsNote : "EPSG:" + imported.CrsNote;
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            ProjectArchiveStore.SavePoints(_projectPath, ProjectPoints.ToArray());
            foreach (var sm in imported.Surfaces)
                SurfaceModelStore.Save(_projectPath, sm);
            ProjectArchiveStore.SaveDrawing(_projectPath, Document);
        }
        MapInvalidated?.Invoke(this, EventArgs.Empty);
        StatusMessage = "LandXML: " + imported.Loss.Summary;
    }

    public void ExportLandXml(string path)
    {
        IReadOnlyList<GeoAPP.Models.Modeling.SurfaceModel> surfaces = [];
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            var idx = SurfaceModelStore.ReadIndex(_projectPath);
            surfaces = idx.Items.Select(i => SurfaceModelStore.Read(_projectPath, i.Id))
                .Where(m => m is not null).Cast<GeoAPP.Models.Modeling.SurfaceModel>().ToList();
        }
        LandXmlExchange.Export(path, ProjectPoints.ToList(), Document, surfaces, ExchangeProfile);
        StatusMessage = $"LandXML export ({ExchangeProfile}): {path}";
    }

    public void ImportIfcLite(string path)
    {
        var imported = IfcLiteExchange.Import(path);
        foreach (SurveyPoint p in imported.Points)
            if (!ProjectPoints.Any(x => x.Number == p.Number))
                ProjectPoints.Add(p);
        foreach (var e in imported.Entities)
            Document.Entities.Add(e);
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            ProjectArchiveStore.SavePoints(_projectPath, ProjectPoints.ToArray());
            ProjectArchiveStore.SaveDrawing(_projectPath, Document);
        }
        string crs = imported.CrsAnchorNote;
        if (!string.IsNullOrWhiteSpace(crs) && crs.Contains("EPSG", StringComparison.OrdinalIgnoreCase))
            Document.CrsCode = crs.Split(':', ' ').LastOrDefault(s => s.Any(char.IsDigit)) ?? Document.CrsCode;
        MapInvalidated?.Invoke(this, EventArgs.Empty);
        StatusMessage = "IFC-lite: " + imported.Loss.Summary + (crs.Length > 0 ? " · " + crs : "");
    }

    public void ExportIfcLite(string path) =>
        IfcLiteExchange.ExportPoints(path, ProjectPoints.ToList(), Document.CrsCode);

    public void ImportCityJson(string path)
    {
        var imported = CityJsonLiteExchange.Import(path);
        foreach (var b in imported.Buildings)
            Document.Entities.Add(b);
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
            ProjectArchiveStore.SaveDrawing(_projectPath, Document);
        MapInvalidated?.Invoke(this, EventArgs.Empty);
        StatusMessage = "CityJSON: " + imported.Loss.Summary;
    }

    public void ExportCityJson(string path)
    {
        CityJsonLiteExchange.Export(path, Document, lod: ExchangeProfile == "building" ? 1 : 0);
        StatusMessage = "CityJSON export: " + path;
    }
}