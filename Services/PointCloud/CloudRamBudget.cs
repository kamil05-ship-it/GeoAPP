using System;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Przed wczytaniem punktów: czy chmura zmieści się w dostępnym RAM.
/// Szacunek obejmuje kopie przy składaniu (klatki, okna, chmura wynikowa).
/// </summary>
public static class CloudRamBudget
{
    /// <summary>Bajty na punkt w buforze SoA z czasem, z zapasem na pojemność tablic.</summary>
    public const int BytesPerPoint = 96;

    /// <summary>Klatki + okna + złożona chmura naraz.</summary>
    public const int AssembleCopies = 3;

    public static long AvailableBytes()
    {
        var info = GC.GetGCMemoryInfo();
        long available = info.TotalAvailableMemoryBytes;
        if (available <= 0)
            available = 2L * 1024 * 1024 * 1024;
        long used = Math.Max(0, info.MemoryLoadBytes);
        long free = Math.Max(256L * 1024 * 1024, available - used);
        int limitGb = ComputeResourceBudget.RamLimitGb;
        if (limitGb > 0)
        {
            long cap = (long)limitGb * 1024L * 1024L * 1024L;
            free = Math.Min(free, cap);
        }
        return free;
    }

    public static long EstimateAssembleBytes(long pointCount) =>
        Math.Max(0, pointCount) * BytesPerPoint * AssembleCopies;

    public static long EstimateCloudBytes(long pointCount) =>
        Math.Max(0, pointCount) * BytesPerPoint;

    /// <summary>Zostaw zapas na system i sam program.</summary>
    public static long UsableBytes() => (long)(AvailableBytes() * 0.55);

    public static bool AssembleExceedsRam(long pointCount) =>
        pointCount > 0 && EstimateAssembleBytes(pointCount) > UsableBytes();

    public static bool CloudExceedsRam(long pointCount) =>
        pointCount > 0 && EstimateCloudBytes(pointCount) > UsableBytes();

    public static string Describe(long pointCount, bool assemble)
    {
        long need = assemble ? EstimateAssembleBytes(pointCount) : EstimateCloudBytes(pointCount);
        return
            $"RAM: {pointCount:N0} pkt ≈ {need / (1024.0 * 1024.0):F0} MB, " +
            $"dostępne ≈ {AvailableBytes() / (1024.0 * 1024.0):F0} MB, " +
            $"budżet ≈ {UsableBytes() / (1024.0 * 1024.0):F0} MB";
    }
}
