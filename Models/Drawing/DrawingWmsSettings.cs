namespace GeoAPP.Models.Drawing;

public sealed class DrawingWmsSettings
{
    public bool Enabled { get; set; }
    public string Url { get; set; } = "https://mapy.geoportal.gov.pl/wss/service/PZGIK/ORTO/WMS/StandardResolution";
    public string Layers { get; set; } = "Raster";
    public string Crs { get; set; } = "EPSG:2180";
    public double Opacity { get; set; } = 0.85;
    public int DrawOrder { get; set; } = -100;
    public int MinZoomScale { get; set; } = 50;
    public int MaxZoomScale { get; set; } = 500000;
    public bool UseTileCache { get; set; } = true;

    public DrawingWmsSettings Clone() => new()
    {
        Enabled = Enabled,
        Url = Url,
        Layers = Layers,
        Crs = Crs,
        Opacity = Opacity,
        DrawOrder = DrawOrder,
        MinZoomScale = MinZoomScale,
        MaxZoomScale = MaxZoomScale,
        UseTileCache = UseTileCache
    };
}
