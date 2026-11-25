namespace GeoAPP.Models;

public sealed class DxfLayerImportOption(string layerName, int pointCount)
{
    public string LayerName { get; } = layerName;
    public int PointCount { get; } = pointCount;
    public bool IsSelected { get; set; } = true;
}
