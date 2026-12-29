using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Ekw;
using GeoAPP.ViewModels;
using GeoAPP.Views.Dialogs;

namespace GeoAPP.Views;

public partial class RysowanieView : UserControl
{
    public RysowanieView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => WireCapture();
        Loaded += (_, _) => WireCapture();
    }

    private RysowanieViewModel? Vm => DataContext as RysowanieViewModel;

    private void WireCapture()
    {
        if (Vm is null) return;
        Vm.CaptureMapBitmap = () =>
        {
            if (MapCanvas.Bounds.Width < 2 || MapCanvas.Bounds.Height < 2)
                return null;
            var size = new PixelSize(Math.Max(1, (int)MapCanvas.Bounds.Width), Math.Max(1, (int)MapCanvas.Bounds.Height));
            var rtb = new RenderTargetBitmap(size, new Vector(96, 96));
            rtb.Render(MapCanvas);
            return rtb;
        };
        Vm.PromptGmlDrawFinishAsync = PromptGmlDrawFinishAsync;
    }

    private async Task<IReadOnlyDictionary<string, string>?> PromptGmlDrawFinishAsync(
        DrawingEntity draft,
        GmlObjectDefinition? def)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
            return null;

        string label = def is null
            ? (string.IsNullOrWhiteSpace(draft.ObjectCode) ? draft.Kind.ToString() : draft.ObjectCode)
            : $"{def.ShortLabel} [{def.Code}]";

        var confirm = new GmlSaveConfirmDialog(
            $"Zakończyć rysowanie i zapisać obiekt „{label}”?");
        bool? save = await confirm.ShowDialog<bool?>(owner);
        if (save != true)
            return null;

        Dictionary<string, string> seed = new(StringComparer.OrdinalIgnoreCase);
        if (def is not null)
        {
            foreach ((string k, string v) in def.DefaultAttributes)
                seed[k] = v;
        }
        else
        {
            foreach ((string k, string v) in draft.Attributes)
                seed[k] = v;
        }

        if (!seed.ContainsKey("kodObiektu") && def is not null)
            seed["kodObiektu"] = def.Code;

        var attrsDlg = new GmlObjectAttributesDialog($"Atrybuty: {label}", seed);
        bool? ok = await attrsDlg.ShowDialog<bool?>(owner);
        if (ok != true)
            return null;

        return attrsDlg.GetAttributes();
    }

    private void GmlCategory_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || sender is not Button { DataContext: GmlObjectCategory cat }) return;
        Vm.SelectGmlCategory(cat);
    }

    private void GmlObject_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || sender is not Button { DataContext: GmlObjectDefinition def }) return;
        Vm.SelectGmlObject(def);
    }

    private async void EditSelectedGmlAttributes_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        DrawingEntity? entity = Vm.Document.Entities.FirstOrDefault(ent => ent.IsSelected);
        if (entity is null)
        {
            ShowStatus("Zaznacz obiekt GML do edycji atrybutów.");
            return;
        }

        var seed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string k, string v) in entity.Attributes)
            seed[k] = v;
        if (!string.IsNullOrWhiteSpace(entity.ObjectCode) && !seed.ContainsKey("kodObiektu"))
            seed["kodObiektu"] = entity.ObjectCode;

        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            ShowStatus("Brak okna nadrzędnego do dialogu atrybutów.");
            return;
        }

        var dlg = new GmlObjectAttributesDialog(
            $"Edycja atrybutów [{entity.ObjectCode}]", seed);
        bool? ok = await dlg.ShowDialog<bool?>(owner);
        if (ok != true) return;

        if (!Vm.ApplyGmlAttributeEdits(entity, dlg.GetAttributes()))
            ShowStatus("Zaznaczony obiekt nie jest obiektem bazy GML.");
    }

    private void ToolSelect_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Select);
    private void ToolPan_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Pan);
    private void ToolLine_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Line);
    private void ToolPolyline_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Polyline);
    private void ToolArc3_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Arc3Point);
    private void ToolArcCenter_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.ArcCenter);
    private void ToolCircle_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Circle);
    private void ToolRect_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Rectangle);
    private void ToolPolygon_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Polygon);
    private void ToolText_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Text);
    private void ToolDim_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Dimension);
    private void ToolDimAngle_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.DimensionAngle);
    private void ToolParcel_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Parcel);
    private void ParcelReportAnalizy_Click(object? sender, RoutedEventArgs e) => Vm?.OpenAnalizyParcelReport();
    private void ToolOffset_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Offset);
    private void ToolSymbol_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Symbol);
    private void ToolSzafur_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.Szafur);
    private void ToolEditSzafur_Click(object? sender, RoutedEventArgs e) => Vm?.SetTool(MapToolMode.EditSzafurShape);

    private void ApplySzafur_Click(object? sender, RoutedEventArgs e) => Vm?.ApplySzafurToSelected();
    private void ClearSzafur_Click(object? sender, RoutedEventArgs e) => Vm?.ClearSzafurOnSelected();

    private async void AutoMap_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        try
        {
            string? dir = await PickFolderAsync("Wybierz katalog na mapę z projektu");
            if (string.IsNullOrWhiteSpace(dir)) return;
            Vm.CreateAutoMapFromProject(dir);
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message);
        }
    }

    private async void CadGmlLoad_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["dxf", "dwg"], "CAD → GML (przegląd mapowania)");
        if (path is null) return;
        try { Vm.LoadCadForGmlReview(path); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private void CadGmlSavePreset_Click(object? sender, RoutedEventArgs e)
    {
        try { Vm?.SaveCadGmlPreset(); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private void CadGmlLoadPreset_Click(object? sender, RoutedEventArgs e)
    {
        try { Vm?.LoadCadGmlPreset(); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private void CadGmlHeuristics_Click(object? sender, RoutedEventArgs e) =>
        Vm?.ApplyHeuristicsAgain();

    private void CadGmlKeywords_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string path = Vm?.EnsureCadGmlKeywordsFile() ?? "";
            ShowStatus("Keywords CAD→GML: " + path);
        }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void CadGmlApply_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        try
        {
            string? dir = await PickFolderAsync("Katalog paczki ośrodka (CAD→GML)");
            if (string.IsNullOrWhiteSpace(dir)) return;
            Vm.ApplyCadGmlToOsrodek(dir);
        }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ImportHatchesCad_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["dxf", "dwg"], "Import szafur (HATCH) z CAD");
        if (path is null) return;
        try { Vm.ImportHatchesFromCad(path); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private void Fit_Click(object? sender, RoutedEventArgs e) => Vm?.FitToContent();
    private void Undo_Click(object? sender, RoutedEventArgs e) => Vm?.Undo();
    private void Redo_Click(object? sender, RoutedEventArgs e) => Vm?.Redo();
    private void Delete_Click(object? sender, RoutedEventArgs e) => Vm?.DeleteSelected();
    private void Copy_Click(object? sender, RoutedEventArgs e) => Vm?.CopySelected();
    private void Paste_Click(object? sender, RoutedEventArgs e) => Vm?.PasteClipboard();
    private void SaveDrawing_Click(object? sender, RoutedEventArgs e) => Vm?.SaveDrawing();
    private void SyncPoints_Click(object? sender, RoutedEventArgs e) => Vm?.ReloadProjectPoints();
    private async void RefreshWms_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) await Vm.RefreshWmsAsync();
    }

    private void NudgeX_Click(object? sender, RoutedEventArgs e) => Vm?.MoveSelected(1, 0);
    private void NudgeY_Click(object? sender, RoutedEventArgs e) => Vm?.MoveSelected(0, 1);

    private void AddLineLayer_Click(object? sender, RoutedEventArgs e) =>
        Vm?.AddLayer("Linie " + DateTime.Now.ToString("HHmmss"), DrawingGeometryKind.Line);

    private void AddAreaLayer_Click(object? sender, RoutedEventArgs e) =>
        Vm?.AddLayer("Powierzchnie " + DateTime.Now.ToString("HHmmss"), DrawingGeometryKind.Area);

    private void AddSketchLayer_Click(object? sender, RoutedEventArgs e) =>
        Vm?.AddCustomSketchLayer();

    private void AddGroup_Click(object? sender, RoutedEventArgs e) =>
        Vm?.AddLayerGroup("Grupa " + DateTime.Now.ToString("HHmmss"));

    // Kategorie GML: GmlCategory_Click / GmlObject_Click (przyciski zamiast ComboBox).

    private void SymbolCatalog_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Vm is null || sender is not ComboBox { SelectedItem: MapSymbolDefinition def }) return;
        Vm.PendingSymbolCode = def.Code;
    }

    private async void CheckGmlSchema_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        try { await Vm.CheckGmlSchemaOnOpenAsync(); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private void LayerUp_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm?.LayerItems.FirstOrDefault(i => i.IsSelected) is { } item)
            Vm.MoveLayerUp(item);
    }

    private void LayerDown_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm?.LayerItems.FirstOrDefault(i => i.IsSelected) is { } item)
            Vm.MoveLayerDown(item);
    }

    private void LayerList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: DrawingLayerListItem item })
            Vm?.SelectLayer(item);
    }

    private void LayerVisibility_Click(object? sender, RoutedEventArgs e) =>
        Vm?.RequestMapInvalidate();

    private void SingleRend_Click(object? sender, RoutedEventArgs e) => Vm?.ApplySingleRenderer();
    private void CatRend_Click(object? sender, RoutedEventArgs e) => Vm?.ApplyCategorizedRenderer();
    private void GradRend_Click(object? sender, RoutedEventArgs e) => Vm?.ApplyGraduatedRenderer();
    private void Labels_Click(object? sender, RoutedEventArgs e) => Vm?.ToggleLayerLabels();

    private void Paper_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Vm is null || sender is not ComboBox cb) return;
        Vm.PlotPaper = cb.SelectedIndex == 1 ? PlotPaperSize.A3 : PlotPaperSize.A4;
    }

    private void Orientation_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Vm is null || sender is not ComboBox cb) return;
        Vm.PlotOrientation = cb.SelectedIndex == 1 ? PlotOrientation.Landscape : PlotOrientation.Portrait;
    }

    private async void ImportDxf_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["dxf", "dwg"], "DXF/DWG");
        if (path is null) return;
        try { Vm.ImportDxf(path); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void PrepareMappings_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["dxf", "dwg"], "DXF/DWG");
        if (path is null) return;
        try { Vm.PrepareImportMappingsFromDxf(path); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ExportDxf_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("mapa.dxf", ["dxf", "dwg"]);
        if (path is null) return;
        try { Vm.ExportDxf(path); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ConvertCad_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? source = await PickOpenAsync(["dxf", "dwg"], "Źródło DXF/DWG");
        if (source is null) return;

        string baseName = System.IO.Path.GetFileNameWithoutExtension(source);
        string srcExt = System.IO.Path.GetExtension(source);
        string suggested = srcExt.Equals(".dwg", StringComparison.OrdinalIgnoreCase)
            ? baseName + ".dxf"
            : baseName + ".dwg";

        string? target = await PickSaveAsync(
            suggested,
            ["dxf", "dwg", "geojson", "json", "shp"]);
        if (target is null) return;

        try { Vm.ConvertCadFile(source, target); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ImportVector_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["shp", "geojson", "json"], "SHP / GeoJSON");
        if (path is null) return;
        try { Vm.ImportVector(path); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ExportGeoJson_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("mapa.geojson", ["geojson", "json"]);
        if (path is null) return;
        try { Vm.ExportGeoJson(path); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ExportShp_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("mapa.shp", ["shp"]);
        if (path is null) return;
        try { Vm.ExportShapefile(path); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ImportGml_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["gml", "xml"], "GML");
        if (path is null) return;
        try { Vm.ImportGml(path); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ExportGml_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("baza_obiektow.gml", ["gml", "xml"]);
        if (path is null) return;
        try { Vm.ExportGml(path); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ImportGmlDiff_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["gml", "xml"], "GML różnicowy");
        if (path is null) return;
        try { Vm.ImportGmlDifferential(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ExportGmlDiff_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("gml_roznicowy.gml", ["gml", "xml"]);
        if (path is null) return;
        try { Vm.ExportGmlDifferential(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private void ResetGmlDiffBaseline_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        try { Vm.ResetGmlDiffBaseline(); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void LoadRaster_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["png", "jpg", "jpeg", "tif", "tiff"], "Raster");
        if (path is null) return;
        try { Vm.TryLoadRaster(path); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ParcelPrintPdf_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null || TopLevel.GetTopLevel(this) is not { } top) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Wydruk działek PDF",
            SuggestedFileName = "dzialki_wydruk.pdf",
            FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }]
        });
        if (file is null) return;
        try { Vm.ExportParcelPrintPdf(file.Path.LocalPath); }
        catch (Exception ex) { Vm.StatusMessage = "Wydruk działek: " + ex.Message; }
    }

    private void ParcelEkwAktualny_Click(object? sender, RoutedEventArgs e) =>
        Vm?.OpenEkwForPendingParcel(EkwViewMode.StanAktualny);

    private void ParcelEkwZupelny_Click(object? sender, RoutedEventArgs e) =>
        Vm?.OpenEkwForPendingParcel(EkwViewMode.StanZupelny);

    private async void ExportPdf_Click(object? sender, RoutedEventArgs e) =>
        await ExportFormatAsync("mapa.pdf", "PDF", ["pdf"]);

    private async void ExportPng_Click(object? sender, RoutedEventArgs e) =>
        await ExportFormatAsync("mapa.png", "PNG", ["png"]);

    private async void ExportSvg_Click(object? sender, RoutedEventArgs e) =>
        await ExportFormatAsync("mapa.svg", "SVG", ["svg"]);

    private async Task ExportFormatAsync(string suggested, string format, string[] ext)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync(suggested, ext);
        if (path is null) return;
        try { Vm.ExportUsingCapture(path, format); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private void ShowStatus(string message)
    {
        if (Vm is not null)
            Vm.StatusMessage = message;
    }

    private async Task<string?> PickOpenAsync(string[] extensions, string title)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(title) { Patterns = extensions.Select(e => "*." + e).ToArray() }
            ]
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private async Task<string?> PickSaveAsync(string suggested, string[] extensions)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        var choices = extensions
            .Select(ext => new FilePickerFileType(ext.ToUpperInvariant())
            {
                Patterns = ["*." + ext]
            })
            .ToList();
        IStorageFile? file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggested,
            FileTypeChoices = choices
        });
        return file?.TryGetLocalPath();
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return null;
        IReadOnlyList<IStorageFolder> folders = await top.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    private async void WfsCapabilities_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) await Vm.CheckWfsCapabilitiesAsync();
    }

    private async void WfsFetchView_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) await Vm.FetchWfsInViewAsync();
    }

    private async void WfsFetchEgib_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) await Vm.FetchEgibInProjectExtentAsync();
    }

    private void WfsClearCache_Click(object? sender, RoutedEventArgs e) => Vm?.ClearWfsCache();

    private async void WfsExport_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("wfs_warstwa", ["gml", "geojson", "json"]);
        if (path is null) return;
        if (path.EndsWith(".gml", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            Vm.ExportLastWfsGml(path);
        else
            Vm.ExportWfsLayerShp(path);
    }

    private async void WfsSchemaCheck_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is not null) await Vm.CheckSchemaEndpointsAsync();
    }

    private async void ImportLandXml_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["xml"], "LandXML");
        if (path is null) return;
        try { Vm.ImportLandXml(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ExportLandXml_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("wymiana_landxml.xml", ["xml"]);
        if (path is null) return;
        try { Vm.ExportLandXml(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ImportIfc_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["xml", "ifc"], "IFC-lite");
        if (path is null) return;
        try { Vm.ImportIfcLite(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ExportIfc_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("wymiana_ifc.xml", ["xml"]);
        if (path is null) return;
        try { Vm.ExportIfcLite(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ImportCityJson_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["json", "cityjson"], "CityJSON");
        if (path is null) return;
        try { Vm.ImportCityJson(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ExportCityJson_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("wymiana_city.json", ["json", "cityjson"]);
        if (path is null) return;
        try { Vm.ExportCityJson(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void RelinkIfc_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["xml", "ifc"], "IFC re-link");
        if (path is null) return;
        try { Vm.RelinkIfcLite(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ImportDxfModel_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["dxf"], "DXF↔model");
        if (path is null) return;
        try { Vm.ImportDxfModel(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ExportDxfModel_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("model_3dface.dxf", ["dxf"]);
        if (path is null) return;
        try { Vm.ExportDxfModel(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ExportAsBuilt_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("asbuilt_package", ["zip"]);
        if (path is null) return;
        try
        {
            string folder = Path.Combine(
                Path.GetDirectoryName(path) ?? Path.GetTempPath(),
                Path.GetFileNameWithoutExtension(path));
            Directory.CreateDirectory(folder);
            Vm.ExportAsBuiltPackage(folder, zip: true);
            ShowStatus(Vm.StatusMessage);
        }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ImportTmx_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickOpenAsync(["tmx", "txt", "csv", "dat", "pkt", "kcd"], "TMX");
        if (path is null) return;
        try { Vm.ImportTmx(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private async void ExportTmx_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        string? path = await PickSaveAsync("wymiana.tmx", ["tmx", "txt", "csv"]);
        if (path is null) return;
        try { Vm.ExportTmx(path); ShowStatus(Vm.StatusMessage); }
        catch (Exception ex) { ShowStatus(ex.Message); }
    }

    private void AddLevel0_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.AddBimLevel("L0", 0);
        ShowStatus(Vm.StatusMessage);
    }

    private void Extrude3_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.ExtrudeSelectedFootprint(3);
        ShowStatus(Vm.StatusMessage);
    }

    private void QuantitySchedule_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        ShowStatus(Vm.BuildQuantityScheduleText().Split('\n').FirstOrDefault() ?? "Schedule");
        // pełny raport w StatusMessage skrócony — szczegóły w paczce as-built
        Vm.StatusMessage = Vm.BuildQuantityScheduleText().Replace("\r", "").Split('\n')
            .Take(6).Aggregate((a, b) => a + " | " + b);
        ShowStatus(Vm.StatusMessage);
    }

    private void SetSurveyFromFirstPoint_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var p = Vm.ProjectPoints.FirstOrDefault();
        if (p is null) { ShowStatus("Brak punktów projektu."); return; }
        double.TryParse((p.X ?? "0").Replace(',', '.'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double x);
        double.TryParse((p.Y ?? "0").Replace(',', '.'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double y);
        double.TryParse((p.H ?? "0").Replace(',', '.'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out double h);
        Vm.SetSurveyPoint(x, y, h);
        ShowStatus(Vm.StatusMessage);
    }

    private void SetProjectBaseFromOrigin_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        var verts = Vm.Document.Parcels.SelectMany(p => p.Vertices)
            .Concat(Vm.Document.Entities.SelectMany(en => en.Vertices)).ToList();
        if (verts.Count == 0)
        {
            Vm.SetProjectBasePoint(0, 0, 0);
        }
        else
        {
            double cx = verts.Average(v => v.X);
            double cy = verts.Average(v => v.Y);
            Vm.SetProjectBasePoint(cx, cy, 0);
        }
        ShowStatus(Vm.StatusMessage);
    }
}
