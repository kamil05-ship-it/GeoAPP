using System;
using System.Collections.Generic;
using System.Globalization;
using GeoAPP.Models.Analysis;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Objętość / nasyp-wykop oraz powierzchnia 3D z DEM —
/// jak *Raster → Surface Volume* i surface area w QGIS (MVP na HeightGrid).
/// </summary>
public static class SurfaceVolumeService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct VolumeReport(
        double PlanarAreaM2,
        double SurfaceArea3dM2,
        double VolumeAboveM3,
        double VolumeBelowM3,
        double VolumeNetM3,
        double AreaAboveM2,
        double AreaBelowM2,
        double BaseLevel,
        int CellCount,
        string Summary);

    public static VolumeReport Compute(HeightGrid grid, double baseLevel)
    {
        if (grid.Columns < 1 || grid.Rows < 1 || grid.CellSize <= 0)
            throw new InvalidOperationException("DEM jest pusty lub ma niepoprawny cell size.");

        double cellArea = grid.CellSize * grid.CellSize;
        double planar = 0, area3d = 0;
        double volAbove = 0, volBelow = 0;
        double areaAbove = 0, areaBelow = 0;
        int n = 0;

        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!grid.HasValue[r, c]) continue;
            double h = grid.Values[r, c];
            if (!double.IsFinite(h)) continue;

            n++;
            planar += cellArea;
            double slopeFactor = CellSlopeFactor(grid, r, c);
            area3d += cellArea * slopeFactor;

            double dh = h - baseLevel;
            if (dh > 0)
            {
                volAbove += dh * cellArea;
                areaAbove += cellArea;
            }
            else if (dh < 0)
            {
                volBelow += (-dh) * cellArea;
                areaBelow += cellArea;
            }
        }

        if (n == 0)
            throw new InvalidOperationException("DEM nie zawiera komórek z wartością H.");

        double net = volAbove - volBelow;
        string summary =
            $"Volume (H₀={baseLevel.ToString("F3", Inv)}): nasyp={volAbove.ToString("F2", Inv)} m³, " +
            $"wykop={volBelow.ToString("F2", Inv)} m³, netto={net.ToString("F2", Inv)} m³; " +
            $"P_xy={planar.ToString("F1", Inv)} m², P_3D={area3d.ToString("F1", Inv)} m², n={n}";

        return new VolumeReport(
            planar, area3d, volAbove, volBelow, net, areaAbove, areaBelow, baseLevel, n, summary);
    }

    public static IReadOnlyList<AnalysisResultRow> ToResultRows(VolumeReport report)
    {
        return
        [
            Row("Volume", "H₀ (poziom odniesienia)", report.BaseLevel.ToString("F3", Inv), "m", "", report.BaseLevel),
            Row("Volume", "Nasyp (powyżej H₀)", report.VolumeAboveM3.ToString("F2", Inv), "m³",
                $"P={report.AreaAboveM2.ToString("F1", Inv)} m²", report.VolumeAboveM3),
            Row("Volume", "Wykop (poniżej H₀)", report.VolumeBelowM3.ToString("F2", Inv), "m³",
                $"P={report.AreaBelowM2.ToString("F1", Inv)} m²", report.VolumeBelowM3),
            Row("Volume", "Netto (nasyp−wykop)", report.VolumeNetM3.ToString("F2", Inv), "m³", "", report.VolumeNetM3),
            Row("Volume", "Powierzchnia rzutu XY", report.PlanarAreaM2.ToString("F2", Inv), "m²",
                $"komórek={report.CellCount}", report.PlanarAreaM2),
            Row("Volume", "Powierzchnia 3D (skośna)", report.SurfaceArea3dM2.ToString("F2", Inv), "m²",
                "√(1+(∂z/∂x)²+(∂z/∂y)²)×ΔA", report.SurfaceArea3dM2),
        ];
    }

    /// <summary>Hillshade 0…255 (Horn), azymut 315°, wysokości słońca 45°.</summary>
    public static HeightGrid ComputeHillshade(HeightGrid grid, double azimuthDeg = 315, double altitudeDeg = 45)
    {
        double az = azimuthDeg * Math.PI / 180.0;
        double alt = altitudeDeg * Math.PI / 180.0;
        double cosAlt = Math.Cos(alt), sinAlt = Math.Sin(alt);
        var values = new double[grid.Rows, grid.Columns];
        var has = new bool[grid.Rows, grid.Columns];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;

        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!grid.HasValue[r, c]) continue;
            if (!TryDerivatives(grid, r, c, out double dzdx, out double dzdy))
            {
                values[r, c] = 128;
                has[r, c] = true;
                continue;
            }

            double slope = Math.Atan(Math.Sqrt(dzdx * dzdx + dzdy * dzdy));
            double aspect = Math.Atan2(-dzdx, dzdy);
            double shade = 255.0 * (cosAlt * Math.Cos(slope) + sinAlt * Math.Sin(slope) * Math.Cos(az - aspect));
            shade = Math.Clamp(shade, 0, 255);
            values[r, c] = shade;
            has[r, c] = true;
            min = Math.Min(min, shade);
            max = Math.Max(max, shade);
        }

        return new HeightGrid
        {
            OriginX = grid.OriginX,
            OriginY = grid.OriginY,
            CellSize = grid.CellSize,
            Columns = grid.Columns,
            Rows = grid.Rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(min) ? min : 0,
            MaxH = double.IsFinite(max) ? max : 255,
            Source = $"Hillshade az={azimuthDeg:F0}° alt={altitudeDeg:F0}°"
        };
    }

    public static IReadOnlyList<AnalysisResultRow> HillshadeSummary(HeightGrid shade)
    {
        double sum = 0;
        int n = 0;
        for (int r = 0; r < shade.Rows; r++)
        for (int c = 0; c < shade.Columns; c++)
        {
            if (!shade.HasValue[r, c]) continue;
            sum += shade.Values[r, c];
            n++;
        }

        return
        [
            Row("Hillshade", "Komórki", n.ToString(Inv), "", shade.Source, n),
            Row("Hillshade", "Średnia", (n > 0 ? sum / n : 0).ToString("F1", Inv), "0–255", "", n > 0 ? sum / n : 0),
            Row("Hillshade", "Min / Max", $"{shade.MinH:F0} / {shade.MaxH:F0}", "", "")
        ];
    }

    /// <summary>Aspect 0…360° (azymut spadku, 0=N, zgodnie z ruchem wskazówek) — raster jak QGIS Aspect.</summary>
    public static HeightGrid ComputeAspect(HeightGrid grid)
    {
        var values = new double[grid.Rows, grid.Columns];
        var has = new bool[grid.Rows, grid.Columns];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;

        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!grid.HasValue[r, c]) continue;
            if (!TryDerivatives(grid, r, c, out double dzdx, out double dzdy))
                continue;

            // atan2(-dzdx, dzdy) → radians; convert to compass degrees
            double aspectRad = Math.Atan2(-dzdx, dzdy);
            double deg = aspectRad * 180.0 / Math.PI;
            if (deg < 0) deg += 360.0;
            // flat: near-zero slope → NoData-like -1 marked as has=false for flat
            double slope = Math.Atan(Math.Sqrt(dzdx * dzdx + dzdy * dzdy));
            if (slope < 1e-6)
                continue;

            values[r, c] = deg;
            has[r, c] = true;
            min = Math.Min(min, deg);
            max = Math.Max(max, deg);
        }

        return new HeightGrid
        {
            OriginX = grid.OriginX,
            OriginY = grid.OriginY,
            CellSize = grid.CellSize,
            Columns = grid.Columns,
            Rows = grid.Rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(min) ? min : 0,
            MaxH = double.IsFinite(max) ? max : 360,
            Source = "Aspect ° (0=N)"
        };
    }

    public static IReadOnlyList<AnalysisResultRow> AspectSummary(HeightGrid aspect)
    {
        double sum = 0;
        int n = 0;
        for (int r = 0; r < aspect.Rows; r++)
        for (int c = 0; c < aspect.Columns; c++)
        {
            if (!aspect.HasValue[r, c]) continue;
            sum += aspect.Values[r, c];
            n++;
        }

        return
        [
            Row("Aspect", "Komórki", n.ToString(Inv), "", aspect.Source, n),
            Row("Aspect", "Średnia", (n > 0 ? sum / n : 0).ToString("F1", Inv), "°", "", n > 0 ? sum / n : 0),
            Row("Aspect", "Min / Max", $"{aspect.MinH:F1} / {aspect.MaxH:F1}", "°", "")
        ];
    }

    private static double CellSlopeFactor(HeightGrid grid, int r, int c)
    {
        if (!TryDerivatives(grid, r, c, out double dzdx, out double dzdy))
            return 1.0;
        return Math.Sqrt(1.0 + dzdx * dzdx + dzdy * dzdy);
    }

    private static bool TryDerivatives(HeightGrid grid, int r, int c, out double dzdx, out double dzdy)
    {
        dzdx = 0;
        dzdy = 0;
        double cs = grid.CellSize;
        if (cs <= 0) return false;

        if (c > 0 && c < grid.Columns - 1 &&
            grid.HasValue[r, c - 1] && grid.HasValue[r, c + 1])
            dzdx = (grid.Values[r, c + 1] - grid.Values[r, c - 1]) / (2 * cs);
        else if (c < grid.Columns - 1 && grid.HasValue[r, c] && grid.HasValue[r, c + 1])
            dzdx = (grid.Values[r, c + 1] - grid.Values[r, c]) / cs;
        else if (c > 0 && grid.HasValue[r, c] && grid.HasValue[r, c - 1])
            dzdx = (grid.Values[r, c] - grid.Values[r, c - 1]) / cs;
        else
            return false;

        if (r > 0 && r < grid.Rows - 1 &&
            grid.HasValue[r - 1, c] && grid.HasValue[r + 1, c])
            dzdy = (grid.Values[r + 1, c] - grid.Values[r - 1, c]) / (2 * cs);
        else if (r < grid.Rows - 1 && grid.HasValue[r, c] && grid.HasValue[r + 1, c])
            dzdy = (grid.Values[r + 1, c] - grid.Values[r, c]) / cs;
        else if (r > 0 && grid.HasValue[r, c] && grid.HasValue[r - 1, c])
            dzdy = (grid.Values[r, c] - grid.Values[r - 1, c]) / cs;
        else
            return false;

        return true;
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
