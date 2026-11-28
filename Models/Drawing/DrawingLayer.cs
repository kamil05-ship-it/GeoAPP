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
    /// <summary>Opcjonalny folder / grupa warstw.</summary>
    public string? GroupId { get; set; }
    public string? GroupName { get; set; }
    public bool IsProjectPointsLayer { get; set; }
    public bool IsSystem { get; set; }

    public DrawingLayer Clone() => new()
    {
        Id = Id,
        Name = Name,
        IsVisible = IsVisible,
        IsLocked = IsLocked,
        DrawOrder = DrawOrder,
        GeometryKind = GeometryKind,
        Style = Style.Clone(),
        GroupId = GroupId,
        GroupName = GroupName,
        IsProjectPointsLayer = IsProjectPointsLayer,
        IsSystem = IsSystem
    };
}
