using CommunityToolkit.Mvvm.ComponentModel;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.ViewModels;

/// <summary>Wiersz listy modeli zdalnych (status cache / download).</summary>
public partial class RemoteClassificationModelItem : ObservableObject
{
    public required RemoteClassificationModelInfo Info { get; init; }

    [ObservableProperty] private bool _isCached;
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private double _downloadProgress;
    [ObservableProperty] private string _statusText = "Nie pobrano";

    public string DisplayName => Info.Name;
    public string DetailLine => Info.DetailLine;
    public string Description => Info.Description;

    public void RefreshStatus(bool cached)
    {
        IsCached = cached;
        if (!IsDownloading)
            StatusText = cached ? "W cache" : "Nie pobrano";
        if (cached && !IsDownloading)
            DownloadProgress = 1;
        else if (!cached && !IsDownloading)
            DownloadProgress = 0;
    }
}
