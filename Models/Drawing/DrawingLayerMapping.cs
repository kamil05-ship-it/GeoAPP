using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Drawing;

public sealed class DrawingLayerMapping
{
    public string SourceLayer { get; set; } = "";
    public string TargetLayerId { get; set; } = "";
    public bool Import { get; set; } = true;
    public Dictionary<string, string> AttributeMap { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
