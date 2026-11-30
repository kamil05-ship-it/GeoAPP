using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Services;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class RysowanieViewModel
{
    private CancellationTokenSource? _wfsCts;

    public ObservableCollection<NetworkServiceEntry> NetworkCatalogEntries { get; } = new(
        NetworkServiceCatalog.BuiltIn);

    private NetworkServiceEntry? _selectedCatalogEntry;
    public NetworkServiceEntry? SelectedCatalogEntry
    {
        get => _selectedCatalogEntry;
        set
        {
            if (!SetProperty(ref _selectedCatalogEntry, value) || value is null) return;
            if (value.Kind == NetworkServiceKind.Wms)
            {
                WmsUrl = value.Endpoint;
                WmsLayers = value.DefaultLayersOrTypeNames;
            }
            else if (value.Kind == NetworkServiceKind.Wfs)
            {
                WfsEndpoint = value.Endpoint;
                WfsTypeNames = value.DefaultLayersOrTypeNames;
                WfsCrs = value.Crs;
            }
            StatusMessage = $"Katalog: {value.Name} ({value.Kind}) · {value.Crs}";
        }
    }

    private string _wfsEndpoint = NetworkServiceCatalog.Find("osnowa-poz-wfs")?.Endpoint ?? "";
    public string WfsEndpoint
    {
        get => _wfsEndpoint;
        set => SetProperty(ref _wfsEndpoint, value ?? "");
    }

    private string _wfsTypeNames = "ms:Fundamentalna_pozioma";
    public string WfsTypeNames
    {
        get => _wfsTypeNames;
        set => SetProperty(ref _wfsTypeNames, value ?? "");
    }

    private string _wfsCrs = "EPSG:2180";
    public string WfsCrs
    {
        get => _wfsCrs;
        set => SetProperty(ref _wfsCrs, value ?? "EPSG:2180");
    }

    private string _wfsAttributeFilter = "";
    public string WfsAttributeFilter
    {
        get => _wfsAttributeFilter;
        set => SetProperty(ref _wfsAttributeFilter, value ?? "");
    }

    private string _wfsApiKey = "";
    public string WfsApiKey
    {
        get => _wfsApiKey;
        set
        {
            if (!SetProperty(ref _wfsApiKey, value ?? "")) return;
            DrawingWfsService.ApiKey = string.IsNullOrWhiteSpace(_wfsApiKey) ? null : _wfsApiKey.Trim();
            PersistNetworkApiKey();
        }
    }

    private int _wfsMaxFeatures = 500;
    public int WfsMaxFeatures
    {
        get => _wfsMaxFeatures;
        set => SetProperty(ref _wfsMaxFeatures, Math.Clamp(value, 1, 5000));
    }

    private string _wfsStatus = "WFS: gotowy (katalog Geoportal).";
    public string WfsStatus
    {
        get => _wfsStatus;
        private set => SetProperty(ref _wfsStatus, value);
    }

    private string? _lastWfsGml;

    public void LoadNetworkApiKeyFromSettings()
    {
        try
        {
            AppSettings s = SettingsManager.LoadSettings();
            if (!string.IsNullOrWhiteSpace(s.NetworkApiKey))
            {
                _wfsApiKey = s.NetworkApiKey;
                DrawingWfsService.ApiKey = s.NetworkApiKey;
                OnPropertyChanged(nameof(WfsApiKey));
            }
        }
        catch
        {
            // ignore
        }
    }

    private void PersistNetworkApiKey()
    {
        try
        {
            AppSettings s = SettingsManager.LoadSettings();
            s.NetworkApiKey = _wfsApiKey?.Trim() ?? "";
            SettingsManager.SaveSettings(s);
        }
        catch
        {
            // ignore
        }
    }

    public async Task CheckWfsCapabilitiesAsync()
    {
        WfsStatus = "Sprawdzanie GetCapabilities…";
        try
        {
            WfsCapabilitiesInfo info = await DrawingWfsService.GetCapabilitiesAsync(WfsEndpoint).ConfigureAwait(true);
            WfsStatus = info.Message;
            if (info.TypeNames.Count > 0 && string.IsNullOrWhiteSpace(WfsTypeNames))
                WfsTypeNames = info.TypeNames[0];
            StatusMessage = WfsStatus;
        }
        catch (Exception ex)
        {
            WfsStatus = "Połączenie WFS nieudane: " + ex.Message;
            StatusMessage = WfsStatus;
        }
    }

    public async Task FetchWfsInViewAsync()
    {
        _wfsCts?.Cancel();
        _wfsCts = new CancellationTokenSource();
        CancellationToken ct = _wfsCts.Token;
        var (minX, minY, maxX, maxY) = Viewport.GetWorldExtent();
        WfsStatus = "Pobieranie GetFeature…";
        StatusMessage = WfsStatus;
        DrawingWfsService.Configure(WfsMaxFeatures, apiKey: string.IsNullOrWhiteSpace(WfsApiKey) ? null : WfsApiKey);

        WfsFetchResult result = await DrawingWfsService.GetFeatureAsync(
            WfsEndpoint, WfsTypeNames, WfsCrs,
            minX, minY, maxX, maxY,
            string.IsNullOrWhiteSpace(WfsAttributeFilter) ? null : WfsAttributeFilter,
            WfsMaxFeatures,
            useCache: true,
            ct).ConfigureAwait(true);

        if (!result.Success)
        {
            WfsStatus = result.Message;
            StatusMessage = result.Message;
            return;
        }

        ApplyWfsResult(result, layerName: "WFS " + (SelectedCatalogEntry?.Name ?? WfsTypeNames));
    }

    public async Task FetchEgibInProjectExtentAsync()
    {
        NetworkServiceEntry? egib = NetworkServiceCatalog.Find("egib-dzialki-wfs");
        if (egib is not null)
        {
            SelectedCatalogEntry = egib;
            WfsEndpoint = egib.Endpoint;
            WfsTypeNames = egib.DefaultLayersOrTypeNames;
            WfsCrs = egib.Crs;
        }

        // bbox z punktów projektu lub widoku
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        foreach (var v in ProjectPointVertices())
        {
            minX = Math.Min(minX, v.X); minY = Math.Min(minY, v.Y);
            maxX = Math.Max(maxX, v.X); maxY = Math.Max(maxY, v.Y);
        }
        if (!double.IsFinite(minX))
        {
            (minX, minY, maxX, maxY) = Viewport.GetWorldExtent();
        }
        else
        {
            double pad = Math.Max(50, 0.05 * Math.Max(maxX - minX, maxY - minY));
            minX -= pad; minY -= pad; maxX += pad; maxY += pad;
        }

        WfsStatus = "Pobieranie EGiB / działek…";
        WfsFetchResult result = await DrawingWfsService.GetFeatureAsync(
            WfsEndpoint, WfsTypeNames, WfsCrs,
            minX, minY, maxX, maxY,
            string.IsNullOrWhiteSpace(WfsAttributeFilter) ? null : WfsAttributeFilter,
            WfsMaxFeatures,
            useCache: true).ConfigureAwait(true);

        if (!result.Success)
        {
            WfsStatus = result.Message + " (sprawdź typeName / endpoint lokalny)";
            StatusMessage = WfsStatus;
            return;
        }
        ApplyWfsResult(result, "EGiB działki");
    }

    public void ClearWfsCache()
    {
        DrawingWfsService.ClearCache();
        WfsStatus = "Cache WFS wyczyszczony.";
        StatusMessage = WfsStatus;
    }

    public void ExportLastWfsGml(string path)
    {
        if (string.IsNullOrWhiteSpace(_lastWfsGml))
        {
            StatusMessage = "Brak ostatniego GML z WFS — najpierw pobierz warstwę.";
            return;
        }
        DrawingWfsService.ExportFetchedGml(path, _lastWfsGml);
        StatusMessage = "Zapisano GML: " + Path.GetFileName(path);
    }

    public void ExportWfsLayerShp(string path)
    {
        string ext = Path.GetExtension(path);
        try
        {
            if (ext.Equals(".gml", StringComparison.OrdinalIgnoreCase) ||
                ext.Equals(".xml", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(_lastWfsGml))
                {
                    DrawingWfsService.ExportFetchedGml(path, _lastWfsGml);
                    StatusMessage = "Eksport GML WFS: " + Path.GetFileName(path);
                    return;
                }
            }

            // SHP / GeoJSON via OGR helper when available; always offer GeoJSON fallback
            string gj = ext.Equals(".shp", StringComparison.OrdinalIgnoreCase)
                ? Path.ChangeExtension(path, ".geojson")
                : path.EndsWith(".geojson", StringComparison.OrdinalIgnoreCase) ? path
                : Path.ChangeExtension(path, ".geojson");
            DrawingVectorExchange.ExportGeoJson(gj, Document);
            StatusMessage = "Eksport warstw (GeoJSON): " + Path.GetFileName(gj) +
                            (ext.Equals(".shp", StringComparison.OrdinalIgnoreCase)
                                ? " — SHP: użyj konwersji OGR poza MVP lub GeoJSON→SHP."
                                : "");
        }
        catch (Exception ex)
        {
            StatusMessage = "Eksport warstwy WFS: " + ex.Message;
        }
    }

    public async Task CheckSchemaEndpointsAsync()
    {
        StatusMessage = "Kontrola schematów GUGiK…";
        GmlSchemaCheckResult schema = await GmlSchemaUpdateChecker.CheckAsync().ConfigureAwait(true);
        string endpointNote = await GmlSchemaUpdateChecker.CheckCatalogEndpointsAsync().ConfigureAwait(true);
        StatusMessage = schema.Message + " | " + endpointNote;
        WfsStatus = StatusMessage;
    }

    private void ApplyWfsResult(WfsFetchResult result, string layerName)
    {
        _lastWfsGml = result.GmlPayload;
        PushUndo();
        DrawingLayer? layer = Document.Layers.FirstOrDefault(l =>
            l.Name.Equals(layerName, StringComparison.OrdinalIgnoreCase));
        if (layer is null)
        {
            layer = new DrawingLayer
            {
                Name = layerName,
                GeometryKind = DrawingGeometryKind.Mixed,
                DrawOrder = Document.Layers.Max(l => l.DrawOrder) + 1,
                GroupId = "wfs",
                GroupName = "Usługi WFS",
                GmlDatabase = GmlDatabaseKind.Egib,
                Style = new DrawingStyle { StrokeColor = "#FFA726", StrokeWidth = 1.4, FillColor = "#33FFA726", FillEnabled = true }
            };
            Document.Layers.Add(layer);
        }

        foreach (DrawingEntity e in result.Entities)
            e.LayerId = layer.Id;
        foreach (DrawingParcel p in result.Parcels)
            p.LayerId = layer.Id;

        Document.Entities.AddRange(result.Entities);
        Document.Parcels.AddRange(result.Parcels);
        RebuildLayerItems();
        RequestMapInvalidate();
        WfsStatus = result.Message + (result.FromCache ? " [cache]" : "");
        StatusMessage = WfsStatus;
    }
}
