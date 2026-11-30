using System;

namespace GeoAPP.Models.Analysis;

/// <summary>Prosta siatka wysokości (DEM/DSM lite) w układzie mapy.</summary>
public sealed class HeightGrid
{
    public double OriginX { get; init; }
    public double OriginY { get; init; }
    public double CellSize { get; init; }
    public int Columns { get; init; }
    public int Rows { get; init; }
    public double[,] Values { get; init; } = new double[0, 0];
    public bool[,] HasValue { get; init; } = new bool[0, 0];
    public double MinH { get; init; }
    public double MaxH { get; init; }
    public string Source { get; init; } = "";

    public bool TrySample(double x, double y, out double h)
    {
        h = 0;
        if (Columns < 2 || Rows < 2 || CellSize <= 0) return false;
        double fx = (x - OriginX) / CellSize;
        double fy = (y - OriginY) / CellSize;
        int c0 = (int)Math.Floor(fx);
        int r0 = (int)Math.Floor(fy);
        if (c0 < 0 || r0 < 0 || c0 >= Columns - 1 || r0 >= Rows - 1) return false;
        if (!HasValue[r0, c0] || !HasValue[r0, c0 + 1] || !HasValue[r0 + 1, c0] || !HasValue[r0 + 1, c0 + 1])
            return false;

        double tx = fx - c0;
        double ty = fy - r0;
        double v00 = Values[r0, c0];
        double v10 = Values[r0, c0 + 1];
        double v01 = Values[r0 + 1, c0];
        double v11 = Values[r0 + 1, c0 + 1];
        h = (1 - tx) * (1 - ty) * v00 + tx * (1 - ty) * v10 + (1 - tx) * ty * v01 + tx * ty * v11;
        return double.IsFinite(h);
    }
}
