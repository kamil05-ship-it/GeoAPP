using CommunityToolkit.Mvvm.ComponentModel;
using GeoAPP.Models.Drone;

namespace GeoAPP.ViewModels;

public partial class DronePhotoItem : ObservableObject
{
    public DronePhoto Photo { get; }

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isRejected;

    public DronePhotoItem(DronePhoto photo)
    {
        Photo = photo;
        _isRejected = photo.Rejected;
    }

    public string FileName => Photo.FileName;
    public string StatusLabel => Photo.StatusLabel;
    public string StatusNotes => Photo.StatusNotes;
    public string GnssLabel => Photo.HasGnss
        ? $"{Photo.LatitudeDeg:F6}, {Photo.LongitudeDeg:F6}" +
          (Photo.AltitudeM is double a ? $" · H={a:F1} m" : "") +
          (string.IsNullOrEmpty(Photo.GnssSource) ? "" : $" ({Photo.GnssSource})")
        : "—";
    public string ExifLabel
    {
        get
        {
            if (!Photo.HasExif) return "brak EXIF";
            var fl = Photo.FocalLengthMm is double f ? $"{f:F1} mm" : "? mm";
            var size = Photo.WidthPx > 0 ? $"{Photo.WidthPx}×{Photo.HeightPx}" : "?";
            return $"{size} · {fl}";
        }
    }

    partial void OnIsRejectedChanged(bool value)
    {
        Photo.Rejected = value;
        OnPropertyChanged(nameof(StatusLabel));
    }

    public void RefreshLabels()
    {
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(StatusNotes));
        OnPropertyChanged(nameof(GnssLabel));
        OnPropertyChanged(nameof(ExifLabel));
    }
}
