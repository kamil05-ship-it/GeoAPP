using CommunityToolkit.Mvvm.ComponentModel;

namespace GeoAPP.Models;

public partial class StaticEpochRow : ObservableObject
{
    [ObservableProperty]
    private string _timeUtc = "";

    [ObservableProperty]
    private int _satelliteCount;

    [ObservableProperty]
    private string _satellites = "";
}

public partial class StaticBaselineRow : ObservableObject
{
    [ObservableProperty]
    private string _from = "";

    [ObservableProperty]
    private string _to = "";

    [ObservableProperty]
    private string _deltaX = "";

    [ObservableProperty]
    private string _deltaY = "";

    [ObservableProperty]
    private string _sigmaX = "0.01";

    [ObservableProperty]
    private string _sigmaY = "0.01";
}

public partial class StaticNetworkPointRow : ObservableObject
{
    [ObservableProperty]
    private string _number = "";

    [ObservableProperty]
    private string _approxX = "";

    [ObservableProperty]
    private string _approxY = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FixedLabel))]
    private bool _isFixed;

    public string FixedLabel => IsFixed ? "stały" : "";

    [ObservableProperty]
    private string _adjustedX = "";

    [ObservableProperty]
    private string _adjustedY = "";

    [ObservableProperty]
    private string _source = "";
}
