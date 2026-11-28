namespace GeoAPP.Models.Drawing;

public sealed class DrawingStyle
{
    public string StrokeColor { get; set; } = "#4FC3F7";
    public double StrokeWidth { get; set; } = 1.5;
    public string FillColor { get; set; } = "#334FC3F7";
    public bool FillEnabled { get; set; }
    public string Symbol { get; set; } = "Circle";
    public double SymbolSize { get; set; } = 6;
    public double TextHeight { get; set; } = 2.5;

    public DrawingStyle Clone() => new()
    {
        StrokeColor = StrokeColor,
        StrokeWidth = StrokeWidth,
        FillColor = FillColor,
        FillEnabled = FillEnabled,
        Symbol = Symbol,
        SymbolSize = SymbolSize,
        TextHeight = TextHeight
    };
}
