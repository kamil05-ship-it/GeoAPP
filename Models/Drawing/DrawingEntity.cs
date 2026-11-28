using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace GeoAPP.Models.Drawing;

public sealed class DrawingEntity
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string LayerId { get; set; } = "";
    public DrawingEntityKind Kind { get; set; }
    public List<MapVertex> Vertices { get; set; } = [];
    public double? Radius { get; set; }
    public double? StartAngleDeg { get; set; }
    public double? EndAngleDeg { get; set; }
    public string? Text { get; set; }
    public double TextHeight { get; set; } = 2.5;
    public string? LinkedPointNumber { get; set; }
    public string? DimensionKind { get; set; }
    /// <summary>Kod obiektu z rozporządzenia (np. OT_SKJZ_L, GES_PrzewodWodociagowy) lub kod symbolu.</summary>
    public string? ObjectCode { get; set; }
    /// <summary>Kod symbolu kartograficznego (np. NORTH, K-1).</summary>
    public string? SymbolCode { get; set; }
    public double RotationDeg { get; set; }
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool IsSelected { get; set; }

    public DrawingEntity Clone() => new()
    {
        Id = Id,
        LayerId = LayerId,
        Kind = Kind,
        Vertices = Vertices.Select(v => v.Clone()).ToList(),
        Radius = Radius,
        StartAngleDeg = StartAngleDeg,
        EndAngleDeg = EndAngleDeg,
        Text = Text,
        TextHeight = TextHeight,
        LinkedPointNumber = LinkedPointNumber,
        DimensionKind = DimensionKind,
        ObjectCode = ObjectCode,
        SymbolCode = SymbolCode,
        RotationDeg = RotationDeg,
        Attributes = new Dictionary<string, string>(Attributes, StringComparer.OrdinalIgnoreCase),
        IsSelected = IsSelected
    };
}
