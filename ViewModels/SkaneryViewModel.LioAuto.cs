using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.ViewModels;

public partial class SkaneryViewModel
{
    public IReadOnlyList<ScannerDevicePreset> ScannerDeviceOptions { get; } =
        new[] { ScannerDeviceCatalog.GenericAuto }.Concat(ScannerDeviceCatalog.All).ToList();

    [ObservableProperty] private ScannerDevicePreset _selectedScannerDevice = ScannerDeviceCatalog.GenericAuto;
    [ObservableProperty] private string _scannerDetectSummary = "Skaner: auto — wykryj z pliku / folderu (nie mylić z presetami dronów).";
    [ObservableProperty] private bool _applyRecommendedLioOnDetect = true;

    /// <summary>
    /// Probe→apply: na podzbiorze (pierwsze klatki / okna) wybierz najlepszą metodę LIO/SLAM
    /// (metryka: mean ICP RMSE), potem zastosuj zwycięzcę do pełnych skanów. Domyślnie OFF.
    /// </summary>
    [ObservableProperty] private bool _probeBestLioMethod;

    [ObservableProperty] private int _probeFrameCount = 6;
    [ObservableProperty] private string _probeSummary = "";

    /// <summary>
    /// Opt-in makro E2E: trajektoria → wyrównanie (georef jeśli GCP) → auto-zapis do projektu.
    /// </summary>
    [ObservableProperty] private bool _runEndToEndMacro;

    /// <summary>Klasyfikacja w makro E2E — tylko gdy zaznaczone (oraz E2E).</summary>
    [ObservableProperty] private bool _macroIncludeClassification;

    partial void OnProbeBestLioMethodChanged(bool value) => RefreshMethodHint();
    partial void OnRunEndToEndMacroChanged(bool value) => RefreshMethodHint();
    partial void OnMacroIncludeClassificationChanged(bool value) => RefreshMethodHint();

    [RelayCommand]
    private async Task DetectScannerDeviceAsync()
    {
        string? path = _rawCloud?.SourcePath;
        if (string.IsNullOrWhiteSpace(path))
            path = null;

        var hit = await ScannerDeviceDetector.DetectAsync(path, _rawCloud).ConfigureAwait(true);
        ApplyDetection(hit, sourceLabel: path ?? "(aktywna chmura)");
    }

    public async Task DetectScannerFromPathAsync(string pathOrFolder)
    {
        var hit = await ScannerDeviceDetector.DetectAsync(pathOrFolder, _rawCloud).ConfigureAwait(true);
        ApplyDetection(hit, sourceLabel: pathOrFolder);
    }

    private void ApplyDetection(ScannerDeviceHit? hit, string sourceLabel)
    {
        var rec = LioMethodAdvisor.Recommend(hit, SelectedScannerKind);
        if (hit is not null)
            SelectedScannerDevice = hit.Preset;
        else
            SelectedScannerDevice = ScannerDeviceCatalog.GenericAuto;

        if (SelectedScannerKind == ScannerKind.Auto && rec.Kind != ScannerKind.Auto)
            SelectedScannerKind = rec.Kind;

        ScannerDetectSummary =
            hit is null
                ? $"Brak dopasowania urządzenia ({Path.GetFileName(sourceLabel)}). {rec.Reason}"
                : $"Wykryto: {hit.Preset.DisplayName} [{hit.Preset.Vendor}] · {hit.Preset.Kind} · score={hit.Score} · {hit.Evidence}";

        if (ApplyRecommendedLioOnDetect)
        {
            SelectedLioMethod = PipelineMethodCatalog.FindLio(rec.Pair.Lio);
            SelectedSlamMethod = PipelineMethodCatalog.FindSlam(rec.Pair.Slam);
            AppendLog($"LIO auto: {rec.Pair.Label} ← {rec.Reason}");
        }

        AppendLog(ScannerDetectSummary);
        StatusText = ScannerDetectSummary;
        RefreshMethodHint();
    }

    partial void OnSelectedScannerDeviceChanged(ScannerDevicePreset value)
    {
        if (value is null) return;
        if (ReferenceEquals(value, ScannerDeviceCatalog.GenericAuto))
            return;
        // Ręczny override urządzenia → rekomendacja LIO (bez kasowania Auto typ skanera jeśli user trzyma Auto)
        if (ApplyRecommendedLioOnDetect)
        {
            SelectedLioMethod = PipelineMethodCatalog.FindLio(value.RecommendedLio);
            SelectedSlamMethod = PipelineMethodCatalog.FindSlam(value.RecommendedSlam);
            if (SelectedScannerKind == ScannerKind.Auto && value.Kind != ScannerKind.Auto)
                SelectedScannerKind = value.Kind;
            ScannerDetectSummary = $"Ręcznie: {value.DisplayName} → {SelectedLioMethod.ShortLabel}+{SelectedSlamMethod.ShortLabel}";
            RefreshMethodHint();
        }
    }

    private LioMethodAdvisor.Recommendation CurrentRecommendation()
    {
        ScannerDeviceHit? hit = null;
        if (SelectedScannerDevice is not null
            && !ReferenceEquals(SelectedScannerDevice, ScannerDeviceCatalog.GenericAuto))
        {
            hit = new ScannerDeviceHit
            {
                Preset = SelectedScannerDevice,
                Score = 100,
                Evidence = "UI selection",
                InferredKind = SelectedScannerDevice.Kind
            };
        }
        return LioMethodAdvisor.Recommend(hit, SelectedScannerKind);
    }

    private void ApplyMethodPair(LioMethodAdvisor.MethodPair pair)
    {
        SelectedLioMethod = PipelineMethodCatalog.FindLio(pair.Lio);
        SelectedSlamMethod = PipelineMethodCatalog.FindSlam(pair.Slam);
        RefreshMethodHint();
    }

    /// <summary>
    /// Po pipeline: opcjonalne makro E2E (georef jeśli GCP + zapis do .prj + opcjonalna klasyfikacja).
    /// </summary>
    private async Task RunEndToEndFollowUpAsync(CancellationToken ct)
    {
        if (!RunEndToEndMacro) return;

        AppendLog("Makro E2E: wyrównanie → auto-zapis" +
                  (MacroIncludeClassification ? " → klasyfikacja" : "") + "…");

        if (_gcps.Count >= 3 && _processedCloud is not null)
        {
            try
            {
                StatusText = "Makro E2E: georef GCP…";
                var kind = SelectedScannerKind == ScannerKind.Auto
                    ? PointCloudProcessingPipeline.DetectKind(_processedCloud)
                    : SelectedScannerKind;
                var geo = await Task.Run(() =>
                    PointCloudGeoreferencer.Apply(_processedCloud, _gcps, kind), ct).ConfigureAwait(true);
                _processedCloud = geo.GeoreferencedCloud;
                GeorefSummary = geo.Summary;
                AppendLog("Makro E2E georef: " + geo.Summary);
                await BuildOctreeAndShowAsync(_processedCloud, ct).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                AppendLog("Makro E2E georef pominięty: " + ex.Message);
            }
        }
        else
            AppendLog("Makro E2E: brak ≥3 GCP — pomijam georef (trajektoria już z LIO/SLAM).");

        // Auto-zapis do projektu
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            try
            {
                StatusText = "Makro E2E: zapis do projektu…";
                var cloud = _processedCloud ?? _rawCloud;
                if (cloud is not null)
                {
                    string summary = string.IsNullOrWhiteSpace(PipelineSummary) ? CloudStats : PipelineSummary;
                    var entry = await ProjectScanCloudStore.SaveAsync(
                        _projectPath, cloud,
                        _lastTrajectory.Count > 0 ? _lastTrajectory : null,
                        summary, ct).ConfigureAwait(true);
                    RefreshProjectScanSummary();
                    AppendLog($"Makro E2E zapis: {entry.Name} → {entry.LazEntry}");
                }
            }
            catch (Exception ex)
            {
                AppendLog("Makro E2E zapis: " + ex.Message);
            }
        }
        else
            AppendLog("Makro E2E: brak otwartego .prj — pomijam auto-zapis.");

        if (MacroIncludeClassification)
        {
            AppendLog("Makro E2E: klasyfikacja…");
            await ClassifyAutoAsync().ConfigureAwait(true);
        }
    }
}
