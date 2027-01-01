namespace GeoAPP.Models.PointCloud;

/// <summary>Niezależne narzędzia czyszczenia chmury TLS/MLS (nie jeden „blob”): okna / wysoko / nisko / obiekt-NMPT.</summary>
public sealed class PointCloudDenoiseOptions
{
    public bool EnableWindowReflection { get; set; }
    /// <summary>Głębokość za fasadą (m) uważana za odbicie wewnętrzne.</summary>
    public double WindowReflectionDepthMeters { get; set; } = 4.0;
    /// <summary>Min. planarity fasady (0–1) do traktowania ściany jako szkło/fasada.</summary>
    public float WindowFacadePlanarityMin { get; set; } = 0.42f;
    /// <summary>Max. lokalna gęstość sąsiadów (rzadkie duchy za oknem).</summary>
    public int WindowMaxNeighbors { get; set; } = 4;
    public double WindowNeighborRadiusMeters { get; set; } = 0.45;

    /// <summary>Osobne czyszczenie odbić TLS w otworach drzwi i okien. Nie zastępuje filtra okien.</summary>
    public bool EnableTlsReflection { get; set; }
    /// <summary>Komórka XY fasady (m).</summary>
    public double TlsReflectionCellMeters { get; set; } = 0.20;
    /// <summary>Głębokość za otworem, w której szukamy odbicia (m).</summary>
    public double TlsReflectionDepthMeters { get; set; } = 4.0;
    /// <summary>Gdy punkt stacji zewnętrznej leży bliżej niż ten dystans od skanu wewnętrznego, zostaje (m).</summary>
    public double TlsReflectionMatchMeters { get; set; } = 0.08;
    /// <summary>Grubość pasa przy płaszczyźnie otworu (m). Zachowane dla zgodności.</summary>
    public double TlsReflectionSlabMeters { get; set; } = 0.55;
    /// <summary>Usuń pierścienie stacji wewnętrznej na gruncie przed otworem.</summary>
    public bool TlsReflectionGroundRing { get; set; } = true;
    /// <summary>Krok próbkowania przy detekcji fasady na dużej chmurze. 1 = pełna gęstość.</summary>
    public int TlsReflectionSampleStride { get; set; } = 1;

    public bool EnableClipTooHigh { get; set; }
    /// <summary>true = próg HAG względem DEM; false = absolutne Z z linii / pick.</summary>
    public bool ClipHighUseHagThreshold { get; set; } = true;
    /// <summary>HAG powyżej którego punkt = szum wysoki (gdy UseHagThreshold).</summary>
    public double ClipHighHagMeters { get; set; } = 45.0;
    /// <summary>Absolutne Z max (gdy linia / pick; NaN = nieustawione).</summary>
    public double ClipHighAbsoluteZ { get; set; } = double.NaN;

    public bool EnableClipBelowGround { get; set; }
    public bool ClipLowUseHagThreshold { get; set; } = true;
    /// <summary>HAG poniżej którego punkt = szum niski (np. −0.4).</summary>
    public double ClipLowHagMeters { get; set; } = -0.40;
    public double ClipLowAbsoluteZ { get; set; } = double.NaN;

    /// <summary>
    /// 4) Obiekt / NMPT-buffer: siatka gęstych regionów → wierzchołek obiektu + bufor → usuń punkty powyżej.
    /// </summary>
    public bool EnableObjectNmptBuffer { get; set; }
    /// <summary>Offset powyżej wierzchołka gęstego obiektu (m); domyślnie 0.5.</summary>
    public double ObjectNmptBufferMeters { get; set; } = 0.5;
    /// <summary>Rozmiar komórki XY siatki obiektów (m). ≤0 = auto z gęstości chmury.</summary>
    public double ObjectNmptCellMeters { get; set; } = 0;
    /// <summary>Min. punktów w komórce, by uznać ją za gęsty obiekt (dach/korona/…).</summary>
    public int ObjectNmptMinPointsPerCell { get; set; } = 8;
    /// <summary>Wysokość binu pionowego (m) przy szukaniu najwyższej gęstej warstwy.</summary>
    public double ObjectNmptVerticalBinMeters { get; set; } = 0.25;
    /// <summary>Min. punktów w binie Z uznawanym za „gęsty” (wierzchołek obiektu).</summary>
    public int ObjectNmptMinPointsPerBin { get; set; } = 3;

    /// <summary>Gdy true — usuń punkty; false — oznacz ASPRS HighNoise / LowPointNoise.</summary>
    public bool RemovePoints { get; set; } = true;
}
