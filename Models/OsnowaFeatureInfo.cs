using System.Collections.Generic;

namespace GeoAPP.Models;

public sealed class OsnowaFeatureInfo
{
    public string Number { get; init; } = "";
    public string ClassName { get; init; } = "";
    public string LayerTitle { get; init; } = "";
    public string SourceCrsCode { get; init; } = "EPSG:2180";
    public string SourceCrsName { get; init; } = "PL-1992 (EPSG:2180)";
    public string? X { get; init; }
    public string? Y { get; init; }
    public string? HEvrf2007 { get; init; }
    public string? HKron86 { get; init; }
    public string HeightSystemName { get; init; } = "PL-EVRF2007-NH";
    public string? Stabilization { get; init; }
    public string? MarkerState { get; init; }
    public string? SketchUrl { get; init; }
    public IReadOnlyDictionary<string, string> Attributes { get; init; } =
        new Dictionary<string, string>();
}
