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
    Symbol,
    /// <summary>Pojedynczy punkt (obiekt GML punktowy).</summary>
    Point,
    /// <summary>Rysowanie poligonu ze szafurą (kreskowaniem).</summary>
    Szafur,
    /// <summary>Edycja kształtu zaznaczonej szafury (przeciąganie wierzchołków).</summary>
    EditSzafurShape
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

/// <summary>
/// Operacja w GML różnicowym (cykl życia GUGiK: I = nowy, U = zmiana wersji, D = archiwizacja).
/// </summary>
public enum GmlChangeOperation
{
    /// <summary>Obiekt bazowy bez lokalnej zmiany (nie trafia do eksportu różnicowego).</summary>
    Unchanged = 0,
    /// <summary>Insert — startObiekt / startWersjaObiekt.</summary>
    Insert = 1,
    /// <summary>Update — nowa wersja (startWersjaObiekt).</summary>
    Update = 2,
    /// <summary>Delete — koniecObiekt / koniecWersjaObiekt.</summary>
    Delete = 3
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
