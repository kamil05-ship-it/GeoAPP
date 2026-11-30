using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Drone;

/// <summary>Multi-nalot / epoki: porównanie kamer/sparse między sesjami (centroid+Umeyama lite).</summary>
public static class DroneMultiFlight
{
    public sealed class EpochCompareResult
    {
        public bool Success { get; init; }
        public string Summary { get; init; } = "";
        public string ReportText { get; init; } = "";
        public double RmseM { get; init; }
        public int PairCount { get; init; }
        public SimilarityTransform3D Transform { get; init; } = SimilarityTransform3D.Identity;
    }

    public static EpochCompareResult CompareSessions(
        DroneFlightSession epochA,
        DroneFlightSession epochB,
        bool allowScale = true)
    {
        var camsA = epochA.CameraPoses.Where(c => c.Aligned).ToList();
        var camsB = epochB.CameraPoses.Where(c => c.Aligned).ToList();
        if (camsA.Count < 3 || camsB.Count < 3)
            return new EpochCompareResult
            {
                Success = false,
                Summary = "Potrzeba ≥3 wyrównanych kamer w obu epokach."
            };

        // Match by filename stem
        var pairs = new List<UmeyamaSimilarity3D.Pair>();
        var byNameB = camsB.ToDictionary(
            c => System.IO.Path.GetFileNameWithoutExtension(c.FileName),
            c => c,
            StringComparer.OrdinalIgnoreCase);
        foreach (var a in camsA)
        {
            string stem = System.IO.Path.GetFileNameWithoutExtension(a.FileName);
            if (!byNameB.TryGetValue(stem, out var b)) continue;
            pairs.Add(new UmeyamaSimilarity3D.Pair(a.X, a.Y, a.Z, b.X, b.Y, b.Z));
        }

        if (pairs.Count < 3)
        {
            // Fallback: nearest-neighbor in XY of ordered cameras
            int n = Math.Min(camsA.Count, camsB.Count);
            pairs.Clear();
            for (int i = 0; i < n; i++)
            {
                var a = camsA[i];
                var b = camsB[i];
                pairs.Add(new UmeyamaSimilarity3D.Pair(a.X, a.Y, a.Z, b.X, b.Y, b.Z));
            }
        }

        if (pairs.Count < 3)
            return new EpochCompareResult
            {
                Success = false,
                Summary = "Za mało sparowanych kamer między epokami."
            };

        var xf = UmeyamaSimilarity3D.Fit(pairs, allowScale);
        string report =
            $"=== Porównanie epok nalotu ===\n" +
            $"{epochA.Name} → {epochB.Name}\n" +
            $"{xf.Summary}\n" +
            $"Pary kamer: {pairs.Count}\n";

        return new EpochCompareResult
        {
            Success = true,
            PairCount = pairs.Count,
            RmseM = xf.Rmse,
            Transform = xf,
            Summary = $"Epoki · {pairs.Count} par · RMSE={xf.Rmse:F3} m · s={xf.Scale:F6}",
            ReportText = report
        };
    }
}
