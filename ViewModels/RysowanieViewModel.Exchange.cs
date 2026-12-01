using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Exchange;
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

    public string ExchangeSchemaVersion { get; } = "0.7.8";

    private BimLiteDocument _bimLite = new();
    public BimLiteDocument BimLite => _bimLite;

    public string BimLiteSummary
    {
        get
        {
            var a = _bimLite.Anchors;
            string survey = a.HasSurveyPoint ? "Survey✓" : "Survey–";
            string pbp = a.HasProjectBase ? "PBP✓" : "PBP–";
            return $"BIM-lite: L={_bimLite.Levels.Count} S={_bimLite.Solids.Count} R={_bimLite.Rooms.Count} · {survey}/{pbp} · {_bimLite.Anchors.CrsCode}";
        }
    }

    private void LoadBimLiteFromProject()
    {
        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath)) return;
        try { _bimLite = Services.Exchange.BimLiteStore.Read(_projectPath); }
        catch { _bimLite = new BimLiteDocument(); }
        OnPropertyChanged(nameof(BimLiteSummary));
    }

    private void PersistBimLite()
    {
        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath)) return;
        Services.Exchange.BimLiteStore.Save(_projectPath, _bimLite);
        OnPropertyChanged(nameof(BimLiteSummary));
    }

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

        MergeAnchors(imported.Anchors);

        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            ProjectArchiveStore.SavePoints(_projectPath, ProjectPoints.ToArray());
            foreach (var sm in imported.Surfaces)
                SurfaceModelStore.Save(_projectPath, sm);
            ProjectArchiveStore.SaveDrawing(_projectPath, Document);
            PersistBimLite();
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
        LandXmlExchange.Export(path, ProjectPoints.ToList(), Document, surfaces, ExchangeProfile, _bimLite.Anchors);
        StatusMessage = $"LandXML export ({ExchangeProfile}): {path}";
    }

    public void ImportIfcLite(string path)
    {
        var imported = IfcLiteExchange.Import(path);
        ApplyIfcImport(imported, relink: false);
    }

    public void RelinkIfcLite(string path)
    {
        var imported = IfcLiteExchange.Relink(path, _bimLite);
        ApplyIfcImport(imported, relink: true);
    }

    private void ApplyIfcImport(IfcLiteExchange.ImportResult imported, bool relink)
    {
        foreach (SurveyPoint p in imported.Points)
            if (!ProjectPoints.Any(x => x.Number == p.Number))
                ProjectPoints.Add(p);
        foreach (var e in imported.Entities)
            Document.Entities.Add(e);

        _bimLite.Levels = imported.Bim.Levels;
        _bimLite.Solids = imported.Bim.Solids;
        _bimLite.Rooms = imported.Bim.Rooms;
        _bimLite.IfcLink = imported.Bim.IfcLink;
        MergeAnchors(imported.Bim.Anchors);

        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            ProjectArchiveStore.SavePoints(_projectPath, ProjectPoints.ToArray());
            ProjectArchiveStore.SaveDrawing(_projectPath, Document);
            PersistBimLite();
        }
        string crs = imported.CrsAnchorNote;
        if (!string.IsNullOrWhiteSpace(crs) && crs.Contains("EPSG", StringComparison.OrdinalIgnoreCase))
        {
            string? code = crs.Split(':', ' ').LastOrDefault(s => s.Any(char.IsDigit));
            if (!string.IsNullOrWhiteSpace(code))
                Document.CrsCode = code.StartsWith("EPSG", StringComparison.OrdinalIgnoreCase) ? code : "EPSG:" + code;
        }
        MapInvalidated?.Invoke(this, EventArgs.Empty);
        StatusMessage = (relink ? "IFC re-link: " : "IFC-lite: ") + imported.Loss.Summary +
                        $" · L={_bimLite.Levels.Count} S={_bimLite.Solids.Count}" +
                        (crs.Length > 0 ? " · " + crs : "");
        OnPropertyChanged(nameof(BimLiteSummary));
    }

    public void ExportIfcLite(string path) =>
        IfcLiteExchange.ExportModel(path, _bimLite, ProjectPoints.ToList(), Document.CrsCode);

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

    public void SetSurveyPoint(double e, double n, double h)
    {
        _bimLite.Anchors.HasSurveyPoint = true;
        _bimLite.Anchors.SurveyEast = e;
        _bimLite.Anchors.SurveyNorth = n;
        _bimLite.Anchors.SurveyHeight = h;
        _bimLite.Anchors.CrsCode = Document.CrsCode;
        PersistBimLite();
        StatusMessage = $"Survey Point: E={e:F3} N={n:F3} H={h:F3}";
        OnPropertyChanged(nameof(BimLiteSummary));
    }

    public void SetProjectBasePoint(double e, double n, double h, double angleDeg = 0)
    {
        _bimLite.Anchors.HasProjectBase = true;
        _bimLite.Anchors.ProjectBaseEast = e;
        _bimLite.Anchors.ProjectBaseNorth = n;
        _bimLite.Anchors.ProjectBaseHeight = h;
        _bimLite.Anchors.ProjectBaseAngleDeg = angleDeg;
        _bimLite.Anchors.CrsCode = Document.CrsCode;
        PersistBimLite();
        StatusMessage = $"Project Base: E={e:F3} N={n:F3} H={h:F3} ∠{angleDeg:F4}°";
        OnPropertyChanged(nameof(BimLiteSummary));
    }

    public void AddBimLevel(string name, double elevation)
    {
        _bimLite.Levels.Add(new BimLevel { Name = name, Elevation = elevation });
        PersistBimLite();
        StatusMessage = $"Level „{name}” @ {elevation:F3}";
        OnPropertyChanged(nameof(BimLiteSummary));
    }

    public void ExtrudeSelectedFootprint(double height)
    {
        var poly = Document.Entities.LastOrDefault(e =>
            e.IsSelected && e.Vertices.Count >= 3 &&
            e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle);
        poly ??= Document.Entities.LastOrDefault(e =>
            e.Vertices.Count >= 3 &&
            e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle);
        if (poly is null)
        {
            StatusMessage = "Brak poligonu do extrude.";
            return;
        }
        BimLevel? level = _bimLite.Levels.OrderBy(l => l.Elevation).FirstOrDefault();
        double bottom = level?.Elevation ?? 0;
        var solid = BimSolidBuilder.ExtrudeFootprint(poly.Vertices, bottom, bottom + height, poly.Text ?? "Extrusion", level?.Id);
        _bimLite.Solids.Add(solid);
        PersistBimLite();
        StatusMessage = $"Extrude „{solid.Name}”: V={solid.Volume():F2} m³";
        OnPropertyChanged(nameof(BimLiteSummary));
    }

    public void ExportAsBuiltPackage(string folderPath, bool zip = true)
    {
        IReadOnlyList<GeoAPP.Models.Modeling.SurfaceModel> surfaces = [];
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            var idx = SurfaceModelStore.ReadIndex(_projectPath);
            surfaces = idx.Items.Select(i => SurfaceModelStore.Read(_projectPath, i.Id))
                .Where(m => m is not null).Cast<GeoAPP.Models.Modeling.SurfaceModel>().ToList();
        }
        var pkg = AsBuiltPackageExporter.Export(
            folderPath, _bimLite, ProjectPoints.ToList(), Document, surfaces, zip, ExchangeProfile);
        StatusMessage = $"As-built package: {pkg.Files.Count} plików" +
                        (pkg.ZipPath is null ? "" : $" + ZIP {Path.GetFileName(pkg.ZipPath)}");
    }

    public void ImportDxfModel(string path)
    {
        var imported = DxfModelBridge.Import(path);
        foreach (var fp in imported.Footprints)
            Document.Entities.Add(fp);
        if (imported.Surface is not null && !string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
            SurfaceModelStore.Save(_projectPath, imported.Surface);
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
            ProjectArchiveStore.SaveDrawing(_projectPath, Document);
        MapInvalidated?.Invoke(this, EventArgs.Empty);
        StatusMessage = imported.Surface is null
            ? "DXF↔model: " + string.Join("; ", imported.Warnings)
            : $"DXF↔model: TIN {imported.Surface.Triangles.Count} faces, FP={imported.Footprints.Count}";
    }

    public void ExportDxfModel(string path)
    {
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            var idx = SurfaceModelStore.ReadIndex(_projectPath);
            var latest = idx.Items.OrderByDescending(i => i.UpdatedAt).FirstOrDefault();
            if (latest is not null)
            {
                var sm = SurfaceModelStore.Read(_projectPath, latest.Id);
                if (sm is not null)
                {
                    DxfModelBridge.ExportTin(path, sm);
                    StatusMessage = "DXF TIN: " + path;
                    return;
                }
            }
        }
        if (_bimLite.Solids.Count > 0)
        {
            DxfModelBridge.ExportSolids(path, _bimLite.Solids);
            StatusMessage = "DXF solids: " + path;
            return;
        }
        StatusMessage = "Brak TIN/brył do eksportu DXF↔model.";
    }

    public string BuildQuantityScheduleText() =>
        QuantityScheduleService.ToTextReport(_bimLite);

    private void MergeAnchors(CrsAnchorSet src)
    {
        if (!string.IsNullOrWhiteSpace(src.CrsCode))
            _bimLite.Anchors.CrsCode = src.CrsCode;
        if (!string.IsNullOrWhiteSpace(src.HeightSystem))
            _bimLite.Anchors.HeightSystem = src.HeightSystem;
        if (src.HasSurveyPoint)
        {
            _bimLite.Anchors.HasSurveyPoint = true;
            _bimLite.Anchors.SurveyEast = src.SurveyEast;
            _bimLite.Anchors.SurveyNorth = src.SurveyNorth;
            _bimLite.Anchors.SurveyHeight = src.SurveyHeight;
        }
        if (src.HasProjectBase)
        {
            _bimLite.Anchors.HasProjectBase = true;
            _bimLite.Anchors.ProjectBaseEast = src.ProjectBaseEast;
            _bimLite.Anchors.ProjectBaseNorth = src.ProjectBaseNorth;
            _bimLite.Anchors.ProjectBaseHeight = src.ProjectBaseHeight;
            _bimLite.Anchors.ProjectBaseAngleDeg = src.ProjectBaseAngleDeg;
        }
    }
}
