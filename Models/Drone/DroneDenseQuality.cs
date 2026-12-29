namespace GeoAPP.Models.Drone;

/// <summary>
/// Poziomy jakości dense (wzorzec fotogrametria mild/medium/aggressive) — własne progi C#.
/// </summary>
public enum DenseQualityTier
{
    /// <summary>Szybki podgląd: gruba komórka, niski limit siatki.</summary>
    Preview = 0,
    /// <summary>Domyślny balans jakość/czas.</summary>
    Medium = 1,
    /// <summary>Agresywny: drobna siatka, filtr confidence (≥2 widoki).</summary>
    High = 2
}

public sealed class DenseQualitySettings
{
    public DenseQualityTier Tier { get; init; } = DenseQualityTier.Medium;
    public double CellScale { get; init; } = 1.0;
    public int MaxGridSide { get; init; } = 400;
    public int MinViews { get; init; } = 0;
    public double ConfidenceFloor { get; init; } = 0;
    public string Label { get; init; } = "Medium";

    public static DenseQualitySettings For(DenseQualityTier tier) => tier switch
    {
        DenseQualityTier.Preview => new DenseQualitySettings
        {
            Tier = DenseQualityTier.Preview,
            CellScale = 2.2,
            MaxGridSide = 120,
            MinViews = 0,
            ConfidenceFloor = 0,
            Label = "Preview"
        },
        DenseQualityTier.High => new DenseQualitySettings
        {
            Tier = DenseQualityTier.High,
            CellScale = 0.55,
            MaxGridSide = 640,
            MinViews = 2,
            ConfidenceFloor = 0.35,
            Label = "High"
        },
        _ => new DenseQualitySettings
        {
            Tier = DenseQualityTier.Medium,
            CellScale = 1.0,
            MaxGridSide = 720,
            MinViews = 0,
            ConfidenceFloor = 0,
            Label = "Medium"
        }
    };
}
