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
    private ushort[]? _station;
    private ushort[]? _epoch;
    private byte[]? _returnNumber;
    private float[]? _scanAngle;
    private float[]? _density;
    private int _count;
    private int _capacity;
    private PointCloudBounds _bounds = PointCloudBounds.Empty;
    private bool _hasRgb;
    private bool _hasIntensity;
    private bool _hasTime;
    private bool _hasClassification;
    private bool _hasStation;
    private bool _hasEpoch;
    private bool _hasReturnNumber;
    private bool _hasScanAngle;
    private bool _hasDensity;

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
    public bool HasStation => _hasStation;
    public bool HasEpoch => _hasEpoch;
    public bool HasReturnNumber => _hasReturnNumber;
    public bool HasScanAngle => _hasScanAngle;
    public bool HasDensity => _hasDensity;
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
    public ushort[]? Station => _station;
    public ushort[]? Epoch => _epoch;
    public byte[]? ReturnNumber => _returnNumber;
    public float[]? ScanAngle => _scanAngle;
    public float[]? Density => _density;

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
        if (_station is not null)
            Array.Resize(ref _station, next);
        if (_epoch is not null)
            Array.Resize(ref _epoch, next);
        if (_returnNumber is not null)
            Array.Resize(ref _returnNumber, next);
        if (_scanAngle is not null)
            Array.Resize(ref _scanAngle, next);
        if (_density is not null)
            Array.Resize(ref _density, next);
        _capacity = next;
    }

    public void EnableTimeChannel()
    {
        if (_hasTime)
        {
            if (_time!.Length < _capacity)
                Array.Resize(ref _time, Math.Max(_capacity, 1));
            return;
        }
        EnsureCapacity(Math.Max(_capacity, Math.Max(_count, 1)));
        _time = new double[Math.Max(_capacity, 1)];
        _hasTime = true;
    }

    public void EnableStationChannel()
    {
        if (_hasStation)
        {
            if (_station!.Length < _capacity)
                Array.Resize(ref _station, Math.Max(_capacity, 1));
            return;
        }
        EnsureCapacity(Math.Max(_capacity, Math.Max(_count, 1)));
        _station = new ushort[Math.Max(_capacity, 1)];
        _hasStation = true;
    }

    public void EnableEpochChannel()
    {
        if (_hasEpoch)
        {
            if (_epoch!.Length < _capacity)
                Array.Resize(ref _epoch, Math.Max(_capacity, 1));
            return;
        }
        EnsureCapacity(Math.Max(_capacity, Math.Max(_count, 1)));
        _epoch = new ushort[Math.Max(_capacity, 1)];
        _hasEpoch = true;
    }

    public void EnableReturnNumberChannel()
    {
        if (_hasReturnNumber)
        {
            if (_returnNumber!.Length < _capacity)
                Array.Resize(ref _returnNumber, Math.Max(_capacity, 1));
            return;
        }
        EnsureCapacity(Math.Max(_capacity, Math.Max(_count, 1)));
        _returnNumber = new byte[Math.Max(_capacity, 1)];
        _hasReturnNumber = true;
    }

    public void EnableScanAngleChannel()
    {
        if (_hasScanAngle)
        {
            if (_scanAngle!.Length < _capacity)
                Array.Resize(ref _scanAngle, Math.Max(_capacity, 1));
            return;
        }
        EnsureCapacity(Math.Max(_capacity, Math.Max(_count, 1)));
        _scanAngle = new float[Math.Max(_capacity, 1)];
        _hasScanAngle = true;
    }

    public void EnableClassificationChannel(byte fill = AsprsClassification.Unclassified)
    {
        if (_hasClassification)
        {
            if (_classification.Length < _capacity)
                Array.Resize(ref _classification, Math.Max(_capacity, 1));
            return;
        }
        EnsureCapacity(Math.Max(_capacity, Math.Max(_count, 1)));
        _classification = new byte[Math.Max(_capacity, 1)];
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

    public void MarkHasRgb() => _hasRgb = true;

    public void SetRgb(int index, byte r, byte g, byte b)
    {
        if ((uint)index >= (uint)_count) return;
        _r[index] = r;
        _g[index] = g;
        _b[index] = b;
        _hasRgb = true;
    }

    public void AddWorldPoint(
        double wx, double wy, double wz,
        float intensity = 0f,
        byte r = 200, byte g = 200, byte b = 200,
        double? time = null,
        byte? classification = null,
        ushort? station = null,
        ushort? epoch = null,
        byte? returnNumber = null,
        float? scanAngleDeg = null)
    {
        if (!HasOrigin)
            SetOrigin(wx, wy, wz);

        float lx = (float)(wx - OriginX);
        float ly = (float)(wy - OriginY);
        float lz = (float)(wz - OriginZ);
        AddLocalPoint(lx, ly, lz, intensity, r, g, b, time, classification, station, epoch, returnNumber, scanAngleDeg);
    }

    public void AddLocalPoint(
        float lx, float ly, float lz,
        float intensity = 0f,
        byte r = 200, byte g = 200, byte b = 200,
        double? time = null,
        byte? classification = null,
        ushort? station = null,
        ushort? epoch = null,
        byte? returnNumber = null,
        float? scanAngleDeg = null)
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

        if (station.HasValue)
        {
            EnableStationChannel();
            _station![i] = station.Value;
        }
        else if (_hasStation)
        {
            _station![i] = 0;
        }

        if (epoch.HasValue)
        {
            EnableEpochChannel();
            _epoch![i] = epoch.Value;
        }
        else if (_hasEpoch)
        {
            _epoch![i] = 0;
        }

        if (returnNumber.HasValue)
        {
            EnableReturnNumberChannel();
            _returnNumber![i] = returnNumber.Value;
        }
        else if (_hasReturnNumber)
        {
            _returnNumber![i] = 0;
        }

        if (scanAngleDeg.HasValue)
        {
            EnableScanAngleChannel();
            _scanAngle![i] = scanAngleDeg.Value;
        }
        else if (_hasScanAngle)
        {
            _scanAngle![i] = 0;
        }

        if (_hasDensity)
            _density![i] = 0;

        if (intensity != 0f) _hasIntensity = true;
        if (r != 200 || g != 200 || b != 200) _hasRgb = true;

        double wx = OriginX + lx;
        double wy = OriginY + ly;
        double wz = OriginZ + lz;
        _bounds = _bounds.Expand(wx, wy, wz);
        Volatile.Write(ref _count, i + 1);
        // gęstość wygasa przy każdej mutacji
        _hasDensity = false;
        _density = null;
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

    public void FillStationRange(int startInclusive, int endExclusive, ushort stationId)
    {
        EnableStationChannel();
        startInclusive = Math.Clamp(startInclusive, 0, _count);
        endExclusive = Math.Clamp(endExclusive, startInclusive, _count);
        for (int i = startInclusive; i < endExclusive; i++)
            _station![i] = stationId;
    }

    public void FillEpochRange(int startInclusive, int endExclusive, ushort epochId)
    {
        EnableEpochChannel();
        startInclusive = Math.Clamp(startInclusive, 0, _count);
        endExclusive = Math.Clamp(endExclusive, startInclusive, _count);
        for (int i = startInclusive; i < endExclusive; i++)
            _epoch![i] = epochId;
    }

    public void FillStation(ushort stationId) => FillStationRange(0, _count, stationId);
    public void FillEpoch(ushort epochId) => FillEpochRange(0, _count, epochId);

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
        _hasDensity = false;
        _density = null;
    }

    /// <summary>
    /// Szacunek lokalnej gęstości (punkty w komórce ~cellSize). Cache w SoA do trybu Density.
    /// </summary>
    public void EnsureDensity(float cellSize = 1.0f)
    {
        if (_hasDensity && _density is not null && _density.Length >= _count)
            return;
        int n = _count;
        if (n == 0)
        {
            _density = Array.Empty<float>();
            _hasDensity = true;
            return;
        }

        cellSize = Math.Max(0.05f, cellSize);
        var counts = new System.Collections.Generic.Dictionary<long, int>(Math.Min(n, 1 << 20));
        var keys = new long[n];
        for (int i = 0; i < n; i++)
        {
            int cx = (int)MathF.Floor(_x[i] / cellSize);
            int cy = (int)MathF.Floor(_y[i] / cellSize);
            int cz = (int)MathF.Floor(_z[i] / cellSize);
            long key = ((long)(cx & 0x1FFFFF)) | ((long)(cy & 0x1FFFFF) << 21) | ((long)(cz & 0x1FFFFF) << 42);
            keys[i] = key;
            counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
        }

        _density = new float[Math.Max(_capacity, n)];
        for (int i = 0; i < n; i++)
            _density[i] = counts[keys[i]];
        _hasDensity = true;
    }

    /// <summary>Keep points whose mask is true; compact all channels in place.</summary>
    public void KeepByMask(bool[] keep)
    {
        int n = _count;
        if (keep is null || keep.Length < n) return;
        int w = 0;
        for (int i = 0; i < n; i++)
        {
            if (!keep[i]) continue;
            if (w != i)
            {
                _x[w] = _x[i];
                _y[w] = _y[i];
                _z[w] = _z[i];
                _intensity[w] = _intensity[i];
                _r[w] = _r[i];
                _g[w] = _g[i];
                _b[w] = _b[i];
                _classification[w] = _classification[i];
                if (_time is not null) _time[w] = _time[i];
                if (_station is not null) _station[w] = _station[i];
                if (_epoch is not null) _epoch[w] = _epoch[i];
                if (_returnNumber is not null) _returnNumber[w] = _returnNumber[i];
                if (_scanAngle is not null) _scanAngle[w] = _scanAngle[i];
                if (_density is not null) _density[w] = _density[i];
            }
            w++;
        }
        Volatile.Write(ref _count, w);
        _hasDensity = false;
        _density = null;
    }

    /// <summary>Overwrite this buffer with a copy of <paramref name="src"/> (deskew restore).</summary>
    public void ReplaceContentsFrom(PointCloudBuffer src)
    {
        Name = src.Name;
        SourcePath = src.SourcePath;
        ScannerKind = src.ScannerKind;
        if (src.HasOrigin)
            SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        int n = src.Count;
        EnsureCapacity(Math.Max(n, 1));
        Array.Copy(src.X, _x, n);
        Array.Copy(src.Y, _y, n);
        Array.Copy(src.Z, _z, n);
        Array.Copy(src.Intensity, _intensity, n);
        Array.Copy(src.R, _r, n);
        Array.Copy(src.G, _g, n);
        Array.Copy(src.B, _b, n);
        Array.Copy(src.Classification, _classification, n);
        if (src.HasTime && src.Time is not null)
        {
            EnableTimeChannel();
            Array.Copy(src.Time, _time!, n);
        }
        if (src.HasClassification)
            EnableClassificationChannel();
        if (src.HasStation && src.Station is not null)
        {
            EnableStationChannel();
            Array.Copy(src.Station, _station!, n);
        }
        if (src.HasEpoch && src.Epoch is not null)
        {
            EnableEpochChannel();
            Array.Copy(src.Epoch, _epoch!, n);
        }
        if (src.HasReturnNumber && src.ReturnNumber is not null)
        {
            EnableReturnNumberChannel();
            Array.Copy(src.ReturnNumber, _returnNumber!, n);
        }
        if (src.HasScanAngle && src.ScanAngle is not null)
        {
            EnableScanAngleChannel();
            Array.Copy(src.ScanAngle, _scanAngle!, n);
        }
        _hasRgb = src.HasRgb;
        _hasIntensity = src.HasIntensity;
        Volatile.Write(ref _count, n);
        _hasDensity = false;
        _density = null;
        RecalculateBounds();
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
        if (_station is not null)
            Array.Resize(ref _station, n);
        if (_epoch is not null)
            Array.Resize(ref _epoch, n);
        if (_returnNumber is not null)
            Array.Resize(ref _returnNumber, n);
        if (_scanAngle is not null)
            Array.Resize(ref _scanAngle, n);
        if (_density is not null)
            Array.Resize(ref _density, n);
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

    /// <summary>
    /// Percentile AABB for camera Fit when raw <see cref="Bounds"/> are ruined by outliers
    /// (e.g. continuousScanning imu*.csv imported as XYZ — timestamp as X).
    /// </summary>
    public PointCloudBounds ComputeRobustBounds(double lowPercentile = 0.02, double highPercentile = 0.98, int maxSamples = 250_000)
    {
        int n = _count;
        if (n <= 0)
            return Bounds.IsValid ? Bounds : new PointCloudBounds(OriginX, OriginY, OriginZ, OriginX, OriginY, OriginZ);

        lowPercentile = Math.Clamp(lowPercentile, 0, 0.49);
        highPercentile = Math.Clamp(highPercentile, 0.51, 1);
        int sampleCount = Math.Min(n, Math.Max(64, maxSamples));
        int step = Math.Max(1, n / sampleCount);
        int kept = (n + step - 1) / step;
        var xs = new float[kept];
        var ys = new float[kept];
        var zs = new float[kept];
        int w = 0;
        for (int i = 0; i < n && w < kept; i += step, w++)
        {
            xs[w] = _x[i];
            ys[w] = _y[i];
            zs[w] = _z[i];
        }
        if (w == 0)
            return Bounds;

        Array.Sort(xs, 0, w);
        Array.Sort(ys, 0, w);
        Array.Sort(zs, 0, w);
        int i0 = Math.Clamp((int)(lowPercentile * (w - 1)), 0, w - 1);
        int i1 = Math.Clamp((int)(highPercentile * (w - 1)), i0, w - 1);
        return new PointCloudBounds(
            OriginX + xs[i0], OriginY + ys[i0], OriginZ + zs[i0],
            OriginX + xs[i1], OriginY + ys[i1], OriginZ + zs[i1]);
    }

    /// <summary>Bounds used for camera Fit — robust percentiles when raw diagonal is absurd.</summary>
    public PointCloudBounds BoundsForFit()
    {
        var b = Bounds;
        if (!b.IsValid || !b.IsAbsurdSurveySpan)
            return b;
        var robust = ComputeRobustBounds();
        return robust.IsValid && !robust.IsAbsurdSurveySpan ? robust : b;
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
            clone.AddWorldPoint(
                tx, ty, tz,
                _intensity[i], _r[i], _g[i], _b[i],
                _hasTime ? _time![i] : null,
                _hasClassification ? _classification[i] : null,
                _hasStation ? _station![i] : null,
                _hasEpoch ? _epoch![i] : null,
                _hasReturnNumber ? _returnNumber![i] : null,
                _hasScanAngle ? _scanAngle![i] : null);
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
        cloud.EnableStationChannel();
        cloud.EnableEpochChannel();
        cloud.EnableReturnNumberChannel();
        cloud.EnableScanAngleChannel();
        cloud.EnableClassificationChannel();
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
            ushort station = (ushort)Math.Clamp((int)(t * 6), 0, 5);
            ushort epoch = (ushort)(i % 3);
            byte ret = (byte)(1 + rng.Next(0, 3));
            float scan = (float)((rng.NextDouble() - 0.5) * 60.0);
            byte cls = ret == 1
                ? AsprsClassification.Ground
                : (z > 3 ? AsprsClassification.Building : AsprsClassification.LowVegetation);
            cloud.AddWorldPoint(
                x, y, z, intensity, c, (byte)(c * 0.8), (byte)(180 - c * 0.3),
                t * 60.0, cls, station, epoch, ret, scan);
        }
        cloud.Trim();
        return cloud;
    }
}
