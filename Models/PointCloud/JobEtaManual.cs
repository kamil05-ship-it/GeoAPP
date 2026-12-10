using System;

namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Manual parametrów ETA dla długich jobów (składanie / SLAM / klasyfikacja / drony / modelowanie).
/// Jednostki = sekundy na jednostkę pracy (okno, klatka, punkt×1e6, zdjęcie…) — kalibracja desktop CPU.
/// ETA = pozostałe jednostki × koszt; UI może zblendować z tempem wall-clock.
/// </summary>
public static class JobEtaManual
{
    public static class Assemble
    {
        /// <summary>I/O + FilterRange jednej klatki lidar*.laz.</summary>
        public const double LoadFrameSec = 0.55;
        /// <summary>ICP odometrii jednego okna (multi-scale + trimmed).</summary>
        public const double OdomWindowSec = 0.42;
        /// <summary>Jedna próba soft loop-closure / proximity.</summary>
        public const double SlamLoopPerPoseSec = 0.035;
        /// <summary>Global ICP refine jednej pozy względem mapy.</summary>
        public const double GlobalRefinePerPoseSec = 0.52;
        /// <summary>Hierarchia / REGISTER pairwise na jedną pozy.</summary>
        public const double PairwisePerPoseSec = 0.28;
        /// <summary>BatchSmooth + return-pin.</summary>
        public const double SlamFinishSec = 1.4;
        /// <summary>AppendTransformed jednego okna do world.</summary>
        public const double MergePerWindowSec = 0.045;

        public static double EstimateTotalSeconds(int frames, int windows, SlamMethodId slam)
        {
            frames = Math.Max(0, frames);
            windows = Math.Max(1, windows);
            double load = frames * LoadFrameSec;
            double odom = windows * OdomWindowSec;
            double slamCost = EstimateSlamSeconds(windows, slam);
            double merge = windows * MergePerWindowSec;
            return load + odom + slamCost + merge;
        }

        public static double EstimateSlamSeconds(int poses, SlamMethodId slam)
        {
            poses = Math.Max(1, poses);
            return slam switch
            {
                SlamMethodId.None => SlamFinishSec * 0.25,
                SlamMethodId.SoftProximityLoops => poses * SlamLoopPerPoseSec * 2.2 + SlamFinishSec,
                SlamMethodId.GlobalIcpRefine => poses * GlobalRefinePerPoseSec + SlamFinishSec,
                SlamMethodId.HierarchicalMultiView => poses * PairwisePerPoseSec * 1.4 + SlamFinishSec,
                SlamMethodId.SessionHdMappingStyle =>
                    poses * (SlamLoopPerPoseSec + GlobalRefinePerPoseSec * 0.7) + SlamFinishSec,
                SlamMethodId.MultiSessionHdmStyle =>
                    poses * (SlamLoopPerPoseSec + PairwisePerPoseSec + GlobalRefinePerPoseSec * 0.7) + SlamFinishSec,
                SlamMethodId.LeicaRegisterStyle =>
                    poses * (PairwisePerPoseSec + GlobalRefinePerPoseSec) + SlamFinishSec,
                SlamMethodId.PoseGraphGnssAware =>
                    poses * (SlamLoopPerPoseSec * 1.2 + GlobalRefinePerPoseSec) + SlamFinishSec * 1.2,
                _ => // PoseGraphBatch ★ — pętle×3 + global + re-close + smooth
                    poses * (SlamLoopPerPoseSec * 3.2 + GlobalRefinePerPoseSec) + SlamFinishSec
            };
        }

        public static double RemainingLoad(int framesDone, int framesTotal) =>
            Math.Max(0, framesTotal - framesDone) * LoadFrameSec;

        public static double RemainingOdom(int windowsDone, int windowsTotal) =>
            Math.Max(0, windowsTotal - windowsDone) * OdomWindowSec;

        public static double RemainingGlobalRefine(int poseIndex, int poseCount) =>
            Math.Max(0, poseCount - Math.Max(1, poseIndex)) * GlobalRefinePerPoseSec + SlamFinishSec;

        public static double RemainingAfterOdom(int windows, SlamMethodId slam) =>
            EstimateSlamSeconds(windows, slam) + windows * MergePerWindowSec;
    }

    public static class Classify
    {
        public const double MillionPointsSec = 2.8;
        public const double DemBuildSec = 1.2;
        public const double PcaPrepSec = 2.0;

        public static double EstimateTotalSeconds(int pointCount)
        {
            double m = Math.Max(0, pointCount) / 1_000_000.0;
            return DemBuildSec + PcaPrepSec + m * MillionPointsSec;
        }

        public static double RemainingPoints(int done, int total)
        {
            double left = Math.Max(0, total - done) / 1_000_000.0;
            return left * MillionPointsSec;
        }
    }

    public static class Drone
    {
        public const double FeatureImageSec = 0.35;
        public const double MatchPairSec = 0.12;
        public const double DenseCellSec = 0.08;
        public const double GcpBundleSec = 2.5;
        public const double OrthoBuildSec = 3.0;
        public const double PostFlightStepSec = 1.5;

        public static double AlignSeconds(int photoCount) =>
            Math.Max(1, photoCount) * FeatureImageSec + Math.Max(0, photoCount - 1) * MatchPairSec + 2.0;

        public static double DenseSeconds(int cells) =>
            Math.Max(1, cells) * DenseCellSec + OrthoBuildSec;

        public static double RemainingFeatures(int done, int total) =>
            Math.Max(0, total - done) * FeatureImageSec + OrthoBuildSec * 0.3;
    }

    public static class Modeling
    {
        public const double TinPerThousandPtsSec = 0.15;
        public const double SectionSec = 0.8;
        public const double ContourPassSec = 1.6;
        public const double SolidExtrudeSec = 1.2;

        public static double TinSeconds(int pointCount) =>
            Math.Max(0.5, (pointCount / 1000.0) * TinPerThousandPtsSec + 0.8);

        public static double RemainingFraction(double fraction, double totalSec) =>
            Math.Max(0, (1.0 - Math.Clamp(fraction, 0, 1)) * totalSec);
    }

    /// <summary>
    /// Blend ETA z manuala z tempem wall-clock (gdy progress rusza).
    /// Przy bardzo niskim fraction ufaj bardziej manualowi.
    /// </summary>
    public static double Blend(double? manualSeconds, double elapsedSeconds, double fraction)
    {
        double pace = double.NaN;
        if (fraction is > 0.02 and < 0.999 && elapsedSeconds > 0.25)
            pace = elapsedSeconds * (1.0 - fraction) / fraction;

        if (manualSeconds is double m && m >= 0 && double.IsFinite(m))
        {
            if (!double.IsFinite(pace))
                return m;
            // Więcej wagi na tempo gdy job już coś zrobił.
            double wPace = Math.Clamp((fraction - 0.05) / 0.55, 0.15, 0.65);
            return m * (1.0 - wPace) + pace * wPace;
        }

        return double.IsFinite(pace) ? pace : 0;
    }
}
