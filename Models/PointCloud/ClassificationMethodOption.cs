using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Models.PointCloud;

public sealed class ClassificationMethodOption
{
    public required ClassificationMethodId Id { get; init; }
    public required string Key { get; init; }
    public required string DisplayName { get; init; }
    public required string ShortLabel { get; init; }
    public required string Description { get; init; }
    public bool IsRecommended { get; init; }
}

public static class ClassificationMethodCatalog
{
    public static IReadOnlyList<ClassificationMethodOption> Methods { get; } =
    [
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.GeoAppHybrid,
            Key = "cls-hybrid",
            IsRecommended = true,
            ShortLabel = "Hybrid★",
            DisplayName = "★ GeoAPP Hybrid (zalecane)",
            Description =
                "Najlepszy domyślny: CSF-lite grunt + PCA (planarity/linearity/scattering) + intensywność + morfologia urban. " +
                "Klasy: grunt, nawierzchnia, chodnik, pojazd, płot, słup, pieszy, roślinność, drzewa, budynek — metryki F1 w smoke."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.CsfHeightIntensity,
            Key = "cls-csf",
            ShortLabel = "CSF-lite",
            DisplayName = "CSF-lite + HAG + intensywność",
            Description =
                "Cloth Simulation Filter lite: lokalne „sukno” (min-Z + wygładzenie) → grunt, potem warstwy HAG i intensywność."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.ProgressiveMorphological,
            Key = "cls-pmf",
            ShortLabel = "PMF*",
            DisplayName = "PMF* (morphological)",
            Description =
                "Progressive Morphological Filter (Zhang): rosnące okno otwarcia morfologicznego + próg wysokości. " +
                "Udoskonalenie GeoAPP: strata HAG + intensywność (nawierzchnia) + cleanup. *nie port 1:1."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.SmrfStyle,
            Key = "cls-smrf",
            ShortLabel = "SMRF*",
            DisplayName = "SMRF* (slope morphological)",
            Description =
                "Simple Morphological Filter (Pingel): otwarcie + próg zależny od nachylenia. " +
                "Udoskonalenie: klasy ASPRS z HAG/intensywnością. *nie port 1:1."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.ProgressiveTinLite,
            Key = "cls-ptd",
            ShortLabel = "PTD*",
            DisplayName = "PTD* (TIN densify lite)",
            Description =
                "Progressive TIN densification lite (Axelsson-style): nasiona niskich punktów → zagęszczanie powierzchni. " +
                "Udoskonalenie: aproksymacja DEM + intensywność/road. *nie port 1:1."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.EigenGeometric,
            Key = "cls-eigen",
            ShortLabel = "Eigen*",
            DisplayName = "Eigen* (PCA geometry)",
            Description =
                "Cechy geometryczne z wartości własnych kowariancji w sąsiedztwie (planarity / linearity / scattering). " +
                "Urban: pojazd / płot / chodnik / drzewa + HAG. Inspiracja Weinmann/Hackel. *nie port 1:1."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.HeightStrata,
            Key = "cls-hag",
            ShortLabel = "HAG",
            DisplayName = "Warstwy wysokości (HAG)",
            Description = "Szybki podział względem lokalnego minimum Z — bez morfologii i bez PCA."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.IntensityHeight,
            Key = "cls-inten",
            ShortLabel = "Intensywność",
            DisplayName = "Intensywność + wysokość",
            Description = "Próg mediany intensywności + HAG: nawierzchnia / grunt / roślinność / budynek."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.TrainedModel,
            Key = "cls-model",
            ShortLabel = "Model",
            DisplayName = "Model (użytkownik / open weights)",
            Description =
                "Wytrenowany, wczytany z pliku lub pobrany z internetu ensemble drzew (.geoapp-cls.json) " +
                "na cechach HAG + intensywność. Katalog open-weights: ALS/MLS/TLS (MIT)."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.SpecialistEnsemble,
            Key = "cls-specialists",
            ShortLabel = "Specjaliści",
            DisplayName = "Specjaliści one-class (urban F1≥90%)",
            Description =
                "Siedem ekspertów one-class (grunt / pojazd / niska roślinność / drzewa / budynek / chodnik / płot): " +
                "każdy RF binarny vs rest + próg score; ensemble argmax. Open-weights w models/classification/specialists/."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.TreesOnly,
            Key = "cls-trees-only",
            ShortLabel = "Tylko drzewa",
            DisplayName = "Tylko drzewa (reszta nieklasyfikowana)",
            Description =
                "One-class drzewa (ASPRS 5): ekstrahuje wyłącznie korony/pnie. Wszystko inne → Unclassified. " +
                "Surowszy próg + bramka geometryczna (HAG/scattering) — bez zrzucania aut/fasad w zieleń. " +
                "Trening z ręcznego GT: FDriveSmoke --train-trees-only --labeled-dir …"
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.VehiclesOnly,
            Key = "cls-vehicles-only",
            ShortLabel = "Tylko auta",
            DisplayName = "Tylko pojazdy (reszta nieklasyfikowana)",
            Description =
                "One-class pojazdy (ASPRS 19): tylko samochody. Wszystko inne → Unclassified. " +
                "Maska HAG/zwartość i klastry wielkości auta odcinają fasady, krzewy i płoty. " +
                "Trening: FDriveSmoke --vehicle-only-train."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.FencesOnly,
            Key = "cls-fences-only",
            ShortLabel = "Tylko płoty",
            DisplayName = "Tylko płoty (reszta nieklasyfikowana)",
            Description =
                "Tylko płot / ogrodzenie (ASPRS 13). Cienka linia XY w paśmie wysokości płotu. Reszta → Unclassified."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.PolesOnly,
            Key = "cls-poles-only",
            ShortLabel = "Tylko słupy",
            DisplayName = "Tylko słupy (reszta nieklasyfikowana)",
            Description =
                "Tylko słupy i latarnie (klasa 65): pionowy wąski przekrój, bez korony drzewa. Reszta → Unclassified."
        },
        new ClassificationMethodOption
        {
            Id = ClassificationMethodId.PeopleOnly,
            Key = "cls-people-only",
            ShortLabel = "Tylko piesi",
            DisplayName = "Tylko piesi (reszta nieklasyfikowana)",
            Description =
                "Tylko piesi (klasa 66), w tym osoby w ruchu gdy chmura ma czas punktu. Reszta → Unclassified."
        }
    ];

    public static ClassificationMethodOption Default => Methods[0];

    public static ClassificationMethodOption Find(ClassificationMethodId id) =>
        Methods.FirstOrDefault(m => m.Id == id) ?? Default;
}
