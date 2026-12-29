using System.Collections.Generic;

namespace GeoAPP.Models.PointCloud;

/// <summary>ASPRS LAS classification codes (common subset) + referencja klas / GeoAPP urban aliases.</summary>
public static class AsprsClassification
{
    public const byte Created = 0;
    public const byte Unclassified = 1;
    public const byte Ground = 2;
    public const byte LowVegetation = 3;
    public const byte MediumVegetation = 4;
    public const byte HighVegetation = 5;
    /// <summary>Alias semantyczny: drzewa ≈ wysoka roślinność (ASPRS 5).</summary>
    public const byte Tree = HighVegetation;
    public const byte Building = 6;
    public const byte LowPointNoise = 7;
    public const byte Water = 9;
    public const byte Rail = 10;
    public const byte RoadSurface = 11;
    /// <summary>ASPRS Wire-Guard; GeoAPP: płot / ogrodzenie (liniowe, pionowe).</summary>
    public const byte Fence = 13;
    public const byte WireGuard = Fence;
    public const byte WireConductor = 14;
    public const byte TransmissionTower = 15;
    public const byte Bridge = 17;
    public const byte HighNoise = 18;
    /// <summary>referencja klas / GeoAPP MLS: pojazdy (często klasa 19 w CAR_* LAZ).</summary>
    public const byte Vehicle = 19;
    /// <summary>GeoAPP user (64+): chodnik — obok RoadSurface(11).</summary>
    public const byte Sidewalk = 64;
    /// <summary>GeoAPP user: słup / latarnia (pionowy, mały przekrój XY).</summary>
    public const byte Pole = 65;
    /// <summary>GeoAPP user: pieszy, w tym osoba w ruchu na skanie MLS.</summary>
    public const byte Person = 66;
    public const byte MovingPerson = Person;

    public static readonly IReadOnlyList<ClassificationPaletteItem> Palette =
    [
        new(Unclassified, "Nieklasyfikowane", 180, 180, 180),
        new(Ground, "Grunt", 160, 110, 60),
        new(LowVegetation, "Niska roślinność", 90, 180, 70),
        new(MediumVegetation, "Średnia roślinność", 40, 140, 40),
        new(HighVegetation, "Drzewa / wysoka roślinność", 20, 100, 20),
        new(Building, "Budynek", 220, 60, 60),
        new(LowPointNoise, "Szum niski", 255, 0, 255),
        new(Water, "Woda", 40, 120, 220),
        new(RoadSurface, "Nawierzchnia", 80, 80, 80),
        new(Sidewalk, "Chodnik", 140, 140, 150),
        new(Fence, "Płot / ogrodzenie", 200, 200, 40),
        new(Bridge, "Most", 200, 160, 40),
        new(HighNoise, "Szum wysoki", 255, 120, 0),
        new(Vehicle, "Pojazd", 30, 200, 220),
        new(Pole, "Słup", 180, 180, 200),
        new(Person, "Pieszy", 255, 160, 40),
    ];

    /// <summary>Klasy docelowe urban MLS (metryki F1).</summary>
    public static readonly IReadOnlyList<byte> UrbanTargetClasses =
    [
        Ground, Vehicle, LowVegetation, HighVegetation, Building, Sidewalk, Fence, Pole, Person
    ];

    public static (byte R, byte G, byte B) ColorFor(byte code)
    {
        foreach (var p in Palette)
        {
            if (p.Code == code) return (p.R, p.G, p.B);
        }
        return ((byte)(40 + code * 17), (byte)(80 + code * 11), (byte)(120 + code * 7));
    }

    public static string NameFor(byte code)
    {
        foreach (var p in Palette)
        {
            if (p.Code == code) return p.Name;
        }
        return $"Klasa {code}";
    }
}

public readonly record struct ClassificationPaletteItem(byte Code, string Name, byte R, byte G, byte B);
