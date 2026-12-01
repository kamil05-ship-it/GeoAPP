using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using GeoAPP.Services.Drone;

namespace GeoAPP.ViewModels;

public partial class DroneTrajectoryMarkerItem : ObservableObject
{
    public string PhotoId { get; }
    public string FileName { get; }
    public string FilePath { get; }
    public double X { get; }
    public double Y { get; }
    public double Z { get; }
    public int OrderIndex { get; }
    public string Source { get; }

    [ObservableProperty] private bool _isRejected;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isHovered;
    [ObservableProperty] private Bitmap? _thumbnail;

    public DroneTrajectoryMarkerItem(DroneTrajectoryCleanBuilder.Marker marker)
    {
        PhotoId = marker.PhotoId;
        FileName = marker.FileName;
        FilePath = marker.FilePath;
        X = marker.X;
        Y = marker.Y;
        Z = marker.Z;
        OrderIndex = marker.OrderIndex;
        Source = marker.Source;
        _isRejected = marker.Rejected;
    }

    public string HoverLabel =>
        $"{OrderIndex + 1}. {FileName}" + (IsRejected ? " · ODRZUCONE" : "");
}
