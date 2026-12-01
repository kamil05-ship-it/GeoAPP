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
    Dimension,
    Symbol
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
    DimensionAngle,
    Parcel,
    Offset,
    Symbol
}

/// <summary>Baza GML / warstwa regulacyjna (rozporządzenia GUGiK).</summary>
public enum GmlDatabaseKind
{
    None = 0,
    Custom = 1,
    Bdot = 2,
    Gesut = 3,
    Egib = 4,
    Dzialki = 5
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
