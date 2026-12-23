using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.Monitoring;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drawing;
using GeoAPP.Services.Modeling;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Monitoring;

/// <summary>
/// Porównanie epok: wyrównanie chmur, ΔH, punkty kontrolne, działki, przekrój różnicowy, serie czasowe, progi.
/// Reuse MlsEpochAligner + SurfaceSectionService.
/// </summary>
public static class EpochCompareService
{
    public sealed class ControlPointDelta
    {
        public required string Number { get; init; }
        public double DeltaE { get; init; }
        public double DeltaN { get; init; }
        public double DeltaH { get; init; }
        public double HorizontalM { get; init; }
        public bool Outlier { get; init; }
    }

    public sealed class ControlPointReport
    {
        public List<ControlPointDelta> Items { get; init; } = [];
        public double RmsE { get; init; }
        public double RmsN { get; init; }
        public double RmsH { get; init; }
        public double Rms2D { get; init; }
        public int OutlierCount { get; init; }
        public string Summary { get; init; } = "";
    }

    public sealed class DeltaHSample
    {
        public double X { get; init; }
        public double Y { get; init; }
        public double ZRef { get; init; }
        public double ZMov { get; init; }
        public double DeltaH { get; init; }
    }

    public sealed class DeltaHMap
    {
        public List<DeltaHSample> Samples { get; init; } = [];
        public double Min { get; init; }
        public double Max { get; init; }
        public double Mean { get; init; }
        public double Rms { get; init; }
        public string Summary { get; init; } = "";
    }

    public sealed class ParcelAreaDelta
    {
        public required string Number { get; init; }
        public double AreaA { get; init; }
        public double AreaB { get; init; }
        public double DeltaArea { get; init; }
        public double DeltaPercent { get; init; }
    }

    public sealed class DifferentialSection
    {
        public List<SurfaceSectionSample> SamplesA { get; init; } = [];
        public List<SurfaceSectionSample> SamplesB { get; init; } = [];
        public List<(double Station, double DeltaH)> Delta { get; init; } = [];
        public string Summary { get; init; } = "";
    }

    public sealed class TimeSeriesPoint
    {
        public List<(DateTimeOffset Date, double X, double Y, double H)> Samples { get; init; } = [];
        public double TrendDeltaH { get; init; }
        public string Summary { get; init; } = "";
    }

    public sealed class ThresholdAlarm
    {
        public bool Triggered { get; init; }
        public string Message { get; init; } = "";
        public double MaxAbsDelta { get; init; }
    }

    public static async Task<MlsEpochAligner.EpochAlignmentResult> AlignCloudsAsync(
        PointCloudBuffer reference,
        PointCloudBuffer moving,
        CancellationToken ct = default) =>
        await MlsEpochAligner.AlignAsync(reference, moving, ct: ct).ConfigureAwait(false);

    public static DeltaHMap ComputeDeltaHMap(
        PointCloudBuffer reference,
        PointCloudBuffer movingAligned,
        int maxSamples = 5000)
    {
        var samples = new List<DeltaHSample>();
        int step = Math.Max(1, Math.Min(reference.Count, movingAligned.Count) / maxSamples);
        double sum = 0, sumSq = 0;
        int n = 0;
        double min = double.PositiveInfinity, max = double.NegativeInfinity;

        // NN grid lite: porównaj próbki reference z moving po XY
        var movGrid = SampleToList(movingAligned, maxSamples);
        for (int i = 0; i < reference.Count; i += step)
        {
            double x = reference.OriginX + reference.X[i];
            double y = reference.OriginY + reference.Y[i];
            double zRef = reference.OriginZ + reference.Z[i];
            double bestZ = zRef;
            double bestD2 = double.PositiveInfinity;
            foreach (var m in movGrid)
            {
                double dx = m.X - x, dy = m.Y - y;
                double d2 = dx * dx + dy * dy;
                if (d2 < bestD2) { bestD2 = d2; bestZ = m.Z; }
            }
            if (bestD2 > 25) continue; // > 5 m
            double dh = bestZ - zRef;
            samples.Add(new DeltaHSample { X = x, Y = y, ZRef = zRef, ZMov = bestZ, DeltaH = dh });
            sum += dh; sumSq += dh * dh; n++;
            if (dh < min) min = dh;
            if (dh > max) max = dh;
        }

        double mean = n > 0 ? sum / n : 0;
        double rms = n > 1 ? Math.Sqrt(sumSq / n) : 0;
        string summary = $"ΔH: n={n}, μ={mean:F3} m, RMS={rms:F3} m, range=[{min:F3}…{max:F3}]";
        return new DeltaHMap
        {
            Samples = samples,
            Min = n > 0 ? min : 0,
            Max = n > 0 ? max : 0,
            Mean = mean,
            Rms = rms,
            Summary = summary
        };
    }

    public static string CompareEpochMetric(
        PointCloudBuffer reference,
        PointCloudBuffer moving,
        PublicationQa.RailHydroTlsQa.EpochMetric metric,
        double scannerSigmaM)
    {
        var map = ComputeDeltaHMap(reference, moving);
        double value = metric == PublicationQa.RailHydroTlsQa.EpochMetric.DeltaH ? map.Rms : map.Rms;
        if (metric == PublicationQa.RailHydroTlsQa.EpochMetric.C2C)
            value = map.Rms;
        if (metric == PublicationQa.RailHydroTlsQa.EpochMetric.M3C2)
            value = map.Mean; // signed mean as M3C2-lite stand-in on synthetic pairs
        return PublicationQa.RailHydroTlsQa.EpochMetricReport(metric, scannerSigmaM, value);
    }

    public static ControlPointReport CompareControlPoints(
        IReadOnlyList<SurveyPoint> reference,
        IReadOnlyList<SurveyPoint> moving,
        double outlierThresholdM = 0.05)
    {
        var items = new List<ControlPointDelta>();
        foreach (SurveyPoint r in reference)
        {
            SurveyPoint? m = moving.FirstOrDefault(p =>
                string.Equals(p.Number, r.Number, StringComparison.OrdinalIgnoreCase));
            if (m is null) continue;
            if (!TryCoord(r, out double re, out double rn, out double rh) ||
                !TryCoord(m, out double me, out double mn, out double mh))
                continue;
            double de = me - re, dn = mn - rn, dh = mh - rh;
            double h2 = Math.Sqrt(de * de + dn * dn);
            bool outlier = Math.Abs(dh) > outlierThresholdM || h2 > outlierThresholdM * 2;
            items.Add(new ControlPointDelta
            {
                Number = r.Number,
                DeltaE = de,
                DeltaN = dn,
                DeltaH = dh,
                HorizontalM = h2,
                Outlier = outlier
            });
        }

        if (items.Count == 0)
            return new ControlPointReport { Summary = "Brak wspólnych punktów kontrolnych." };

        double rmsE = Rms(items.Select(i => i.DeltaE));
        double rmsN = Rms(items.Select(i => i.DeltaN));
        double rmsH = Rms(items.Select(i => i.DeltaH));
        double rms2D = Rms(items.Select(i => i.HorizontalM));
        int outliers = items.Count(i => i.Outlier);
        return new ControlPointReport
        {
            Items = items,
            RmsE = rmsE,
            RmsN = rmsN,
            RmsH = rmsH,
            Rms2D = rms2D,
            OutlierCount = outliers,
            Summary = $"PK: n={items.Count}, RMS E={rmsE:F4} N={rmsN:F4} H={rmsH:F4} m, outliers={outliers}"
        };
    }

    public static List<ParcelAreaDelta> CompareParcelAreas(DrawingDocument docA, DrawingDocument docB)
    {
        var result = new List<ParcelAreaDelta>();
        foreach (DrawingParcel pa in docA.Parcels)
        {
            DrawingParcel? pb = docB.Parcels.FirstOrDefault(p =>
                string.Equals(p.Number, pa.Number, StringComparison.OrdinalIgnoreCase));
            double areaA = pa.Vertices.Count >= 3 ? Math.Abs(DrawingGeometry.PolygonArea(pa.Vertices)) : 0;
            double areaB = pb is { Vertices.Count: >= 3 }
                ? Math.Abs(DrawingGeometry.PolygonArea(pb.Vertices))
                : 0;
            double delta = areaB - areaA;
            double pct = areaA > 1e-6 ? 100 * delta / areaA : 0;
            result.Add(new ParcelAreaDelta
            {
                Number = pa.Number,
                AreaA = areaA,
                AreaB = areaB,
                DeltaArea = delta,
                DeltaPercent = pct
            });
        }
        return result;
    }

    public static DifferentialSection ComputeDifferentialSection(
        SurfaceModel surfaceA,
        SurfaceModel surfaceB,
        IReadOnlyList<MapVertex> axis,
        double stepMeters = 2.0)
    {
        var secA = SurfaceSectionService.SampleAlongAxis(surfaceA, axis, stepMeters);
        var secB = SurfaceSectionService.SampleAlongAxis(surfaceB, axis, stepMeters);
        var delta = new List<(double Station, double DeltaH)>();
        int n = Math.Min(secA.Samples.Count, secB.Samples.Count);
        for (int i = 0; i < n; i++)
        {
            double st = secA.Samples[i].Station;
            double dh = secB.Samples[i].Z - secA.Samples[i].Z;
            delta.Add((st, dh));
        }
        double maxAbs = delta.Count > 0 ? delta.Max(d => Math.Abs(d.DeltaH)) : 0;
        return new DifferentialSection
        {
            SamplesA = secA.Samples,
            SamplesB = secB.Samples,
            Delta = delta,
            Summary = $"Przekrój różnicowy A−B: {delta.Count} stacji, max|ΔH|={maxAbs:F3} m"
        };
    }

    public static TimeSeriesPoint BuildTimeSeries(
        IReadOnlyList<EpochRecord> epochs,
        double queryX,
        double queryY,
        Func<string, SurfaceModel?> surfaceResolver)
    {
        var samples = new List<(DateTimeOffset Date, double X, double Y, double H)>();
        foreach (EpochRecord ep in epochs.OrderBy(e => e.EpochDate))
        {
            if (string.IsNullOrWhiteSpace(ep.SurfaceModelId)) continue;
            SurfaceModel? surf = surfaceResolver(ep.SurfaceModelId);
            if (surf is null) continue;
            double h = SurfaceSectionService.InterpolateZ(surf, queryX, queryY);
            samples.Add((ep.EpochDate, queryX, queryY, h));
        }
        double trend = samples.Count >= 2 ? samples[^1].H - samples[0].H : 0;
        return new TimeSeriesPoint
        {
            Samples = samples,
            TrendDeltaH = trend,
            Summary = $"Seria czasowa ({queryX:F1},{queryY:F1}): {samples.Count} epok, ΔH={trend:F3} m"
        };
    }

    public static ThresholdAlarm CheckThreshold(DeltaHMap map, double maxAbsDeltaM)
    {
        double maxAbs = map.Samples.Count > 0
            ? map.Samples.Max(s => Math.Abs(s.DeltaH))
            : 0;
        bool triggered = maxAbs > maxAbsDeltaM;
        return new ThresholdAlarm
        {
            Triggered = triggered,
            MaxAbsDelta = maxAbs,
            Message = triggered
                ? $"ALARM: |ΔH|max={maxAbs:F3} m > próg {maxAbsDeltaM:F3} m"
                : $"OK: |ΔH|max={maxAbs:F3} m ≤ próg {maxAbsDeltaM:F3} m"
        };
    }

    public static string BuildProtocolText(
        EpochRecord? epochRef,
        EpochRecord? epochMov,
        ControlPointReport? control,
        DeltaHMap? deltaH,
        IReadOnlyList<ParcelAreaDelta>? parcels,
        DifferentialSection? section)
    {
        var sb = new StringBuilder();
        sb.AppendLine("PROTOKÓŁ PORÓWNANIA EPOK — GeoAPP Monitoring");
        sb.AppendLine($"Data raportu: {DateTime.Now:yyyy-MM-dd HH:mm}");
        if (epochRef is not null)
            sb.AppendLine($"Epoka referencyjna: {epochRef.EpochDate:yyyy-MM-dd} ({epochRef.Source}) CRS={epochRef.Crs}");
        if (epochMov is not null)
            sb.AppendLine($"Epoka ruchoma:    {epochMov.EpochDate:yyyy-MM-dd} ({epochMov.Source}) CRS={epochMov.Crs}");
        sb.AppendLine();
        if (control is not null)
        {
            sb.AppendLine("--- Punkty kontrolne ---");
            sb.AppendLine(control.Summary);
            foreach (var c in control.Items.Take(50))
                sb.AppendLine($"  {c.Number}: ΔE={c.DeltaE:F4} ΔN={c.DeltaN:F4} ΔH={c.DeltaH:F4} m{(c.Outlier ? " *" : "")}");
        }
        if (deltaH is not null)
        {
            sb.AppendLine();
            sb.AppendLine("--- Mapa różnic ΔH ---");
            sb.AppendLine(deltaH.Summary);
        }
        if (parcels is { Count: > 0 })
        {
            sb.AppendLine();
            sb.AppendLine("--- Działki ΔP ---");
            foreach (var p in parcels)
                sb.AppendLine($"  {p.Number}: {p.AreaA:F2} → {p.AreaB:F2} m² (Δ={p.DeltaArea:F2}, {p.DeltaPercent:F1}%)");
        }
        if (section is not null)
        {
            sb.AppendLine();
            sb.AppendLine("--- Przekrój różnicowy ---");
            sb.AppendLine(section.Summary);
        }
        return sb.ToString();
    }

    public static string ExportDeltaHCsv(DeltaHMap map)
    {
        var sb = new StringBuilder();
        sb.AppendLine("X;Y;Z_ref;Z_mov;DeltaH");
        foreach (var s in map.Samples)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{s.X:F4};{s.Y:F4};{s.ZRef:F4};{s.ZMov:F4};{s.DeltaH:F4}"));
        return sb.ToString();
    }

    public static string ExportControlCsv(ControlPointReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Nr;DeltaE;DeltaN;DeltaH;Horiz;Outlier");
        foreach (var c in report.Items)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{c.Number};{c.DeltaE:F4};{c.DeltaN:F4};{c.DeltaH:F4};{c.HorizontalM:F4};{(c.Outlier ? 1 : 0)}"));
        sb.AppendLine($"# RMS E={report.RmsE:F4} N={report.RmsN:F4} H={report.RmsH:F4}");
        return sb.ToString();
    }

    private static List<(double X, double Y, double Z)> SampleToList(PointCloudBuffer cloud, int max)
    {
        var list = new List<(double, double, double)>(Math.Min(cloud.Count, max));
        int step = Math.Max(1, cloud.Count / max);
        for (int i = 0; i < cloud.Count; i += step)
            list.Add((cloud.OriginX + cloud.X[i], cloud.OriginY + cloud.Y[i], cloud.OriginZ + cloud.Z[i]));
        return list;
    }

    private static bool TryCoord(SurveyPoint p, out double e, out double n, out double h)
    {
        e = n = h = 0;
        return double.TryParse(Normalize(p.X), NumberStyles.Float, CultureInfo.InvariantCulture, out e) &&
               double.TryParse(Normalize(p.Y), NumberStyles.Float, CultureInfo.InvariantCulture, out n) &&
               double.TryParse(Normalize(p.H), NumberStyles.Float, CultureInfo.InvariantCulture, out h);
    }

    private static string Normalize(string? s) => (s ?? "0").Replace(',', '.').Trim();

    private static double Rms(IEnumerable<double> values)
    {
        var arr = values.ToArray();
        if (arr.Length == 0) return 0;
        return Math.Sqrt(arr.Sum(v => v * v) / arr.Length);
    }
}