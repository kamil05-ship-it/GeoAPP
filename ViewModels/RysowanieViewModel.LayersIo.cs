using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class RysowanieViewModel
{
    public void SelectLayer(DrawingLayerListItem? item)
    {
        if (item is null) return;
        Document.ActiveLayerId = item.Id;
        MarkActiveLayer();
        StatusMessage = $"Aktywna warstwa: {item.Name}";
    }

    public void ToggleLayerVisibility(DrawingLayerListItem item)
    {
        item.IsVisible = !item.IsVisible;
        RequestMapInvalidate();
    }

    public void MoveLayerUp(DrawingLayerListItem item)
    {
        DrawingLayer layer = item.Layer;
        DrawingLayer? above = Document.Layers.Where(l => l.DrawOrder > layer.DrawOrder)
            .OrderBy(l => l.DrawOrder).FirstOrDefault();
        if (above is null) return;
        (layer.DrawOrder, above.DrawOrder) = (above.DrawOrder, layer.DrawOrder);
        RebuildLayerItems();
        RequestMapInvalidate();
    }

    public void MoveLayerDown(DrawingLayerListItem item)
    {
        DrawingLayer layer = item.Layer;
        DrawingLayer? below = Document.Layers.Where(l => l.DrawOrder < layer.DrawOrder)
            .OrderByDescending(l => l.DrawOrder).FirstOrDefault();
        if (below is null) return;
        (layer.DrawOrder, below.DrawOrder) = (below.DrawOrder, layer.DrawOrder);
        RebuildLayerItems();
        RequestMapInvalidate();
    }

    public void AddLayer(string name, DrawingGeometryKind kind)
    {
        PushUndo();
        int order = Document.Layers.Count == 0 ? 1 : Document.Layers.Max(l => l.DrawOrder) + 1;
        var layer = new DrawingLayer
        {
            Name = string.IsNullOrWhiteSpace(name) ? "Nowa warstwa" : name.Trim(),
            GeometryKind = kind,
            DrawOrder = order,
            GmlDatabase = GmlDatabaseKind.Custom,
            AllowsFreeGeometry = true,
            GroupId = "szkic",
            GroupName = "Warstwy własne"
        };
        Document.Layers.Add(layer);
        Document.ActiveLayerId = layer.Id;
        RebuildLayerItems();
        StatusMessage = $"Dodano warstwę własną {layer.Name} (linie/tekst bez obiektów bazy).";
        RequestMapInvalidate();
    }

    public void AddLayerGroup(string groupName)
    {
        PushUndo();
        string gid = Guid.NewGuid().ToString("N");
        int order = Document.Layers.Max(l => l.DrawOrder) + 1;
        Document.Layers.Add(new DrawingLayer
        {
            Name = groupName + " / warstwa",
            GroupId = gid,
            GroupName = groupName,
            DrawOrder = order
        });
        RebuildLayerItems();
        StatusMessage = $"Dodano grupę warstw: {groupName}";
        RequestMapInvalidate();
    }

    public void ImportDxf(string path)
    {
        using var fs = File.OpenRead(path);
        bool isDwg = path.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase);
        List<DrawingLayerMapping>? mappings = ImportMappings.Count > 0 ? ImportMappings.ToList() : null;
        (List<DrawingEntity> entities, List<string> layers) = DrawingDxfExchange.Import(fs, isDwg, mappings);
        PushUndo();
        EnsureLayersForImport(layers, entities);
        RemapEntityLayers(entities);
        Document.Entities.AddRange(entities);
        StatusMessage = $"Import DXF: {entities.Count} obiektów, warstw źródłowych: {layers.Count}.";
        FitToContent();
    }

    public void PrepareImportMappingsFromDxf(string path)
    {
        using var fs = File.OpenRead(path);
        bool isDwg = path.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase);
        (_, List<string> layers) = DrawingDxfExchange.Import(fs, isDwg, mappings: null);
        ImportMappings.Clear();
        foreach (string layer in layers)
        {
            DrawingLayer? existing = Document.Layers.FirstOrDefault(l =>
                l.Name.Equals(layer, StringComparison.OrdinalIgnoreCase));
            ImportMappings.Add(new DrawingLayerMapping
            {
                SourceLayer = layer,
                TargetLayerId = existing?.Id ?? "",
                Import = true
            });
        }
    }

    public void ExportDxf(string path)
    {
        DrawingDxfExchange.Export(path, Document, SelectedCadExportVersion.Version);
        string kind = path.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) ? "DWG" : "DXF";
        StatusMessage = $"Eksport {kind} ({SelectedCadExportVersion.ShortLabel}): {path}";
    }

    public void ConvertCadFile(string sourcePath, string targetPath)
    {
        DrawingCadFileConverter.ConversionResult result = DrawingCadFileConverter.Convert(
            sourcePath,
            targetPath,
            SelectedCadExportVersion.Version);
        StatusMessage =
            $"Konwersja → {result.FormatLabel}: {result.EntityCount} obiektów. {result.Notes}";
    }

    public void ImportVector(string path)
    {
        List<DrawingLayerMapping>? mappings = ImportMappings.Count > 0 ? ImportMappings.ToList() : null;
        (List<DrawingEntity> entities, List<DrawingParcel> parcels, List<string> layers) =
            DrawingVectorExchange.Import(path, mappings);
        PushUndo();
        EnsureLayersForImport(layers, entities);
        RemapEntityLayers(entities);
        foreach (DrawingParcel parcel in parcels)
        {
            if (string.IsNullOrWhiteSpace(parcel.LayerId) || Document.FindLayer(parcel.LayerId) is null)
            {
                DrawingLayer? parcelLayer = Document.Layers.FirstOrDefault(l =>
                    l.Name.Contains("Dział", StringComparison.OrdinalIgnoreCase));
                parcel.LayerId = parcelLayer?.Id ?? RequireActiveLayerId();
            }
        }

        Document.Entities.AddRange(entities);
        Document.Parcels.AddRange(parcels);
        StatusMessage = $"Import wektorowy: {entities.Count} obiektów, {parcels.Count} działek.";
        FitToContent();
    }

    public void ExportGeoJson(string path)
    {
        DrawingVectorExchange.ExportGeoJson(path, Document);
        StatusMessage = $"Eksport GeoJSON: {path}";
    }

    public void ExportShapefile(string path)
    {
        IReadOnlyList<string> written = DrawingVectorExchange.ExportShapefile(path, Document);
        StatusMessage = written.Count == 1
            ? $"Eksport SHP: {written[0]}"
            : $"Eksport SHP ({written.Count} warstw typów): {string.Join(", ", written.Select(Path.GetFileName))}";
    }

    public void TryLoadRaster(string path, bool applyWorld = true)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Nie znaleziono rastra.", path);

        if (GeoTiffUnderlayLoader.IsGeoTiffPath(path))
        {
            (DrawingRasterUnderlay underlay, Bitmap preview) = GeoTiffUnderlayLoader.Load(path);
            if (!applyWorld)
            {
                underlay.FilePath = path;
                underlay.Enabled = true;
            }

            Document.Raster = underlay;
            RasterBitmap = preview;
            StatusMessage = $"Podkład GeoTIFF: {Path.GetFileName(path)}";
            RequestMapInvalidate();
            return;
        }

        using var fs = File.OpenRead(path);
        var bmp = new Bitmap(fs);
        if (applyWorld)
        {
            if (!WorldFileReader.TryRead(path, bmp.PixelSize.Width, bmp.PixelSize.Height, out DrawingRasterUnderlay underlay))
            {
                // fallback: place around current view
                var (minX, minY, maxX, maxY) = Viewport.GetWorldExtent();
                underlay = new DrawingRasterUnderlay
                {
                    Enabled = true,
                    FilePath = path,
                    MinX = minX,
                    MinY = minY,
                    MaxX = maxX,
                    MaxY = maxY
                };
            }

            Document.Raster = underlay;
        }
        else
        {
            Document.Raster.FilePath = path;
            Document.Raster.Enabled = true;
        }

        RasterBitmap = bmp;
        StatusMessage = $"Podkład rastra: {Path.GetFileName(path)}";
        RequestMapInvalidate();
    }

    public async Task RefreshWmsAsync()
    {
        if (!Document.Wms.Enabled || string.IsNullOrWhiteSpace(Document.Wms.Url))
        {
            WmsBitmap = null;
            return;
        }

        _wmsCts?.Cancel();
        _wmsCts = new CancellationTokenSource();
        CancellationToken token = _wmsCts.Token;
        try
        {
            var (minX, minY, maxX, maxY) = Viewport.GetWorldExtent();
            int w = Math.Max(64, (int)Viewport.PixelWidth);
            int h = Math.Max(64, (int)Viewport.PixelHeight);
            byte[] png;
            if (DrawingWmtsService.LooksLikeWmts(Document.Wms.Url))
            {
                // WMTS GetTile — kafelek środka zasięgu (ewMAPA-like); pełna mosaika = P1.
                var (row, col, zoom) = DrawingWmtsService.WorldCenterToTile(minX, minY, maxX, maxY);
                string layer = string.IsNullOrWhiteSpace(Document.Wms.Layers) ? "Raster" : Document.Wms.Layers;
                try
                {
                    png = await DrawingWmtsService.GetTilePngAsync(
                        Document.Wms.Url, layer, Document.Wms.Crs, zoom, row, col,
                        Document.Wms.UseTileCache, token).ConfigureAwait(true);
                }
                catch
                {
                    // Fallback WMS GetMap gdy GetTile niedostępny / inny matrix set
                    png = await DrawingWmsService.GetMapPngAsync(
                        Document.Wms.Url, Document.Wms.Layers, Document.Wms.Crs,
                        minX, minY, maxX, maxY, w, h, Document.Wms.UseTileCache, token).ConfigureAwait(true);
                }
            }
            else
            {
                png = await DrawingWmsService.GetMapPngAsync(
                    Document.Wms.Url, Document.Wms.Layers, Document.Wms.Crs,
                    minX, minY, maxX, maxY, w, h, Document.Wms.UseTileCache, token).ConfigureAwait(true);
            }

            if (token.IsCancellationRequested) return;
            using var ms = new MemoryStream(png);
            WmsBitmap = new Bitmap(ms);
            StatusMessage = DrawingWmtsService.LooksLikeWmts(Document.Wms.Url)
                ? "WMTS/WMS odświeżony."
                : "WMS odświeżony.";
        }
        catch (OperationCanceledException)
        {
            // ignore
        }
        catch (Exception ex)
        {
            StatusMessage = $"WMS: {ex.Message}";
        }
    }

    private void EnsureLayersForImport(List<string> sourceLayers, List<DrawingEntity> entities)
    {
        foreach (string source in sourceLayers)
        {
            if (Document.Layers.Any(l => l.Name.Equals(source, StringComparison.OrdinalIgnoreCase)))
                continue;
            if (ImportMappings.FirstOrDefault(m => m.SourceLayer == source) is { TargetLayerId: { Length: > 0 } })
                continue;
            Document.Layers.Add(new DrawingLayer
            {
                Name = source,
                DrawOrder = Document.Layers.Max(l => l.DrawOrder) + 1,
                GeometryKind = DrawingGeometryKind.Mixed
            });
        }

        RebuildLayerItems();
        foreach (DrawingEntity entity in entities)
        {
            if (Document.FindLayer(entity.LayerId) is not null) continue;
            DrawingLayer? byName = Document.Layers.FirstOrDefault(l =>
                l.Name.Equals(entity.LayerId, StringComparison.OrdinalIgnoreCase) ||
                (entity.Attributes.TryGetValue("sourceLayer", out string? src) &&
                 l.Name.Equals(src, StringComparison.OrdinalIgnoreCase)));
            entity.LayerId = byName?.Id ?? RequireActiveLayerId();
        }
    }

    private void RemapEntityLayers(List<DrawingEntity> entities)
    {
        foreach (DrawingEntity entity in entities)
        {
            if (ImportMappings.Count == 0) continue;
            if (!entity.Attributes.TryGetValue("sourceLayer", out string? src)) continue;
            DrawingLayerMapping? map = ImportMappings.FirstOrDefault(m =>
                m.SourceLayer.Equals(src, StringComparison.OrdinalIgnoreCase));
            if (map is null || !map.Import) continue;
            if (!string.IsNullOrWhiteSpace(map.TargetLayerId) && Document.FindLayer(map.TargetLayerId) is not null)
                entity.LayerId = map.TargetLayerId;
        }
    }
}
