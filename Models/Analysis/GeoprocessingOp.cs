namespace GeoAPP.Models.Analysis;

/// <summary>Operacje QGIS-like Vector → Geoprocessing (0.2.1 / 0.2.2).</summary>
public enum GeoprocessingOp
{
    Buffer = 0,
    Intersection = 1,
    Clip = 2,
    Union = 3,
    Difference = 4
}
