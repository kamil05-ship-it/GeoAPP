namespace GeoAPP.Models.Analysis;

public sealed class AnalysisLayerOption
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public int FeatureCount { get; init; }

    public override string ToString() =>
        FeatureCount > 0 ? $"{Name} ({FeatureCount})" : Name;
}
