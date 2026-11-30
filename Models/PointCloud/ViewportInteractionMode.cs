namespace GeoAPP.Models.PointCloud;

public enum ViewportInteractionMode
{
    /// <summary>Orbit / pan / zoom kamery.</summary>
    Navigate = 0,
    /// <summary>Po auto-wyrównaniu: LMB obraca ruchomą chmurę, Shift/MMB przesuwa.</summary>
    FineTune = 1
}
