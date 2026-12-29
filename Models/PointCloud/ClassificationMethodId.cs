namespace GeoAPP.Models.PointCloud;

public enum ClassificationMethodId
{
    /// <summary>★ CSF grunt + cechy własności (planarity) + intensywność — zalecane.</summary>
    GeoAppHybrid = 0,
    /// <summary>CSF-lite ground + height strata + intensity (built-in).</summary>
    CsfHeightIntensity = 1,
    /// <summary>Prosty podział wysokości względem lokalnego minimum Z.</summary>
    HeightStrata = 2,
    /// <summary>Próg intensywności + wysokość (nawierzchnia / roślinność).</summary>
    IntensityHeight = 3,
    /// <summary>PMF* — Progressive Morphological Filter (Zhang) z HAG/intensywnością.</summary>
    ProgressiveMorphological = 4,
    /// <summary>SMRF* — Simple Morphological Filter (Pingel) + strata GeoAPP.</summary>
    SmrfStyle = 5,
    /// <summary>PTD* — Progressive TIN Densification lite (Axelsson-style) + intensywność.</summary>
    ProgressiveTinLite = 6,
    /// <summary>Eigen* — cechy geometryczne PCA w sąsiedztwie (Weinmann/Hackel-style).</summary>
    EigenGeometric = 7,
    /// <summary>Wczytany / wytrenowany model użytkownika (ensemble drzew).</summary>
    TrainedModel = 8,
    /// <summary>Ensemble specjalistów one-class (klasa vs rest) — urban F1≥90%.</summary>
    SpecialistEnsemble = 9,
    /// <summary>Tylko drzewa (ASPRS 5): reszta → Unclassified. One-class + geometry scrub.</summary>
    TreesOnly = 10,
    /// <summary>Tylko pojazdy (ASPRS 19): reszta → Unclassified. One-class + HAG/zwartość mask.</summary>
    VehiclesOnly = 11,
    /// <summary>Tylko płoty (ASPRS 13): reszta → Unclassified.</summary>
    FencesOnly = 12,
    /// <summary>Tylko słupy (GeoAPP 65): reszta → Unclassified.</summary>
    PolesOnly = 13,
    /// <summary>Tylko piesi w ruchu / osoby (GeoAPP 66): reszta → Unclassified.</summary>
    PeopleOnly = 14,
}
