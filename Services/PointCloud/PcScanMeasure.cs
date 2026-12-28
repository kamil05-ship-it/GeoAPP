using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// PC-only measurement hooks for checklist items tagged [PC / prawdziwy skan].
/// Reads stamps and writes reports. Does not change the deskew formula, intensity
/// filter, or spray. A remesh log line is never treated as 0193 PASS.
/// </summary>
public static class PcScanMeasure
{
    public const string Default0193Folder =
        @"F:\New folder (2)\Skany poskladane\11.12.2025\13.20-14.20\continousScanning_0193";

    public const string VerdictPendingVisual = "PENDING_VISUAL";
    public const string VerdictFail = "FAIL";
    public const string VerdictPass = "PASS";

    public sealed class StampPairReport
    {
        public string LidarFile { get; init; } = "";
        public string ImuFile { get; init; } = "";
        public string LidarUnit { get; init; } = "";
        public string ImuUnit { get; init; } = "";
        public string Epoch { get; init; } = "";
        public double LidarMinRaw { get; init; }
        public double LidarMaxRaw { get; init; }
        public double LidarMedianDtRaw { get; init; }
        public double LidarScaleToSeconds { get; init; }
        public long ImuMinRaw { get; init; }
        public long ImuMaxRaw { get; init; }
        public double ImuMedianDtRaw { get; init; }
        public double ImuScaleToSeconds { get; init; }
        public bool Overlap { get; init; }
        public double OffsetSeconds { get; init; }
        public bool RawLidarLooksLikeNanoseconds { get; init; }
        public string? TimestampUnixNote { get; init; }
        public string ImuAxisOrder { get; init; } = "";
    }

    public sealed class ExtractReport
    {
        public bool FolderExists { get; init; }
        public string Folder { get; init; } = "";
        public string Text { get; init; } = "";
        public IReadOnlyList<StampPairReport> Pairs { get; init; } = Array.Empty<StampPairReport>();
        public string GoldVersionNote { get; init; } = "";
        public string StepNote { get; init; } = "";
    }

    public static int ClassifyContinuousScanId(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return -1;
        var m = Regex.Match(folder, @"continousScanning_(\d{4})", RegexOptions.IgnoreCase);
        if (!m.Success)
            m = Regex.Match(folder, @"continuousScanning_(\d{4})", RegexOptions.IgnoreCase);
        if (!m.Success)
            m = Regex.Match(Path.GetFileName(folder.TrimEnd('\\', '/')) ?? "", @"(\d{4})$");
        return m.Success && int.TryParse(m.Groups[1].Value, out int id) ? id : -1;
    }

    /// <summary>
    /// 0194/0195 stay blocked unless a human verdict file records 0193 PASS.
    /// This helper never writes PASS.
    /// </summary>
    public static bool AllowFollowupScan(string folder, string? verdict0193Path, out string reason)
    {
        int id = ClassifyContinuousScanId(folder);
        if (id is 193 or -1)
        {
            reason = "0193-first (or unclassified folder treated as the current gate target).";
            return true;
        }

        if (id is 194 or 195)
        {
            if (string.IsNullOrWhiteSpace(verdict0193Path) || !File.Exists(verdict0193Path))
            {
                reason = $"scan {id:D4} blocked: 0193 verdict file missing. GEO-246 stays open.";
                return false;
            }

            string text = File.ReadAllText(verdict0193Path);
            if (VerdictFileClaimsPass(text))
            {
                reason = $"scan {id:D4} allowed only because verdict file records 0193 PASS.";
                return true;
            }

            reason = $"scan {id:D4} blocked: 0193 verdict is not PASS. GEO-246 stays open.";
            return false;
        }

        reason = $"scan id {id} is outside 0193/0194/0195.";
        return true;
    }

    public static bool VerdictFileClaimsPass(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("status=", StringComparison.OrdinalIgnoreCase)
                && line.Equals("status=" + VerdictPass, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static ExtractReport ExtractStamps(string folder, int maxPairs = 4)
    {
        var sb = new StringBuilder();
        sb.AppendLine("PcScanMeasure extract-stamps");
        sb.AppendLine("Formula unchanged. This report is not 0193 PASS.");
        sb.AppendLine("folder=" + folder);

        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            sb.AppendLine("MISSING folder");
            return new ExtractReport { FolderExists = false, Folder = folder ?? "", Text = sb.ToString() };
        }

        var lidar = ContinuousScanAssembler.OrderContinuousFramePaths(
            Directory.GetFiles(folder, "lidar*.laz")).ToList();
        var imu = ContinuousScanAssembler.OrderContinuousFramePaths(
            Directory.GetFiles(folder, "imu*.csv")).ToList();
        sb.AppendLine($"lidar_files={lidar.Count} imu_files={imu.Count}");

        var pairs = new List<StampPairReport>();
        int take = Math.Min(maxPairs, Math.Min(lidar.Count, imu.Count));
        var used = new HashSet<int>();
        for (int i = 0; i < lidar.Count && pairs.Count < take; i++)
        {
            int idx = ContinuousScanAssembler.ExtractFrameIndex(lidar[i]);
            string? imuPath = imu.FirstOrDefault(p => ContinuousScanAssembler.ExtractFrameIndex(p) == idx);
            if (imuPath is null) continue;
            if (!used.Add(idx) && idx >= 0) continue;
            pairs.Add(MeasurePair(lidar[i], imuPath));
        }

        if (pairs.Count == 0 && lidar.Count > 0 && imu.Count > 0)
        {
            int n = Math.Min(take, Math.Min(lidar.Count, imu.Count));
            for (int i = 0; i < n; i++)
                pairs.Add(MeasurePair(lidar[i], imu[i]));
        }

        foreach (var p in pairs)
        {
            sb.AppendLine(
                $"pair lidar={Path.GetFileName(p.LidarFile)} imu={Path.GetFileName(p.ImuFile)} " +
                $"lidarUnit={p.LidarUnit} imuUnit={p.ImuUnit} epoch={p.Epoch} " +
                $"lidarRaw=[{p.LidarMinRaw:G9}..{p.LidarMaxRaw:G9}] medDt={p.LidarMedianDtRaw:G6} scale={p.LidarScaleToSeconds:G6} " +
                $"imuRaw=[{p.ImuMinRaw}..{p.ImuMaxRaw}] medDt={p.ImuMedianDtRaw:G6} scale={p.ImuScaleToSeconds:G6} " +
                $"overlap={p.Overlap} offset_s={p.OffsetSeconds:G6} rawLidarNs={p.RawLidarLooksLikeNanoseconds} " +
                $"imuAxes={p.ImuAxisOrder}" +
                (p.TimestampUnixNote is null ? "" : " unix=" + p.TimestampUnixNote));
        }

        string gold = DescribeGoldLioResult(folder);
        string step = DescribeGoldStep(folder);
        sb.AppendLine(gold);
        sb.AppendLine(step);
        AppendScanLioStampLine(folder, sb);
        sb.AppendLine("NEXT: write measured clocks to internal/hdm-soft-deskew-stamps.md on the PC. Do not change the deskew formula in this extract.");

        return new ExtractReport
        {
            FolderExists = true,
            Folder = folder,
            Text = sb.ToString(),
            Pairs = pairs,
            GoldVersionNote = gold,
            StepNote = step
        };
    }

    public static StampPairReport MeasurePair(string lidarPath, string imuPath)
    {
        var lidar = PointCloudLazIo.ReadGpsTimeStats(lidarPath);
        double lidarScale = lidar.SampleStamps.Count >= 3
            ? ContinuousScanAssembler.DetectLidarStampScaleToSeconds(lidar.SampleStamps)
            : ContinuousScanAssembler.DetectLidarStampScaleToSeconds(
                new[] { lidar.Min, lidar.Min + lidar.MedianPositiveDt, lidar.Max });

        var imuTimes = ReadImuTimestamps(imuPath, out string? unixNote, out string header);
        double imuScale = imuTimes.Count >= 3
            ? ContinuousScanAssembler.DetectImuTimeScaleToSeconds(imuTimes)
            : 1e-9;

        double lidar0 = lidar.Min * lidarScale;
        double lidar1 = lidar.Max * lidarScale;
        double imu0 = imuTimes.Count > 0 ? imuTimes[0] * imuScale : 0;
        double imu1 = imuTimes.Count > 0 ? imuTimes[^1] * imuScale : 0;
        bool overlap = imuTimes.Count > 0
            && !(imu1 < lidar0 - 1.0 || imu0 > lidar1 + 1.0);
        double offset = imuTimes.Count > 0
            ? (0.5 * (imu0 + imu1)) - (0.5 * (lidar0 + lidar1))
            : 0;

        bool rawNs = lidar.MedianPositiveDt > 1e4 || Math.Abs(lidar.Min) > 1e12;
        string epoch = ClassifyEpoch(lidar0, lidar1, imu0, imu1);
        string axes = ContinuousScanAssembler.DetectImuCsvColumnOrder(imuPath).ToString();

        return new StampPairReport
        {
            LidarFile = lidarPath,
            ImuFile = imuPath,
            LidarUnit = UnitNameFromScale(lidarScale),
            ImuUnit = UnitNameFromScale(imuScale),
            Epoch = epoch,
            LidarMinRaw = lidar.Min,
            LidarMaxRaw = lidar.Max,
            LidarMedianDtRaw = lidar.MedianPositiveDt,
            LidarScaleToSeconds = lidarScale,
            ImuMinRaw = imuTimes.Count > 0 ? imuTimes[0] : 0,
            ImuMaxRaw = imuTimes.Count > 0 ? imuTimes[^1] : 0,
            ImuMedianDtRaw = MedianPositiveDt(imuTimes),
            ImuScaleToSeconds = imuScale,
            Overlap = overlap,
            OffsetSeconds = offset,
            RawLidarLooksLikeNanoseconds = rawNs,
            TimestampUnixNote = unixNote ?? (header.Length > 0 ? "header=" + header : null),
            ImuAxisOrder = axes
        };
    }

    public static string MeasureOnePrimary(string folder, int everyNth = 8, int maxPoints = 80_000)
    {
        var sb = new StringBuilder();
        sb.AppendLine("PcScanMeasure measure-0193-primary");
        sb.AppendLine("Native |Δt|≤0.01 first. Uniform times are A/B only — not a clock repair.");
        sb.AppendLine("Intensity filter and spray stay on the product path. Formula unchanged.");
        sb.AppendLine("This is not 0193 PASS.");

        if (!Directory.Exists(folder))
        {
            sb.AppendLine("MISSING folder " + folder);
            return sb.ToString();
        }

        if (!ContinuousScanAssembler.TryResolveSessionPoseBundle(folder, out string posesPath, out string lazDir))
        {
            string? mrpOnly = ContinuousScanAssembler.FindSessionPosesMrp(folder);
            if (mrpOnly is null)
            {
                sb.AppendLine("MISSING MRP / sesja pose bundle");
                return sb.ToString();
            }
            posesPath = mrpOnly;
            lazDir = Path.GetDirectoryName(mrpOnly) ?? folder;
        }

        var mrpLoaded = ContinuousScanAssembler.LoadPosesReg(posesPath);
        if (mrpLoaded.Count < 2)
        {
            sb.AppendLine("FAIL: MRP poses < 2 at " + posesPath);
            return sb.ToString();
        }
        var mrp = mrpLoaded.Select(p => p.T).ToList();

        var lidarFiles = ContinuousScanAssembler.OrderContinuousFramePaths(
            Directory.GetFiles(folder, "lidar*.laz")).ToList();
        if (lidarFiles.Count == 0)
        {
            sb.AppendLine("MISSING lidar*.laz");
            return sb.ToString();
        }

        int fileIdx = Math.Clamp(lidarFiles.Count / 2, 0, lidarFiles.Count - 1);
        string lidarPath = lidarFiles[fileIdx];
        int frameIndex = ContinuousScanAssembler.ExtractFrameIndex(lidarPath);
        var cloud = PointCloudLazIo.LoadSync(lidarPath, everyNth: Math.Max(1, everyNth), maxPoints: maxPoints);
        ContinuousScanAssembler.NormalizeLidarStampsToHdmSecondsPublic(cloud);

        string? imuPath = Directory.GetFiles(folder, "imu*.csv")
            .FirstOrDefault(p => ContinuousScanAssembler.ExtractFrameIndex(p) == frameIndex);
        if (imuPath is null)
        {
            sb.AppendLine("MISSING imu for " + Path.GetFileName(lidarPath));
            return sb.ToString();
        }
        var imu = ContinuousScanAssembler.LoadImuSamplesPublic(imuPath);

        double[]? poseTimes = null;
        if (ContinuousScanAssembler.TryLoadMrpPoseTimesFromTrajectoryLioPublic(posesPath, mrp.Count, out var loadedTimes))
            poseTimes = loadedTimes;

        var frames = new List<PointCloudBuffer> { cloud };
        List<(PointCloudBuffer Cloud, int MrpIndex, int SourceFrame)> windows;
        if (poseTimes is { Length: >= 2 })
            windows = ContinuousScanAssembler.CutRemeshPrimariesByMrpPoseTimePublic(frames, poseTimes);
        else
            windows = new List<(PointCloudBuffer, int, int)> { (cloud, Math.Clamp(mrp.Count / 2, 0, mrp.Count - 2), 0) };

        if (windows.Count == 0)
        {
            sb.AppendLine("FAIL: no primary window after time cut");
            return sb.ToString();
        }

        int mid = windows.Count / 2;
        var primary = windows[mid];
        int mrpIdx = Math.Clamp(primary.MrpIndex, 0, mrp.Count - 2);
        var native = ContinuousScanAssembler.MeasureImuIndexPosePublic(
            primary.Cloud, mrp, mrpIdx, imu, uniformTimestamps: false);
        var uniform = ContinuousScanAssembler.MeasureImuIndexPosePublic(
            primary.Cloud, mrp, mrpIdx, imu, uniformTimestamps: true);

        int nativeN = native.Hit + native.Drop;
        int uniformN = uniform.Hit + uniform.Drop;
        double nativeRate = nativeN > 0 ? native.Hit / (double)nativeN : 0;
        double uniformRate = uniformN > 0 ? uniform.Hit / (double)uniformN : 0;

        sb.AppendLine($"file={Path.GetFileName(lidarPath)} imu={Path.GetFileName(imuPath)} primary={mid}/{windows.Count} mrpIdx={mrpIdx} pts={primary.Cloud.Count}");
        sb.AppendLine($"native hit={native.Hit} drop={native.Drop} rate={nativeRate:P1} mode={native.Mode}");
        sb.AppendLine($"uniform hit={uniform.Hit} drop={uniform.Drop} rate={uniformRate:P1} mode={uniform.Mode}");
        sb.AppendLine("Choose native vs uniform by wall sharpness vs scan_lio, not by deskew= count.");
        sb.AppendLine("Do not enable uniform timestamps as a clock repair.");

        string? scanLio = FindNearestScanLio(lazDir, primary.Cloud);
        if (scanLio is not null)
        {
            var gold = PointCloudLazIo.LoadSync(scanLio, everyNth: Math.Max(1, everyNth), maxPoints: maxPoints);
            ContinuousScanAssembler.NormalizeLidarStampsToHdmSecondsPublic(gold);
            var ab = ContinuousScanAssembler.AbCompareDeskewToScanLioPublic(
                primary.Cloud, mrp, mrpIdx, gold, imu);
            sb.AppendLine(
                $"scan_lio={Path.GetFileName(scanLio)} abMode={ab.Mode} rigid={ab.RigidScore:F3} " +
                $"fwd={ab.ForwardScore:F3} inv={ab.InverseScore:F3} nnRmse={(ab.ScanLioRmse is double r ? r.ToString("F3") : "n/a")}");
            sb.AppendLine("NN-RMSE is not wall sharpness and is not 0193 PASS.");
        }
        else
        {
            sb.AppendLine("scan_lio missing next to MRP — A/B vs gold local cloud skipped.");
        }

        return sb.ToString();
    }

    public static string InventoryPcDatasets(string? fRoot = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("PcScanMeasure inventory — remaining [PC / prawdziwy skan] datasets");
        sb.AppendLine("Missing data means the item stays unchecked. This is not 0193 PASS.");

        string[] roots =
        {
            fRoot ?? "",
            @"F:\",
            "/mnt/f",
            "F:/"
        };
        string? foundRoot = roots.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r));
        sb.AppendLine(foundRoot is null ? "F: MISSING (PC off or drive not mounted)" : "F: root=" + foundRoot);

        void Item(string id, string pathHint, bool present)
        {
            sb.AppendLine($"{id}: {(present ? "PRESENT" : "NEED_PC_OR_DATA")}  {pathHint}");
        }

        bool has0193 = Directory.Exists(Default0193Folder)
            || (foundRoot is not null && Directory.Exists(Path.Combine(foundRoot, "New folder (2)", "Skany poskladane", "11.12.2025", "13.20-14.20", "continousScanning_0193")));
        Item("MLS-2/LIO-1 stamps+sesja version", Default0193Folder, has0193);
        Item("MLS-5/SLAM-8/LIO-8/LIO-9/LIO-10/LIO-12 gate 0193", Default0193Folder, has0193);
        Item("MLS-10 two algorithms same raw 0193", Default0193Folder, has0193);
        Item("VEH-7 vehicle raw drive", "raw vehicle session (not 0193 handheld)", false);
        Item("VEH-8 photo-cloud 2D-3D", "calibrated photo+cloud pairs", false);
        Item("UAS-8 UAS-LiDAR GCP", "UAS LiDAR flight with GCP", false);
        Item("UAS-9 photo+lidar same flight", "joint photo+lidar block", false);
        Item("ALS-7 ALS RTK campaign", "ALS strips + RTK", false);
        Item("ALS-8 ALS vs aerotriangulation", "ALS + photos", false);
        Item("RAIL-8 rail scan vs TLS", "rail lidar + TLS ballast profile", false);
        Item("RAIL-9 span TLS+photos", "bridge/span TLS and photos", false);
        Item("BOAT-7 boat + TLS/drone fill", "boat scan", false);
        Item("BOAT-8 echosounder", "position/attitude/sound speed", false);
        Item("TLS-A7 scanner check", "TLS on a known object", false);
        Item("TLS-A8 two TLS epochs", "two TLS epochs", false);
        Item("TLS-P8 real TLS stations metrics", "real TLS stations", false);
        Item("PHOTO-8 real flight GCP", "photogrammetry flight with GCP", false);
        Item("PHOTO-9 SfM vs TLS", "SfM + TLS with coverage and GCP", false);
        Item("PROD-7 DSM RMSE per cover", "flight GCP edge+centre", false);
        Item("PROD-8 DSM photo vs lidar", "forest and road DSM pair", false);

        string[] soft =
        {
            @"F:\New folder (2)\Magister\PRACA MAGISTERSKA\0100",
            @"F:\New folder (2)\Magister\PRACA MAGISTERSKA\0.43",
            @"F:\New folder (2)\Magister\PRACA MAGISTERSKA\bedkowski artykuły"
        };
        foreach (var p in soft)
            sb.AppendLine($"session-soft {(Directory.Exists(p) ? "PRESENT" : "MISSING")} {p}");

        return sb.ToString();
    }

    public static string WritePendingVisualVerdict(
        string outPath,
        string folder,
        string remeshSummary,
        string mergeLog)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        var sb = new StringBuilder();
        sb.AppendLine("scan=" + ClassifyContinuousScanId(folder).ToString("D4"));
        sb.AppendLine("folder=" + folder);
        sb.AppendLine("status=" + VerdictPendingVisual);
        sb.AppendLine("claim=NOT_PASS");
        sb.AppendLine("note=deskew=/imuDense=/RMSE are not sharpness PASS. Judge overlay vs referencja scan_lio.");
        sb.AppendLine("PreferRawMrpRemesh=ON");
        sb.AppendLine("global_refine=skipped (RAW×MRP remesh before pose-graph)");
        sb.AppendLine("summary=" + remeshSummary.Replace('\n', ' '));
        if (!string.IsNullOrWhiteSpace(mergeLog))
            sb.AppendLine("merge=" + mergeLog.Replace('\n', ' '));
        sb.AppendLine("GEO-246=open");
        File.WriteAllText(outPath, sb.ToString());
        return sb.ToString();
    }

    public static string DescribeGoldLioResult(string folder)
    {
        var dirs = EnumerateNearby(folder);
        var hits = new List<string>();
        foreach (var dir in dirs)
        {
            hits.AddRange(SafeFiles(dir, "HDMapping_params*.toml"));
            hits.AddRange(SafeFiles(dir, "HDMapping_results*.json"));
            hits.AddRange(SafeFiles(dir, "*params*.toml"));
            hits = hits.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        if (hits.Count == 0)
            return "gold_session_version=UNKNOWN (no HDMapping_params/results next to session; https://github.com/MapsHD/HDMapping)";

        var sb = new StringBuilder();
        sb.Append("gold_session_version_files=");
        sb.Append(string.Join(";", hits.Select(Path.GetFileName).Distinct()));
        foreach (var path in hits.Take(4))
        {
            string snippet = ReadVersionSnippet(path);
            if (snippet.Length > 0)
                sb.Append(" | ").Append(Path.GetFileName(path)).Append(':').Append(snippet);
        }
        return sb.ToString();
    }

    public static string DescribeGoldStep(string folder)
    {
        var dirs = EnumerateNearby(folder);
        bool scanLio = dirs.Any(d => SafeFiles(d, "scan_lio_*.laz").Length > 0);
        bool step2Hint = dirs.Any(d =>
            SafeFiles(d, "*refined*").Length > 0
            || SafeFiles(d, "*poses_step2*").Length > 0
            || Directory.Exists(Path.Combine(d, "step2")));
        if (!scanLio)
            return "gold_step=UNKNOWN (no scan_lio_*.laz)";
        return step2Hint
            ? "gold_step=scan_lio present; possible step2 artefacts — confirm on PC before treating wing shift as undistort"
            : "gold_step=scan_lio present; no step2 filename hint (still confirm on PC)";
    }

    private static void AppendScanLioStampLine(string folder, StringBuilder sb)
    {
        foreach (var dir in EnumerateNearby(folder))
        {
            var files = SafeFiles(dir, "scan_lio_*.laz");
            if (files.Length == 0) continue;
            try
            {
                var st = PointCloudLazIo.ReadGpsTimeStats(files[0], maxDeltaSamples: 800);
                double scale = st.SampleStamps.Count >= 3
                    ? ContinuousScanAssembler.DetectLidarStampScaleToSeconds(st.SampleStamps)
                    : 1.0;
                sb.AppendLine(
                    $"scan_lio_sample={Path.GetFileName(files[0])} raw=[{st.Min:G9}..{st.Max:G9}] " +
                    $"medDt={st.MedianPositiveDt:G6} unit={UnitNameFromScale(scale)} (gold sesja expected ns)");
            }
            catch (Exception ex)
            {
                sb.AppendLine("scan_lio stamp read failed: " + ex.Message);
            }
            return;
        }
        sb.AppendLine("scan_lio stamp: no scan_lio_*.laz found");
    }

    private static List<long> ReadImuTimestamps(string path, out string? unixNote, out string header)
    {
        unixNote = null;
        header = "";
        var times = new List<long>();
        int unixCol = -1;
        foreach (var line in File.ReadLines(path).Take(100_000))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            char c0 = line[0];
            if (c0 is '#' or '/' or 'a' or 'A' or 't' or 'T')
            {
                header = line.Trim();
                var hp = header.TrimStart('#', '/', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < hp.Length; i++)
                {
                    if (hp[i].Contains("unix", StringComparison.OrdinalIgnoreCase))
                        unixCol = i;
                }
                continue;
            }

            var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 1) continue;
            if (long.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long t))
                times.Add(t);
            else if (double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double td)
                     && double.IsFinite(td))
                times.Add(Math.Abs(td) < 1e12 ? (long)Math.Round(td * 1e9) : (long)Math.Round(td));

            if (unixCol >= 0 && unixCol < p.Length && unixNote is null)
                unixNote = "timestampUnix_sample=" + p[unixCol];
        }
        return times;
    }

    private static string ClassifyEpoch(double lidar0, double lidar1, double imu0, double imu1)
    {
        double mag = Math.Max(Math.Abs(lidar0), Math.Max(Math.Abs(lidar1), Math.Max(Math.Abs(imu0), Math.Abs(imu1))));
        if (mag > 1e8) return "unix-or-absolute";
        if (mag < 1e6) return "boot-relative";
        return "ambiguous";
    }

    private static string UnitNameFromScale(double scale)
    {
        if (Math.Abs(scale - 1e-9) < 1e-18) return "nanoseconds";
        if (Math.Abs(scale - 1e-6) < 1e-15) return "microseconds";
        if (Math.Abs(scale - 1e-3) < 1e-12) return "milliseconds";
        return "seconds";
    }

    private static double MedianPositiveDt(IReadOnlyList<long> times)
    {
        if (times.Count < 2) return 0;
        var dts = new List<double>(Math.Min(times.Count - 1, 400));
        for (int i = 1; i < times.Count && dts.Count < 400; i++)
        {
            double d = times[i] - times[i - 1];
            if (d > 0) dts.Add(d);
        }
        if (dts.Count == 0) return 0;
        dts.Sort();
        return dts[dts.Count / 2];
    }

    private static string? FindNearestScanLio(string lazDir, PointCloudBuffer primary)
    {
        var files = SafeFiles(lazDir, "scan_lio_*.laz");
        if (files.Length == 0) return null;
        if (!primary.HasTime || primary.Time is null || primary.Count == 0)
            return files[0];
        double midT = primary.Time[primary.Count / 2];
        string? best = null;
        double bestAbs = double.PositiveInfinity;
        foreach (var f in files.Take(40))
        {
            try
            {
                var st = PointCloudLazIo.ReadGpsTimeStats(f, maxDeltaSamples: 200);
                double scale = st.SampleStamps.Count >= 3
                    ? ContinuousScanAssembler.DetectLidarStampScaleToSeconds(st.SampleStamps)
                    : 1.0;
                double c = 0.5 * (st.Min + st.Max) * scale;
                double d = Math.Abs(c - midT);
                if (d < bestAbs)
                {
                    bestAbs = d;
                    best = f;
                }
            }
            catch
            {
                /* skip unreadable gold file */
            }
        }
        return best ?? files[0];
    }

    private static IEnumerable<string> EnumerateNearby(string folder)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(folder)) set.Add(folder);
        try
        {
            foreach (var sub in Directory.GetDirectories(folder, "lio_result*"))
                set.Add(sub);
        }
        catch { /* ignore */ }
        string? parent = Directory.GetParent(folder)?.FullName;
        if (parent is not null && Directory.Exists(parent))
        {
            try
            {
                foreach (var sub in Directory.GetDirectories(parent, "lio_result*"))
                    set.Add(sub);
            }
            catch { /* ignore */ }
        }
        return set;
    }

    private static string[] SafeFiles(string dir, string pattern)
    {
        try { return Directory.GetFiles(dir, pattern); }
        catch { return Array.Empty<string>(); }
    }

    private static string ReadVersionSnippet(string path)
    {
        try
        {
            foreach (var line in File.ReadLines(path).Take(80))
            {
                if (line.Contains("version", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("hdmapping", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("use_uniform_point_timestamps", StringComparison.OrdinalIgnoreCase)
                    || line.Contains("filter_threshold_xy", StringComparison.OrdinalIgnoreCase))
                    return line.Trim();
            }
        }
        catch { /* ignore */ }
        return "";
    }
}
