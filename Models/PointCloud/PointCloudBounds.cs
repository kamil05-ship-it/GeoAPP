using System;

namespace GeoAPP.Models.PointCloud;

public readonly struct PointCloudBounds
{
    public double MinX { get; }
    public double MinY { get; }
    public double MinZ { get; }
    public double MaxX { get; }
    public double MaxY { get; }
    public double MaxZ { get; }

    public PointCloudBounds(double minX, double minY, double minZ, double maxX, double maxY, double maxZ)
    {
        MinX = minX;
        MinY = minY;
        MinZ = minZ;
        MaxX = maxX;
        MaxY = maxY;
        MaxZ = maxZ;
    }

    public double CenterX => (MinX + MaxX) * 0.5;
    public double CenterY => (MinY + MaxY) * 0.5;
    public double CenterZ => (MinZ + MaxZ) * 0.5;
    public double SizeX => MaxX - MinX;
    public double SizeY => MaxY - MinY;
    public double SizeZ => MaxZ - MinZ;
    public double Diagonal => Math.Sqrt(SizeX * SizeX + SizeY * SizeY + SizeZ * SizeZ);

    public static PointCloudBounds Empty => new(
        double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity,
        double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);

    public bool IsValid => MinX <= MaxX && MinY <= MaxY && MinZ <= MaxZ;

    public PointCloudBounds Expand(double x, double y, double z) => new(
        Math.Min(MinX, x), Math.Min(MinY, y), Math.Min(MinZ, z),
        Math.Max(MaxX, x), Math.Max(MaxY, y), Math.Max(MaxZ, z));

    public PointCloudBounds Union(PointCloudBounds other) => new(
        Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY), Math.Min(MinZ, other.MinZ),
        Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY), Math.Max(MaxZ, other.MaxZ));

    public bool Intersects(PointCloudBounds other) =>
        MinX <= other.MaxX && MaxX >= other.MinX &&
        MinY <= other.MaxY && MaxY >= other.MinY &&
        MinZ <= other.MaxZ && MaxZ >= other.MinZ;

    /// <summary>
    /// True when span looks like CRS/outlier blow-up (e.g. IMU timestamp parsed as X ≈ 1e10 m),
    /// not a real survey extent.
    /// </summary>
    public bool IsAbsurdSurveySpan => IsValid && Diagonal > AbsurdDiagonalMeters;

    public const double AbsurdDiagonalMeters = 1e6; // 1000 km
}
