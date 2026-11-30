using System;
using System.Threading;

namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Chmura w układzie SoA (Structure of Arrays) — lepsza lokalność cache niż lista struktur Point3.
/// Współrzędne lokalne względem Origin (double) trzymane jako float.
/// </summary>
public sealed class PointCloudBuffer
{
    private float[] _x = Array.Empty<float>();
    private float[] _y = Array.Empty<float>();
    private float[] _z = Array.Empty<float>();
    private float[] _intensity = Array.Empty<float>();
    private byte[] _r = Array.Empty<byte>();
    private byte[] _g = Array.Empty<byte>();
    private byte[] _b = Array.Empty<byte>();
    private byte[] _classification = Array.Empty<byte>();
    private double[]? _time;
    private int _count;
    private int _capacity;
    private PointCloudBounds _bounds = PointCloudBounds.Empty;
    private bool _hasRgb;
    private bool _hasIntensity;
    private bool _hasTime;
    private bool _hasClassification;

    public string Name { get; set; } = "cloud";
    public string SourcePath { get; set; } = "";
    public ScannerKind ScannerKind { get; set; } = ScannerKind.Auto;

    /// <summary>Początek lokalnego układu (świat double).</summary>
    public double OriginX { get; private set; }
    public double OriginY { get; private set; }
    public double OriginZ { get; private set; }
    public bool HasOrigin { get; private set; }

    public int Count => Volatile.Read(ref _count);
    public bool HasRgb => _hasRgb;
    public bool HasIntensity => _hasIntensity;
    public bool HasTime => _hasTime;
    public bool HasClassification => _hasClassification;
    public PointCloudBounds Bounds => _bounds;
    public float[] X => _x;
    public float[] Y => _y;
    public float[] Z => _z;
    public float[] Intensity => _intensity;
    public byte[] R => _r;
    public byte[] G => _g;
    public byte[] B => _b;
    public byte[] Classification => _classification;
    public double[]? Time => _time;

    public void EnsureCapacity(int capacity)
    {
        if (capacity <= _capacity) return;
        int next = Math.Max(capacity, Math.Max(1024, _capacity * 2));
        Array.Resize(ref _x, next);
        Array.Resize(ref _y, next);
        Array.Resize(ref _z, next);
        Array.Resize(ref _intensity, next);
        Array.Resize(ref _r, next);
        Array.Resize(ref _g, next);
        Array.Resize(ref _b, next);
        Array.Resize(ref _classification, next);
        if (_time is not null)
            Array.Resize(ref _time, next);
        _capacity = next;
    }

    public void EnableTimeChannel()
    {
        if (_hasTime) return;
        _time = new double[Math.Max(_capacity, 1024)];
        if (_capacity == 0)
            _capacity = _time.Length;
        else if (_time.Length < _capacity)
            Array.Resize(ref _time, _capacity);
        _hasTime = true;
    }

    public void EnableClassificationChannel(byte fill = AsprsClassification.Unclassified)
    {
        if (_hasClassification)
        {
            if (_classification.Length < _capacity)
                Array.Resize(ref _classification, _capacity);
            return;
        }
        int n = Math.Max(_capacity, Math.Max(_count, 1024));
        _classification = new byte[n];
        if (_capacity == 0) _capacity = n;
        else if (_classification.Length < _capacity)
            Array.Resize(ref _classification, _capacity);
        for (int i = 0; i < _count; i++)
            _classification[i] = fill;
        _hasClassification = true;
    }

    public void SetOrigin(double x, double y, double z)
    {
        OriginX = x;
        OriginY = y;
        OriginZ = z;
        HasOrigin = true;
    }

    public void AddWorldPoint(double wx, double wy, double wz, float intensity = 0f, byte r = 200, byte g = 200, byte b = 200, double? time = null, byte? classification = null)
    {
        if (!HasOrigin)
            SetOrigin(wx, wy, wz);

        float lx = (float)(wx - OriginX);
        float ly = (float)(wy - OriginY);
        float lz = (float)(wz - OriginZ);
        AddLocalPoint(lx, ly, lz, intensity, r, g, b, time, classification);
    }

    public void AddLocalPoint(float lx, float ly, float lz, float intensity = 0f, byte r = 200, byte g = 200, byte b = 200, double? time = null, byte? classification = null)
    {
        int i = _count;
        if (i >= _capacity)
            EnsureCapacity(i + 1);

        _x[i] = lx;
        _y[i] = ly;
        _z[i] = lz;
        _intensity[i] = intensity;
        _r[i] = r;
        _g[i] = g;
        _b[i] = b;
        if (time.HasValue)
        {
            EnableTimeChannel();
            _time![i] = time.Value;
        }
        else if (_hasTime)
        {
            _time![i] = 0;
        }

        if (classification.HasValue)
        {
            EnableClassificationChannel();
            _classification[i] = classification.Value;
        }
        else if (_hasClassification)
        {
            _classification[i] = AsprsClassification.Unclassified;
        }

        if (intensity != 0f) _hasIntensity = true;
        if (r != 200 || g != 200 || b != 200) _hasRgb = true;

        double wx = OriginX + lx;
        double wy = OriginY + ly;
        double wz = OriginZ + lz;
        _bounds = _bounds.Expand(wx, wy, wz);
        Volatile.Write(ref _count, i + 1);
    }

    public void SetClassification(int index, byte code)
    {
        EnableClassificationChannel();
        if ((uint)index >= (uint)_count) return;
        _classification[index] = code;
    }

    public void FillClassification(byte code)
    {
        EnableClassificationChannel();
        for (int i = 0; i < _count; i++)
            _classification[i] = code;
    }

    public void AddChunkLocal(
        ReadOnlySpan<float> xs, ReadOnlySpan<float> ys, ReadOnlySpan<float> zs,
        ReadOnlySpan<float> intensities, ReadOnlySpan<byte> rs, ReadOnlySpan<byte> gs, ReadOnlySpan<byte> bs)
    {
        int n = xs.Length;
        if (n == 0) return;
        int start = _count;
        EnsureCapacity(start + n);
        xs.CopyTo(_x.AsSpan(start, n));
        ys.CopyTo(_y.AsSpan(start, n));
        zs.CopyTo(_z.AsSpan(start, n));
        if (intensities.Length == n)
        {
            intensities.CopyTo(_intensity.AsSpan(start, n));
            _hasIntensity = true;
        }
        if (rs.Length == n && gs.Length == n && bs.Length == n)
        {
            rs.CopyTo(_r.AsSpan(start, n));
            gs.CopyTo(_g.AsSpan(start, n));
            bs.CopyTo(_b.AsSpan(start, n));
            _hasRgb = true;
        }

        for (int i = 0; i < n; i++)
        {
            double wx = OriginX + xs[i];
            double wy = OriginY + ys[i];
            double wz = OriginZ + zs[i];
            _bounds = _bounds.Expand(wx, wy, wz);
        }

        Volatile.Write(ref _count, start + n);
    }

    public void Trim()
    {
        int n = _count;
        if (n >= _capacity) return;
        Array.Resize(ref _x, n);
        Array.Resize(ref _y, n);
        Array.Resize(ref _z, n);
        Array.Resize(ref _intensity, n);
        Array.Resize(ref _r, n);
        Array.Resize(ref _g, n);
        Array.Resize(ref _b, n);
        Array.Resize(ref _classification, n);
        if (_time is not null)
            Array.Resize(ref _time, n);
        _capacity = n;
    }

    public void RecalculateBounds()
    {
        var b = PointCloudBounds.Empty;
        int n = _count;
        for (int i = 0; i < n; i++)
            b = b.Expand(OriginX + _x[i], OriginY + _y[i], OriginZ + _z[i]);
        _bounds = b.IsValid ? b : new PointCloudBounds(OriginX, OriginY, OriginZ, OriginX, OriginY, OriginZ);
    }

    public PointCloudBuffer CloneTransformed(Func<double, double, double, (double X, double Y, double Z)> transform)
    {
        var clone = new PointCloudBuffer
        {
            Name = Name + "_xf",
            SourcePath = SourcePath,
            ScannerKind = ScannerKind
        };
        int n = _count;
        clone.EnsureCapacity(n);
        for (int i = 0; i < n; i++)
        {
            double wx = OriginX + _x[i];
            double wy = OriginY + _y[i];
            double wz = OriginZ + _z[i];
            var (tx, ty, tz) = transform(wx, wy, wz);
            clone.AddWorldPoint(tx, ty, tz, _intensity[i], _r[i], _g[i], _b[i], _hasTime ? _time![i] : null,
                _hasClassification ? _classification[i] : null);
        }
        clone.Trim();
        return clone;
    }

    public static PointCloudBuffer CreateSynthetic(int count, double seed = 1, ScannerKind kind = ScannerKind.Mls)
    {
        var cloud = new PointCloudBuffer
        {
            Name = "synthetic",
            ScannerKind = kind
        };
        cloud.EnsureCapacity(count);
        var rng = new Random((int)(seed * 1000) ^ count);
        for (int i = 0; i < count; i++)
        {
            double t = i / (double)Math.Max(1, count - 1);
            double pathX = t * 120.0;
            double pathY = Math.Sin(t * Math.PI * 4) * 8.0;
            double pathZ = 1.6;
            double ang = rng.NextDouble() * Math.PI * 2;
            double rad = 0.5 + rng.NextDouble() * 12.0;
            double z = pathZ + (rng.NextDouble() - 0.3) * 4.0;
            double x = pathX + Math.Cos(ang) * rad;
            double y = pathY + Math.Sin(ang) * rad;
            float intensity = (float)(40 + rng.NextDouble() * 200);
            byte c = (byte)Math.Clamp(intensity, 0, 255);
            cloud.AddWorldPoint(x, y, z, intensity, c, (byte)(c * 0.8), (byte)(180 - c * 0.3), t * 60.0);
        }
        cloud.Trim();
        return cloud;
    }
}
