namespace GeoAPP.Models.Analysis;

public sealed class HistogramBin
{
    public double Start { get; init; }
    public double End { get; init; }
    public int Count { get; init; }
    public string Label { get; init; } = "";
}
