using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models.Analysis;
using GeoAPP.Services;

namespace GeoAPP.Services.Analysis;

/// <summary>QA DEM: pokrycie / GSD / dziury, histogram H, hypsometry, protokół CSV/PDF pack.</summary>
public static class DemQaReportService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct QaReport(
        IReadOnlyList<AnalysisResultRow> Rows,
        IReadOnlyList<(double BinCenter, int Count)> Histogram,
        string Summary);

    public static QaReport Build(HeightGrid grid, int histogramBins = 10)
    {
        int total = grid.Rows * grid.Columns;
        int valid = 0;
        int holes = 0;
        double sum = 0;
        var values = new List<double>();
        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!grid.HasValue[r, c] || !double.IsFinite(grid.Values[r, c]))
            {
                holes++;
                continue;
            }

            valid++;
            sum += grid.Values[r, c];
            values.Add(grid.Values[r, c]);
        }

        double coverage = total > 0 ? 100.0 * valid / total : 0;
        double gsd = grid.CellSize;
        double mean = valid > 0 ? sum / valid : 0;

        var rows = new List<AnalysisResultRow>
        {
            Row("QA", "Komórki łącznie", total.ToString(Inv), "", $"{grid.Columns}×{grid.Rows}", total),
            Row("QA", "Ważne", valid.ToString(Inv), "", "", valid),
            Row("QA", "Dziury / NoData", holes.ToString(Inv), "", "", holes),
            Row("QA", "Pokrycie", coverage.ToString("F1", Inv), "%", "", coverage),
            Row("QA", "GSD / cell", gsd.ToString("F3", Inv), "m", grid.Source, gsd),
            Row("QA", "H min/max", $"{grid.MinH:F3} / {grid.MaxH:F3}", "m", "", grid.MaxH - grid.MinH),
            Row("QA", "H średnia", mean.ToString("F3", Inv), "m", "", mean)
        };

        var hist = BuildHistogram(values, histogramBins);
        foreach (var (center, count) in hist)
        {
            rows.Add(Row("Histogram", $"bin {center.ToString("F2", Inv)}", count.ToString(Inv), "", "", count));
        }

        // hypsometric: cumulative area fraction vs H
        if (values.Count > 0)
        {
            values.Sort();
            for (int i = 0; i < 5; i++)
            {
                double frac = (i + 1) / 5.0;
                int idx = Math.Clamp((int)Math.Round(frac * (values.Count - 1)), 0, values.Count - 1);
                rows.Add(Row("Hypsometry", $"{(frac * 100):F0}% powierzchni ≤",
                    values[idx].ToString("F3", Inv), "m", "", values[idx]));
            }
        }

        string summary =
            $"DEM QA: pokrycie {coverage:F1}%, GSD={gsd:F2} m, dziury={holes}, H {grid.MinH:F2}…{grid.MaxH:F2}.";
        return new QaReport(rows, hist, summary);
    }

    public static void ExportCsvPack(string directory, QaReport report, HeightGrid? grid = null)
    {
        Directory.CreateDirectory(directory);
        string qaPath = Path.Combine(directory, "dem-qa.csv");
        AnalysisTableExporter.ExportCsv(qaPath, report.Rows);

        string histPath = Path.Combine(directory, "dem-histogram.csv");
        var sb = new StringBuilder();
        sb.AppendLine("bin_center,count");
        foreach (var (c, n) in report.Histogram)
            sb.AppendLine(string.Create(Inv, $"{c:G17},{n}"));
        File.WriteAllText(histPath, sb.ToString(), Encoding.UTF8);

        if (grid is not null)
        {
            string xyz = Path.Combine(directory, "dem.xyz");
            DemRasterIo.ExportXyz(grid, xyz);
        }
    }

    public static void ExportProtocolPdf(string filePath, QaReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("GeoAPP — protokół analizy DEM / QA");
        sb.AppendLine(report.Summary);
        sb.AppendLine();
        foreach (AnalysisResultRow r in report.Rows)
            sb.AppendLine($"{r.Category}\t{r.Name}\t{r.Value} {r.Unit}\t{r.Details}");

        ProtocolDocumentExporter.ExportText(filePath, sb.ToString(), "PDF");
    }

    private static List<(double BinCenter, int Count)> BuildHistogram(List<double> values, int bins)
    {
        var result = new List<(double, int)>();
        if (values.Count == 0 || bins < 1) return result;
        double min = values.Min(), max = values.Max();
        if (Math.Abs(max - min) < 1e-12)
        {
            result.Add((min, values.Count));
            return result;
        }

        double w = (max - min) / bins;
        var counts = new int[bins];
        foreach (double v in values)
        {
            int i = (int)Math.Floor((v - min) / w);
            if (i >= bins) i = bins - 1;
            if (i < 0) i = 0;
            counts[i]++;
        }

        for (int i = 0; i < bins; i++)
            result.Add((min + (i + 0.5) * w, counts[i]));
        return result;
    }

    private static AnalysisResultRow Row(
        string cat, string name, string value, string unit, string details, double? num = null) =>
        new()
        {
            Category = cat,
            Name = name,
            Value = value,
            Unit = unit,
            Details = details,
            NumericValue = num
        };
}
