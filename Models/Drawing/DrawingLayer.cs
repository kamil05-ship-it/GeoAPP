using System;

namespace GeoAPP.Models.Drawing;

public sealed class DrawingLayer
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Warstwa";
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; }
    public int DrawOrder { get; set; }
    public DrawingGeometryKind GeometryKind { get; set; } = DrawingGeometryKind.Mixed;
    public DrawingStyle Style { get; set; } = new();
    /// <summary>Przezroczystość warstwy 0…1.</summary>
    public double Opacity { get; set; } = 1.0;
    public LayerRendererMode RendererMode { get; set; } = LayerRendererMode.SingleSymbol;
    /// <summary>Pole atrybutu dla renderera kategoryzowanego / stopniowanego.</summary>
    public string RendererField { get; set; } = "";
    public int GraduatedClasses { get; set; } = 5;
    public bool ShowLabels { get; set; }
    /// <summary>Opcjonalny folder / grupa warstw.</summary>
    public string? GroupId { get; set; }
    public string? GroupName { get; set; }
    public bool IsProjectPointsLayer { get; set; }
    public bool IsSystem { get; set; }
    /// <summary>Przynależność do bazy GML (BDOT/GESUT/EGiB/działki) lub warstwa własna.</summary>
    public GmlDatabaseKind GmlDatabase { get; set; } = GmlDatabaseKind.None;
    /// <summary>Pozwala rysować linie/tekst bez obiektu bazy (warstwy własne).</summary>
    public bool AllowsFreeGeometry { get; set; }

    public DrawingLayer Clone() => new()
    {
        Id = Id,
        Name = Name,
        IsVisible = IsVisible,
        IsLocked = IsLocked,
        DrawOrder = DrawOrder,
        GeometryKind = GeometryKind,
        Style = Style.Clone(),
        Opacity = Opacity,
        RendererMode = RendererMode,
        RendererField = RendererField,
        GraduatedClasses = GraduatedClasses,
        ShowLabels = ShowLabels,
        GroupId = GroupId,
        GroupName = GroupName,
        IsProjectPointsLayer = IsProjectPointsLayer,
        IsSystem = IsSystem,
        GmlDatabase = GmlDatabase,
        AllowsFreeGeometry = AllowsFreeGeometry
    };
}
