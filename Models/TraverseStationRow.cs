using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GeoAPP.Models;

public partial class TraverseStationRow : ObservableObject
{
    private static readonly IBrush NormalBackground = new SolidColorBrush(Color.Parse("#18181A"));
    private static readonly IBrush ConnectionBackground = new SolidColorBrush(Color.Parse("#152530"));
    private static readonly IBrush NormalBorder = new SolidColorBrush(Color.Parse("#333333"));
    private static readonly IBrush ConnectionBorder = new SolidColorBrush(Color.Parse("#3D7EA6"));

    [ObservableProperty]
    private string _number = "";

    [ObservableProperty]
    private string _angle = "";

    [ObservableProperty]
    private string _distance = "";

    [ObservableProperty]
    private string _computedX = "";

    [ObservableProperty]
    private string _computedY = "";

    [ObservableProperty]
    private string _roleLabel = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowBackground))]
    [NotifyPropertyChangedFor(nameof(RowBorderBrush))]
    private bool _isConnectionPoint;

    public IBrush RowBackground => IsConnectionPoint ? ConnectionBackground : NormalBackground;
    public IBrush RowBorderBrush => IsConnectionPoint ? ConnectionBorder : NormalBorder;
}
