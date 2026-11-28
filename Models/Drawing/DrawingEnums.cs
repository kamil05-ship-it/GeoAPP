using System;

namespace GeoAPP.Models.Drawing;

public enum DrawingGeometryKind
{
    Point,
    Line,
    Area,
    Mixed
}

public enum DrawingEntityKind
{
    Point,
    Line,
    Polyline,
    Arc,
    Circle,
    Rectangle,
    Polygon,
    Text,
    Dimension
}

public enum MapToolMode
{
    Pan,
    Select,
    Line,
    Polyline,
    Arc3Point,
    ArcCenter,
    Circle,
    Rectangle,
    Polygon,
    Text,
    Dimension,
    Parcel,
    Offset
}

[Flags]
public enum SnapModeFlags
{
    None = 0,
    Endpoint = 1,
    Midpoint = 2,
    Intersection = 4,
    Perpendicular = 8,
    Parallel = 16,
    Point = 32,
    All = Endpoint | Midpoint | Intersection | Perpendicular | Parallel | Point
}

public enum PlotPaperSize
{
    A4,
    A3
}

public enum PlotOrientation
{
    Portrait,
    Landscape
}
