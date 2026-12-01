using CommunityToolkit.Mvvm.ComponentModel;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.ViewModels;

/// <summary>Wiersz listy presetów scene AI (cache / licencja / rodzaj).</summary>
public partial class SceneAiModelItem : ObservableObject
{
    public required SceneAiModelInfo Info { get; init; }

    [ObservableProperty] private bool _isCached;
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private double _downloadProgress;
    [ObservableProperty] private string _statusText = "Nie pobrano";

    public string DisplayName => Info.Name;
    public string DetailLine => Info.DetailLine;
    public string Description => Info.Description;
    public string LicenseLine =>
        string.IsNullOrWhiteSpace(Info.LicenseNote) ? Info.License : Info.License + " — " + Info.LicenseNote;
    public string KindBadge => Info.Kind + (Info.IsClassical ? " · builtin" : " · " + Info.Hub);

    public void RefreshStatus(bool cached)
    {
        IsCached = cached;
        if (!IsDownloading)
        {
            StatusText = Info.IsClassical
                ? "Builtin"
                : cached ? "W cache" : "Nie pobrano";
            DownloadProgress = cached || Info.IsClassical ? 1 : 0;
        }
    }
}
