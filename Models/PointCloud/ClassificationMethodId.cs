namespace GeoAPP.Models.PointCloud;

public enum ClassificationMethodId
{
    /// <summary>CSF-lite ground + height strata + intensity (built-in).</summary>
    CsfHeightIntensity = 0,
    /// <summary>Prosty podział wysokości względem lokalnego minimum Z.</summary>
    HeightStrata = 1,
    /// <summary>Próg intensywności + wysokość (nawierzchnia / roślinność).</summary>
    IntensityHeight = 2,
    /// <summary>Wczytany / wytrenowany model użytkownika (ensemble drzew).</summary>
    TrainedModel = 3,
}
