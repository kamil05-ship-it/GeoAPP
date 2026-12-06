using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GeoAPP.Models;

public partial class NamedCoordRow : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _x = "";
    [ObservableProperty] private string _y = "";
    [ObservableProperty] private string _h = "";
}

public partial class HelmertPairRow : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _sourceX = "";
    [ObservableProperty] private string _sourceY = "";
    [ObservableProperty] private string _targetX = "";
    [ObservableProperty] private string _targetY = "";
}

public partial class LevelingSightRow : ObservableObject
{
    [ObservableProperty] private string _fromStation = "";
    [ObservableProperty] private string _toPoint = "";
    [ObservableProperty] private string _backsight = "";
    [ObservableProperty] private string _foresight = "";
    [ObservableProperty] private string _distance = "";
}

/// <summary>Wiersz diagnostyki błędów niwelacji (czerwony = gruby, żółty = systematyczny).</summary>
public partial class LevelingErrorFlagRow : ObservableObject
{
    [ObservableProperty] private string _color = "";
    [ObservableProperty] private string _scope = "";
    [ObservableProperty] private string _label = "";
    [ObservableProperty] private string _test = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private IBrush _brush = Brushes.OrangeRed;
}

public partial class LevelingSurfaceSightRow : ObservableObject
{
    [ObservableProperty] private string _point = "";
    [ObservableProperty] private string _foresight = "";
    [ObservableProperty] private string _distance = "";
}

public partial class LevelingDemPointRow : ObservableObject
{
    [ObservableProperty] private string _point = "";
    [ObservableProperty] private string _x = "";
    [ObservableProperty] private string _y = "";
    [ObservableProperty] private string _h = "";
}

public partial class PolygonVertexRow : ObservableObject
{
    [ObservableProperty] private string? _pointNumber;
    [ObservableProperty] private string _x = "";
    [ObservableProperty] private string _y = "";
    [ObservableProperty] private string _h = "";
}

public partial class GnssCalibrationPairRow : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string? _gnssPoint;
    [ObservableProperty] private string _gnssX = "";
    [ObservableProperty] private string _gnssY = "";
    [ObservableProperty] private string? _controlPoint;
    [ObservableProperty] private string _controlX = "";
    [ObservableProperty] private string _controlY = "";
}

public partial class EpochAngleCompareRow : ObservableObject
{
    [ObservableProperty] private string _label = "";
    [ObservableProperty] private string _epoch1 = "";
    [ObservableProperty] private string _epoch2 = "";
}

public partial class StationDirectionRow : ObservableObject
{
    [ObservableProperty] private string _target = "";
    [ObservableProperty] private string _direction = "";
    [ObservableProperty] private string _reduced = "";
}

public partial class FreeStationObsRow : ObservableObject
{
    [ObservableProperty] private string? _targetPoint;
    [ObservableProperty] private string _targetName = "";
    [ObservableProperty] private string _x = "";
    [ObservableProperty] private string _y = "";
    /// <summary>Kierunek | Odległość | Kąt</summary>
    [ObservableProperty] private string _kind = "Kierunek";
    [ObservableProperty] private string _value = "";
    [ObservableProperty] private string _sigma = "";
    [ObservableProperty] private string? _referencePoint;
    [ObservableProperty] private string _referenceName = "";
}

public partial class FreeStationShotRow : ObservableObject
{
    [ObservableProperty] private string _number = "";
    [ObservableProperty] private string _code = "WS";
    [ObservableProperty] private string _angle = "";
    [ObservableProperty] private string _distance = "";
    [ObservableProperty] private string _h = "";
    [ObservableProperty] private string _resultX = "";
    [ObservableProperty] private string _resultY = "";
}

/// <summary>Wiersz obserwacji wcięcia przestrzennego (kierunek / zenit / skośna).</summary>
public partial class SpatialIntersectionObsRow : ObservableObject
{
    [ObservableProperty] private string? _pointNumber;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _x = "";
    [ObservableProperty] private string _y = "";
    [ObservableProperty] private string _h = "";
    [ObservableProperty] private string _direction = "";
    [ObservableProperty] private string _zenith = "";
    [ObservableProperty] private string _slope = "";
    [ObservableProperty] private string _instrumentHeight = "1.5";
    [ObservableProperty] private string _targetHeight = "0";
    [ObservableProperty] private string _sigmaDir = "";
    [ObservableProperty] private string _sigmaZenith = "";
    [ObservableProperty] private string _sigmaSlope = "0.005";
}

/// <summary>Wiersz wiązki fotogrametrycznego wcięcia przestrzennego.</summary>
public partial class PhotoSpaceRayRow : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _cameraX = "";
    [ObservableProperty] private string _cameraY = "";
    [ObservableProperty] private string _cameraZ = "";
    [ObservableProperty] private string _omega = "0";
    [ObservableProperty] private string _phi = "0";
    [ObservableProperty] private string _kappa = "0";
    [ObservableProperty] private string _focal = "";
    [ObservableProperty] private string _principalX = "0";
    [ObservableProperty] private string _principalY = "0";
    [ObservableProperty] private string _imageX = "";
    [ObservableProperty] private string _imageY = "";
    [ObservableProperty] private string _k1 = "";
    [ObservableProperty] private string _k2 = "";
    [ObservableProperty] private string _k3 = "";
    [ObservableProperty] private string _p1 = "";
    [ObservableProperty] private string _p2 = "";
    [ObservableProperty] private string _weight = "1";
}

public partial class AxisVertexRow : ObservableObject
{
    [ObservableProperty] private string? _pointNumber;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _x = "";
    [ObservableProperty] private string _y = "";
    [ObservableProperty] private string _h = "";
    [ObservableProperty] private string _station = "";
}

public partial class ProfileSampleRow : ObservableObject
{
    [ObservableProperty] private string _label = "";
    [ObservableProperty] private string _station = "";
    [ObservableProperty] private string _h = "";
}

public partial class SetPointRow : ObservableObject
{
    [ObservableProperty] private string _number = "";
    [ObservableProperty] private string _x = "";
    [ObservableProperty] private string _y = "";
    [ObservableProperty] private string _h = "";
    [ObservableProperty] private string _epoch = "";
}

public partial class LevelingNetworkObsRow : ObservableObject
{
    [ObservableProperty] private string _from = "";
    [ObservableProperty] private string _to = "";
    [ObservableProperty] private string _deltaH = "";
    [ObservableProperty] private string _distance = "";
    [ObservableProperty] private string _sigma = "";
}

public partial class FixedHeightRow : ObservableObject
{
    [ObservableProperty] private string? _pointNumber;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _height = "";
}

public partial class SheetRow : ObservableObject
{
    [ObservableProperty] private string _station = "";
    [ObservableProperty] private string _target = "";
    [ObservableProperty] private string _kind = "";
    [ObservableProperty] private string _value = "";
    [ObservableProperty] private string _result = "";
}
