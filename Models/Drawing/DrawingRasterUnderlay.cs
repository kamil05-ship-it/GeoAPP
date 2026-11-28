namespace GeoAPP.Models.Drawing;

public sealed class DrawingRasterUnderlay
{
    public bool Enabled { get; set; }
    public string FilePath { get; set; } = "";
    public double Opacity { get; set; } = 0.75;
    public int DrawOrder { get; set; } = -90;
    public double MinX { get; set; }
    public double MinY { get; set; }
    public double MaxX { get; set; }
    public double MaxY { get; set; }

    public DrawingRasterUnderlay Clone() => new()
    {
        Enabled = Enabled,
        FilePath = FilePath,
        Opacity = Opacity,
        DrawOrder = DrawOrder,
        MinX = MinX,
        MinY = MinY,
        MaxX = MaxX,
        MaxY = MaxY
    };
}
