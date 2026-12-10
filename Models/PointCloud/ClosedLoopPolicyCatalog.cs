using System.Collections.Generic;

namespace GeoAPP.Models.PointCloud;

/// <summary>Etykiety UI dla <see cref="ClosedLoopPolicy"/> (MLS składanie).</summary>
public static class ClosedLoopPolicyCatalog
{
    public sealed class Item
    {
        public required ClosedLoopPolicy Policy { get; init; }
        public required string Label { get; init; }
        public required string Tip { get; init; }
        public override string ToString() => Label;
    }

    public static IReadOnlyList<Item> All { get; } =
    [
        new Item
        {
            Policy = ClosedLoopPolicy.Off,
            Label = "Off — otwarta",
            Tip = "Bez return-pin. Gdy trasa MLS nie wraca do punktu charakterystycznego."
        },
        new Item
        {
            Policy = ClosedLoopPolicy.Auto,
            Label = "Auto — wykryj powrót",
            Tip = "Pin tylko gdy |start−end| wygląda na powrót względem długości trasy."
        },
        new Item
        {
            Policy = ClosedLoopPolicy.CharacteristicPoint,
            Label = "★ Zamknięta / pkt charakterystyczny",
            Tip =
                "Zalecane MLS: koniec na tym samym / charakterystycznym punkcie (osnowa). " +
                "ICP first↔last + rozkład luki + pin pozycji (yaw słaby). " +
                "Znane XYH = Georef PO składaniu (Import GCP) — nie mieszać z odometrią/IMU. " +
                "TLS/ALS: tarczki / tarcze / łącznik nalotu."
        }
    ];

    public static Item Find(ClosedLoopPolicy policy)
    {
        foreach (var item in All)
            if (item.Policy == policy) return item;
        return All[^1];
    }
}
