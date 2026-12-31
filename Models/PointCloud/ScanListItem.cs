using CommunityToolkit.Mvvm.ComponentModel;

namespace GeoAPP.Models.PointCloud;

/// <summary>Jeden wczytany skan na liście składania i widoczności.</summary>
public partial class ScanListItem : ObservableObject
{
    public ushort StationId { get; }
    public string Name { get; }
    public string Path { get; }
    public int PointCount { get; }

    [ObservableProperty] private bool _isVisible = true;
    [ObservableProperty] private bool _isAssembled;
    [ObservableProperty] private bool _isSelected;

    public ScanListItem(ushort stationId, string name, string path, int pointCount, bool assembled)
    {
        StationId = stationId;
        Name = name;
        Path = path;
        PointCount = pointCount;
        _isAssembled = assembled;
    }

    public string Caption =>
        $"{Name}  ·  {PointCount:N0} pkt  ·  {(IsAssembled ? "złożony" : "niezłożony")}";

    partial void OnIsAssembledChanged(bool value) => OnPropertyChanged(nameof(Caption));
}
