namespace GeoAPP.Models.PointCloud;

public enum ViewportInteractionMode
{
    /// <summary>Orbit / pan / zoom kamery.</summary>
    Navigate = 0,
    /// <summary>Po auto-wyrównaniu: LMB obraca ruchomą chmurę, Shift/MMB przesuwa.</summary>
    FineTune = 1,
    /// <summary>Klik: ustaw linię Z max (clip za wysoko) z najbliższego punktu.</summary>
    PickHighZLine = 2,
    /// <summary>Klik: ustaw linię Z min (clip poniżej gruntu) z najbliższego punktu.</summary>
    PickLowZLine = 3,
}
