using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.ViewModels;

public partial class SkaneryViewModel
{
    private ScanPhotoAttachment _scanPhotos = ScanPhotoAttachment.Empty();
    private string[] _lastImportedScanPaths = [];

    [ObservableProperty] private string _scanPhotoSummary = "Brak skanu — zaimportuj chmurę.";
    [ObservableProperty] private bool _canAttachScan360;
    [ObservableProperty] private bool _scanHasPhotos;
    [ObservableProperty] private string _scanPanorama360Path = "";

    public ScanPhotoAttachment CurrentScanPhotos => _scanPhotos;

    private void RememberImportedScans(IReadOnlyList<string> paths)
    {
        _lastImportedScanPaths = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
        RefreshScanPhotos();
    }

    private void RefreshScanPhotos()
    {
        var cloud = GetActiveCloudForModeling() ?? _rawCloud;
        string scanPath = _lastImportedScanPaths.FirstOrDefault()
                          ?? cloud?.SourcePath
                          ?? "";
        string scanName = !string.IsNullOrWhiteSpace(scanPath)
            ? Path.GetFileNameWithoutExtension(scanPath)
            : cloud?.Name ?? "";

        _scanPhotos = ScanPhotoDiscovery.Discover(scanPath, scanName);
        ScanHasPhotos = _scanPhotos.HasPhotos;
        CanAttachScan360 = cloud is not null && !_scanPhotos.HasPhotos;
        ScanPanorama360Path = _scanPhotos.Panorama360Path ?? "";
        ScanPhotoSummary = cloud is null
            ? "Brak skanu — zaimportuj chmurę."
            : _scanPhotos.Summary;
        if (cloud is not null)
            AppendLog("Zdjęcia skanu: " + ScanPhotoSummary);
    }

    public async Task AttachScanPanoramaAsync(string panoramaPath, bool colorize = true)
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null)
        {
            StatusText = "Najpierw zaimportuj skan.";
            return;
        }
        if (string.IsNullOrWhiteSpace(panoramaPath) || !File.Exists(panoramaPath))
        {
            StatusText = "Brak pliku zdjęcia 360°.";
            return;
        }
        if (_scanPhotos.HasPhotos && !_scanPhotos.AttachedByUser && !_scanPhotos.StitchedFromPanorama)
        {
            StatusText = "Skan ma już zdjęcia — dołączanie 360° jest dla skanu bez zdjęć.";
            AppendLog(StatusText);
            return;
        }

        _scanPhotos.Panorama360Path = panoramaPath;
        if (!_scanPhotos.PhotoPaths.Contains(panoramaPath, StringComparer.OrdinalIgnoreCase))
            _scanPhotos.PhotoPaths.Add(panoramaPath);
        _scanPhotos.AttachedByUser = true;
        ScanHasPhotos = true;
        CanAttachScan360 = false;
        ScanPanorama360Path = panoramaPath;
        ScanPhotoSummary = _scanPhotos.Summary;
        StatusText = ScanPhotoSummary;
        AppendLog(StatusText);

        if (colorize)
            await ColorizeTlsFromPanoramaAsync(panoramaPath).ConfigureAwait(true);
    }

    public async Task StitchPanoramaAndAttachAsync(IReadOnlyList<string> photoPaths)
    {
        var cloud = GetActiveCloudForModeling();
        if (cloud is null)
        {
            StatusText = "Najpierw zaimportuj skan.";
            return;
        }
        if (photoPaths.Count < 2)
        {
            StatusText = "Wybierz typowo 6–7 zdjęć panoramy.";
            return;
        }
        if (IsBusy) return;

        _processCts?.Cancel();
        _processCts = new CancellationTokenSource();
        BeginJob(_processCts, out var ct);
        string outputPath = "";
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "GeoAPP-scan-360");
            Directory.CreateDirectory(dir);
            string stem = string.IsNullOrWhiteSpace(cloud.Name) ? "scan" : cloud.Name;
            outputPath = Path.Combine(dir, stem + "_360.jpg");
            StatusText = $"Składanie 360° z {photoPaths.Count} zdjęć…";
            var progress = CreateJobProgress(false);
            var result = await Panorama360Stitcher.StitchAsync(photoPaths, outputPath, progress, ct)
                .ConfigureAwait(true);
            foreach (var line in result.LogLines) AppendLog(line);

            _scanPhotos.PhotoPaths.Clear();
            _scanPhotos.PhotoPaths.AddRange(photoPaths);
            _scanPhotos.Panorama360Path = result.OutputPath;
            _scanPhotos.StitchedFromPanorama = true;
            _scanPhotos.AttachedByUser = true;
            ScanHasPhotos = true;
            CanAttachScan360 = false;
            ScanPanorama360Path = result.OutputPath;
            ScanPhotoSummary = _scanPhotos.Summary;
            StatusText = result.Summary;
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Składanie 360° anulowane.";
            return;
        }
        catch (Exception ex)
        {
            StatusText = "Składanie 360°: " + ex.Message;
            AppendLog(StatusText);
            return;
        }
        finally
        {
            EndJob();
        }

        if (!string.IsNullOrWhiteSpace(outputPath) && File.Exists(outputPath))
            await ColorizeTlsFromPanoramaAsync(outputPath).ConfigureAwait(true);
    }
}
