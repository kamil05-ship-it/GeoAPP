using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Multi-chunk merge-lite (wzorzec fotogrametria chunks): podział XY + Umeyama na overlap kamer/sparse.
/// </summary>
public static class DroneChunkMerge
{
    public static List<DroneChunk> SplitIntoChunks(
        IReadOnlyList<DroneCameraPose> cameras,
        IReadOnlyList<DroneSparsePoint> sparse,
        PointCloudBuffer? dense = null,
        int gridX = 2,
        int gridY = 2,
        double overlapFraction = 0.08)
    {
        gridX = Math.Clamp(gridX, 1, 8);
        gridY = Math.Clamp(gridY, 1, 8);
        overlapFraction = Math.Clamp(overlapFraction, 0, 0.4);

        if (sparse.Count == 0 && cameras.Count == 0)
            return new List<DroneChunk>();

        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        void Expand(double x, double y)
        {
            if (x < minX) minX = x; if (x > maxX) maxX = x;
            if (y < minY) minY = y; if (y > maxY) maxY = y;
        }
        foreach (var p in sparse) Expand(p.X, p.Y);
        foreach (var c in cameras.Where(c => c.Aligned)) Expand(c.X, c.Y);
        if (!double.IsFinite(minX))
        {
            minX = 0; maxX = 1; minY = 0; maxY = 1;
        }

        double spanX = Math.Max(1e-3, maxX - minX);
        double spanY = Math.Max(1e-3, maxY - minY);
        double cellW = spanX / gridX;
        double cellH = spanY / gridY;
        double ox = cellW * overlapFraction;
        double oy = cellH * overlapFraction;

        var chunks = new List<DroneChunk>();
        int id = 0;
        for (int gy = 0; gy < gridY; gy++)
        for (int gx = 0; gx < gridX; gx++)
        {
            double cMinX = minX + gx * cellW - (gx > 0 ? ox : 0);
            double cMaxX = minX + (gx + 1) * cellW + (gx < gridX - 1 ? ox : 0);
            double cMinY = minY + gy * cellH - (gy > 0 ? oy : 0);
            double cMaxY = minY + (gy + 1) * cellH + (gy < gridY - 1 ? oy : 0);

            var chunk = new DroneChunk
            {
                Id = $"chunk-{++id:D2}",
                Name = $"Chunk {gx + 1},{gy + 1}",
                MinX = cMinX, MinY = cMinY, MaxX = cMaxX, MaxY = cMaxY
            };

            foreach (var cam in cameras.Where(c => c.Aligned))
            {
                if (cam.X >= cMinX && cam.X <= cMaxX && cam.Y >= cMinY && cam.Y <= cMaxY)
                    chunk.Cameras.Add(CloneCam(cam));
            }
            foreach (var p in sparse)
            {
                if (p.X >= cMinX && p.X <= cMaxX && p.Y >= cMinY && p.Y <= cMaxY)
                    chunk.SparsePoints.Add(CloneSparse(p));
            }

            if (dense is { Count: > 0 })
            {
                var buf = new PointCloudBuffer { Name = chunk.Id };
                for (int i = 0; i < dense.Count; i++)
                {
                    double x = dense.OriginX + dense.X[i];
                    double y = dense.OriginY + dense.Y[i];
                    if (x < cMinX || x > cMaxX || y < cMinY || y > cMaxY) continue;
                    double z = dense.OriginZ + dense.Z[i];
                    buf.AddWorldPoint(x, y, z,
                        intensity: dense.HasIntensity ? dense.Intensity[i] : 0,
                        r: dense.R[i], g: dense.G[i], b: dense.B[i]);
                }
                chunk.DenseCloud = buf;
            }

            chunks.Add(chunk);
        }

        return chunks;
    }

    public static DroneChunkMergeResult MergeChunks(
        IReadOnlyList<DroneChunk> chunks,
        bool allowScale = true)
    {
        if (chunks is null || chunks.Count == 0)
        {
            return new DroneChunkMergeResult
            {
                Success = false,
                Summary = "Brak chunków do merge."
            };
        }

        if (chunks.Count == 1)
        {
            var only = chunks[0];
            return new DroneChunkMergeResult
            {
                Success = true,
                ChunkCount = 1,
                MergedCameras = only.Cameras.Select(CloneCam).ToList(),
                MergedSparse = only.SparsePoints.Select(CloneSparse).ToList(),
                MergedDense = only.DenseCloud,
                MergedSparseCount = only.SparsePoints.Count,
                MergedDenseCount = only.DensePointCount,
                Summary = $"Merge-lite: 1 chunk · sparse={only.SparsePoints.Count} · dense={only.DensePointCount}",
                ReportText = "Pojedynczy chunk — brak transformacji."
            };
        }

        // Anchor = chunk with most cameras
        var ordered = chunks.OrderByDescending(c => c.Cameras.Count).ThenBy(c => c.Id).ToList();
        var anchor = ordered[0];
        var mergedCams = anchor.Cameras.Select(CloneCam).ToList();
        var mergedSparse = anchor.SparsePoints.Select(CloneSparse).ToList();
        var mergedDense = new PointCloudBuffer { Name = "chunk-merge" };
        AppendDense(mergedDense, anchor.DenseCloud);

        var sb = new StringBuilder();
        sb.AppendLine("=== Multi-chunk merge-lite ===");
        sb.AppendLine($"Anchor: {anchor.Id} ({anchor.Name}) · cams={anchor.Cameras.Count} sparse={anchor.SparsePoints.Count}");
        int totalPairs = 0;
        double lastRmse = 0;
        SimilarityTransform3D lastXf = SimilarityTransform3D.Identity;

        foreach (var chunk in ordered.Skip(1))
        {
            var pairs = MatchCameraPairs(anchor.Cameras, chunk.Cameras);
            if (pairs.Count < 3)
                pairs = MatchSparsePairs(anchor.SparsePoints, chunk.SparsePoints, maxPairs: 40);

            SimilarityTransform3D xf = SimilarityTransform3D.Identity;
            if (pairs.Count >= 3)
            {
                xf = UmeyamaSimilarity3D.Fit(pairs, allowScale);
                lastXf = xf;
                lastRmse = xf.Rmse;
                totalPairs += pairs.Count;
                sb.AppendLine($"{chunk.Id}: pairs={pairs.Count} · {xf.Summary}");
            }
            else
            {
                sb.AppendLine($"{chunk.Id}: brak overlap (≥3) — doklejanie bez transformacji.");
            }

            foreach (var cam in chunk.Cameras)
            {
                var c = CloneCam(cam);
                Apply(xf, c.X, c.Y, c.Z, out double cx, out double cy, out double cz);
                c.X = cx; c.Y = cy; c.Z = cz;
                // Dedup by filename stem
                string stem = System.IO.Path.GetFileNameWithoutExtension(c.FileName);
                if (mergedCams.Any(m =>
                        System.IO.Path.GetFileNameWithoutExtension(m.FileName)
                            .Equals(stem, StringComparison.OrdinalIgnoreCase)))
                    continue;
                mergedCams.Add(c);
            }

            foreach (var p in chunk.SparsePoints)
            {
                var s = CloneSparse(p);
                Apply(xf, s.X, s.Y, s.Z, out double sx, out double sy, out double sz);
                s.X = sx; s.Y = sy; s.Z = sz;
                mergedSparse.Add(s);
            }

            if (chunk.DenseCloud is { Count: > 0 } dens)
            {
                for (int i = 0; i < dens.Count; i++)
                {
                    double x = dens.OriginX + dens.X[i];
                    double y = dens.OriginY + dens.Y[i];
                    double z = dens.OriginZ + dens.Z[i];
                    Apply(xf, x, y, z, out x, out y, out z);
                    mergedDense.AddWorldPoint(x, y, z,
                        intensity: dens.HasIntensity ? dens.Intensity[i] : 0,
                        r: dens.R[i], g: dens.G[i], b: dens.B[i]);
                }
            }
        }

        // Light sparse decimate in overlap: voxel hash
        mergedSparse = VoxelDecimateSparse(mergedSparse, cell: EstimateVoxel(mergedSparse));

        sb.AppendLine($"Wynik: cams={mergedCams.Count} sparse={mergedSparse.Count} dense={mergedDense.Count}");

        return new DroneChunkMergeResult
        {
            Success = true,
            ChunkCount = chunks.Count,
            PairCount = totalPairs,
            MergeRmseM = lastRmse,
            LastChunkTransform = lastXf,
            MergedCameras = mergedCams,
            MergedSparse = mergedSparse,
            MergedDense = mergedDense.Count > 0 ? mergedDense : null,
            MergedSparseCount = mergedSparse.Count,
            MergedDenseCount = mergedDense.Count,
            Summary =
                $"Merge-lite · {chunks.Count} chunków · sparse={mergedSparse.Count:N0} · dense={mergedDense.Count:N0}" +
                (totalPairs > 0 ? $" · RMSE={lastRmse:F3} m" : ""),
            ReportText = sb.ToString()
        };
    }

    /// <summary>Demo: split synthetic dense → merge back.</summary>
    public static DroneChunkMergeResult CreateSyntheticMergeDemo()
    {
        var dense = DroneDenseReconstruction.CreateSyntheticDenseDemo(DenseQualityTier.Preview);
        var align = PhotogrammetryAligner.CreateSyntheticDemo();
        var chunks = SplitIntoChunks(align.Cameras, align.SparsePoints, dense.DenseCloud, gridX: 2, gridY: 2);
        // Nudge secondary-ish chunks' coordinates slightly before merge to exercise Umeyama
        if (chunks.Count > 1)
        {
            foreach (var cam in chunks[^1].Cameras)
            {
                cam.X += 0.04;
                cam.Y -= 0.02;
            }
            foreach (var p in chunks[^1].SparsePoints)
            {
                p.X += 0.04;
                p.Y -= 0.02;
            }
        }
        return MergeChunks(chunks);
    }

    private static List<UmeyamaSimilarity3D.Pair> MatchCameraPairs(
        IReadOnlyList<DroneCameraPose> a, IReadOnlyList<DroneCameraPose> b)
    {
        var pairs = new List<UmeyamaSimilarity3D.Pair>();
        var byStem = b.ToDictionary(
            c => System.IO.Path.GetFileNameWithoutExtension(c.FileName),
            c => c,
            StringComparer.OrdinalIgnoreCase);
        foreach (var ca in a)
        {
            string stem = System.IO.Path.GetFileNameWithoutExtension(ca.FileName);
            if (!byStem.TryGetValue(stem, out var cb)) continue;
            pairs.Add(new UmeyamaSimilarity3D.Pair(cb.X, cb.Y, cb.Z, ca.X, ca.Y, ca.Z));
        }
        return pairs;
    }

    private static List<UmeyamaSimilarity3D.Pair> MatchSparsePairs(
        IReadOnlyList<DroneSparsePoint> a,
        IReadOnlyList<DroneSparsePoint> b,
        int maxPairs)
    {
        var pairs = new List<UmeyamaSimilarity3D.Pair>();
        if (a.Count == 0 || b.Count == 0) return pairs;
        int step = Math.Max(1, a.Count / Math.Max(8, maxPairs));
        for (int i = 0; i < a.Count && pairs.Count < maxPairs; i += step)
        {
            var pa = a[i];
            double best = double.PositiveInfinity;
            DroneSparsePoint? bestB = null;
            foreach (var pb in b)
            {
                double d = (pa.X - pb.X) * (pa.X - pb.X) + (pa.Y - pb.Y) * (pa.Y - pb.Y);
                if (d < best) { best = d; bestB = pb; }
            }
            if (bestB is null || best > 25) continue; // 5 m gate
            pairs.Add(new UmeyamaSimilarity3D.Pair(bestB.X, bestB.Y, bestB.Z, pa.X, pa.Y, pa.Z));
        }
        return pairs;
    }

    private static void AppendDense(PointCloudBuffer dst, PointCloudBuffer? src)
    {
        if (src is null || src.Count == 0) return;
        for (int i = 0; i < src.Count; i++)
        {
            dst.AddWorldPoint(
                src.OriginX + src.X[i],
                src.OriginY + src.Y[i],
                src.OriginZ + src.Z[i],
                intensity: src.HasIntensity ? src.Intensity[i] : 0,
                r: src.R[i], g: src.G[i], b: src.B[i]);
        }
    }

    private static void Apply(
        SimilarityTransform3D xf,
        double x, double y, double z,
        out double ox, out double oy, out double oz)
    {
        xf.Apply(x, y, z, out ox, out oy, out oz);
    }

    private static double EstimateVoxel(List<DroneSparsePoint> pts)
    {
        if (pts.Count < 2) return 0.5;
        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
        double minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        double span = Math.Max(maxX - minX, maxY - minY);
        return Math.Clamp(span / 120.0, 0.15, 2.0);
    }

    private static List<DroneSparsePoint> VoxelDecimateSparse(List<DroneSparsePoint> pts, double cell)
    {
        var seen = new HashSet<(int, int, int)>();
        var outPts = new List<DroneSparsePoint>();
        double inv = 1.0 / Math.Max(cell, 1e-6);
        foreach (var p in pts)
        {
            var key = ((int)Math.Floor(p.X * inv), (int)Math.Floor(p.Y * inv), (int)Math.Floor(p.Z * inv));
            if (!seen.Add(key)) continue;
            outPts.Add(p);
        }
        return outPts;
    }

    private static DroneCameraPose CloneCam(DroneCameraPose c) => new()
    {
        PhotoId = c.PhotoId,
        FileName = c.FileName,
        X = c.X, Y = c.Y, Z = c.Z,
        YawRad = c.YawRad,
        PitchRad = c.PitchRad,
        RollRad = c.RollRad,
        Aligned = c.Aligned,
        ResidualPx = c.ResidualPx
    };

    private static DroneSparsePoint CloneSparse(DroneSparsePoint p) => new()
    {
        X = p.X, Y = p.Y, Z = p.Z,
        R = p.R, G = p.G, B = p.B,
        TrackLength = p.TrackLength
    };
}
