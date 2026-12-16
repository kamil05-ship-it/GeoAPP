using System;
using System.Collections.Generic;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// AI/heurystyka: kontakty i near-miss trajektorii (nie kolejne klatki, np. 15↔115).
/// Wynik → sugestie par do ManualPair / auto-align / „AI wszystko”.
/// </summary>
public static class TrajContactDetector
{
    public enum ContactKind
    {
        Crossing,
        NearMiss
    }

    public sealed class Contact
    {
        public int IndexA { get; init; }
        public int IndexB { get; init; }
        public double DistanceMeters { get; init; }
        public ContactKind Kind { get; init; }
        public double ArcSeparationMeters { get; init; }

        public string Label =>
            Kind == ContactKind.Crossing
                ? $"Kontakt {IndexA}↔{IndexB} ({DistanceMeters:F1} m)"
                : $"Near-miss {IndexA}↔{IndexB} ({DistanceMeters:F1} m)";

        public override string ToString() => Label;
    }

    /// <summary>
    /// Wykryj pary poz z |i−j|≥minIndexGap, dystans XY ≤ nearMissRadius.
    /// Crossing: ≤ contactRadius; NearMiss: (contactRadius, nearMissRadius].
    /// </summary>
    public static List<Contact> Detect(
        IReadOnlyList<TrajectoryPose> traj,
        double contactRadiusMeters = 4.0,
        double nearMissRadiusMeters = 12.0,
        int minIndexGap = 15,
        int maxPairs = 48)
    {
        var result = new List<Contact>();
        if (traj is null || traj.Count < minIndexGap + 2) return result;

        contactRadiusMeters = Math.Max(0.5, contactRadiusMeters);
        nearMissRadiusMeters = Math.Max(contactRadiusMeters + 0.5, nearMissRadiusMeters);
        minIndexGap = Math.Max(5, minIndexGap);
        double c2 = contactRadiusMeters * contactRadiusMeters;
        double n2 = nearMissRadiusMeters * nearMissRadiusMeters;

        double[] arc = BuildArcLength(traj);

        // Greedy: dla każdego i bierz najlepszy (najbliższy) j &lt; i−gap w promieniu near-miss.
        var used = new HashSet<long>();
        var candidates = new List<Contact>();
        for (int i = minIndexGap; i < traj.Count; i++)
        {
            int bestJ = -1;
            double bestD2 = n2;
            var a = traj[i];
            for (int j = 0; j <= i - minIndexGap; j++)
            {
                var b = traj[j];
                double dx = a.X - b.X, dy = a.Y - b.Y;
                double d2 = dx * dx + dy * dy;
                if (d2 > bestD2) continue;
                double dz = Math.Abs(a.Z - b.Z);
                if (dz > Math.Max(3.0, nearMissRadiusMeters * 0.4)) continue;
                bestD2 = d2;
                bestJ = j;
            }
            if (bestJ < 0) continue;
            double dist = Math.Sqrt(bestD2);
            double arcSep = Math.Abs(arc[i] - arc[bestJ]);
            // Pomiń „kontakt” który jest tylko krótkim łukiem (prawie consecutive w przestrzeni).
            if (arcSep < Math.Max(25.0, minIndexGap * 1.5)) continue;
            candidates.Add(new Contact
            {
                IndexA = bestJ,
                IndexB = i,
                DistanceMeters = dist,
                Kind = dist <= contactRadiusMeters ? ContactKind.Crossing : ContactKind.NearMiss,
                ArcSeparationMeters = arcSep
            });
        }

        // Sort: crossings first, then distance, prefer larger arc separation.
        candidates.Sort((u, v) =>
        {
            int k = u.Kind.CompareTo(v.Kind);
            if (k != 0) return k;
            int d = u.DistanceMeters.CompareTo(v.DistanceMeters);
            if (d != 0) return d;
            return v.ArcSeparationMeters.CompareTo(u.ArcSeparationMeters);
        });

        foreach (var c in candidates)
        {
            long key = ((long)Math.Min(c.IndexA, c.IndexB) << 32) | (uint)Math.Max(c.IndexA, c.IndexB);
            if (!used.Add(key)) continue;
            // Unikaj klastrów: jeden kontakt na ~8 indeksów wokół B.
            bool nearExisting = false;
            foreach (var e in result)
            {
                if (Math.Abs(e.IndexB - c.IndexB) < 8 || Math.Abs(e.IndexA - c.IndexA) < 8)
                {
                    nearExisting = true;
                    break;
                }
            }
            if (nearExisting) continue;
            result.Add(c);
            if (result.Count >= maxPairs) break;
        }
        return result;
    }

    /// <summary>Z poz MRP / RigidTransform (Tx,Ty,Tz + ypr).</summary>
    public static List<Contact> DetectFromPoses(
        IReadOnlyList<PointCloudIcp.RigidTransform> poses,
        double contactRadiusMeters = 4.0,
        double nearMissRadiusMeters = 12.0,
        int minIndexGap = 15,
        int maxPairs = 48)
    {
        if (poses is null || poses.Count == 0) return new List<Contact>();
        var traj = new List<TrajectoryPose>(poses.Count);
        for (int i = 0; i < poses.Count; i++)
            traj.Add(poses[i].ToPose(i, $"p{i}"));
        return Detect(traj, contactRadiusMeters, nearMissRadiusMeters, minIndexGap, maxPairs);
    }

    private static double[] BuildArcLength(IReadOnlyList<TrajectoryPose> traj)
    {
        var arc = new double[traj.Count];
        for (int i = 1; i < traj.Count; i++)
        {
            double dx = traj[i].X - traj[i - 1].X;
            double dy = traj[i].Y - traj[i - 1].Y;
            double dz = traj[i].Z - traj[i - 1].Z;
            arc[i] = arc[i - 1] + Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
        return arc;
    }
}
