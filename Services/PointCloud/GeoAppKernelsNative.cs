using System;
using System.Runtime.InteropServices;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// P/Invoke bridge to <c>geoapp_kernels</c> (Rust cdylib): voxel / NN / normals / eigen / OrbLite.
/// Lives outside <c>Services/PointCloud/Gpu</c> so Linux RID builds (which strip Gpu) still link it.
/// Enable with env <c>GEOAPP_NATIVE_KERNELS=1</c> (or <c>true</c>/<c>yes</c>).
/// </summary>
public static class GeoAppKernelsNative
{
    public const string EnvFlag = "GEOAPP_NATIVE_KERNELS";
    private const string Lib = "geoapp_kernels";

    private static readonly object Gate = new();
    private static bool _probed;
    private static bool _available;

    /// <summary>True when flag is on and native library loads (ABI probe OK).</summary>
    public static bool IsEnabled
    {
        get
        {
            if (!FlagRequested()) return false;
            EnsureProbed();
            return _available;
        }
    }

    public static bool FlagRequested()
    {
        var v = Environment.GetEnvironmentVariable(EnvFlag);
        if (string.IsNullOrWhiteSpace(v)) return false;
        v = v.Trim();
        return v == "1"
               || v.Equals("true", StringComparison.OrdinalIgnoreCase)
               || v.Equals("yes", StringComparison.OrdinalIgnoreCase)
               || v.Equals("on", StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureProbed()
    {
        if (_probed) return;
        lock (Gate)
        {
            if (_probed) return;
            try
            {
                _available = geoapp_kernels_abi_version() >= 1;
            }
            catch (Exception)
            {
                _available = false;
            }
            _probed = true;
        }
    }

    /// <summary>Force re-probe (tests).</summary>
    public static void ResetProbeForTests()
    {
        lock (Gate)
        {
            _probed = false;
            _available = false;
        }
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int geoapp_kernels_abi_version();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int geoapp_voxel_downsample(
        float* x, float* y, float* z, int count, double voxel, int maxPoints,
        int* outIndices, int outCap);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int geoapp_estimate_normals(
        float* x, float* y, float* z, double ox, double oy, double oz, int count, double cell,
        double* outNx, double* outNy, double* outNz);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int geoapp_find_nearest_batch(
        float* cloudX, float* cloudY, float* cloudZ, double ox, double oy, double oz, int cloudCount, double cell,
        double* qx, double* qy, double* qz, int queryCount,
        int* outIdx, double* outDist2);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int geoapp_eigen_features(
        float* x, float* y, float* z, double ox, double oy, double oz, int count,
        double minX, double minY, double maxX, double maxY, double neighborCell,
        float* outPlanarity, float* outLinearity, float* outScattering);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int geoapp_harris_detect(
        byte* px, int w, int h, int maxFeatures,
        float* outX, float* outY, float* outScore);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int geoapp_brief_compute(
        byte* px, int w, int h, float* kx, float* ky, int n, ulong* outDesc);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern unsafe int geoapp_hamming_match(
        ulong* aDesc, int aN, ulong* bDesc, int bN, int words, int maxDist, double ratio,
        int* outI, int* outJ, int* outDist, int outCap);

    public static unsafe bool TryVoxelDownsampleIndices(
        float[] x, float[] y, float[] z, int count, double voxel, int maxPoints, int[] outIndices, out int written)
    {
        written = 0;
        if (!IsEnabled || count <= 0 || outIndices.Length == 0) return false;
        try
        {
            fixed (float* px = x)
            fixed (float* py = y)
            fixed (float* pz = z)
            fixed (int* oi = outIndices)
            {
                written = geoapp_voxel_downsample(px, py, pz, count, voxel, maxPoints, oi, outIndices.Length);
            }
            return written >= 0;
        }
        catch
        {
            return false;
        }
    }

    public static unsafe bool TryEstimateNormals(
        float[] x, float[] y, float[] z, double ox, double oy, double oz, int count, double cell,
        double[] outNx, double[] outNy, double[] outNz)
    {
        if (!IsEnabled || count <= 0) return false;
        try
        {
            fixed (float* px = x)
            fixed (float* py = y)
            fixed (float* pz = z)
            fixed (double* nx = outNx)
            fixed (double* ny = outNy)
            fixed (double* nz = outNz)
            {
                return geoapp_estimate_normals(px, py, pz, ox, oy, oz, count, cell, nx, ny, nz) == count;
            }
        }
        catch
        {
            return false;
        }
    }

    public static unsafe bool TryFindNearestBatch(
        float[] cloudX, float[] cloudY, float[] cloudZ, double ox, double oy, double oz, int cloudCount, double cell,
        double[] qx, double[] qy, double[] qz, int queryCount,
        int[] outIdx, double[] outDist2)
    {
        if (!IsEnabled || cloudCount <= 0 || queryCount <= 0) return false;
        try
        {
            fixed (float* cx = cloudX)
            fixed (float* cy = cloudY)
            fixed (float* cz = cloudZ)
            fixed (double* qx0 = qx)
            fixed (double* qy0 = qy)
            fixed (double* qz0 = qz)
            fixed (int* oi = outIdx)
            fixed (double* od = outDist2)
            {
                return geoapp_find_nearest_batch(
                    cx, cy, cz, ox, oy, oz, cloudCount, cell,
                    qx0, qy0, qz0, queryCount, oi, od) == queryCount;
            }
        }
        catch
        {
            return false;
        }
    }

    public static unsafe bool TryEigenFeatures(
        float[] x, float[] y, float[] z, double ox, double oy, double oz, int count,
        double minX, double minY, double maxX, double maxY, double neighborCell,
        float[] outPlanarity, float[] outLinearity, float[] outScattering)
    {
        if (!IsEnabled || count <= 0) return false;
        try
        {
            fixed (float* px = x)
            fixed (float* py = y)
            fixed (float* pz = z)
            fixed (float* op = outPlanarity)
            fixed (float* ol = outLinearity)
            fixed (float* os = outScattering)
            {
                return geoapp_eigen_features(
                    px, py, pz, ox, oy, oz, count,
                    minX, minY, maxX, maxY, neighborCell,
                    op, ol, os) == count;
            }
        }
        catch
        {
            return false;
        }
    }

    public static unsafe bool TryHarrisDetect(
        byte[] px, int w, int h, int maxFeatures,
        float[] outX, float[] outY, float[] outScore, out int count)
    {
        count = 0;
        if (!IsEnabled || px.Length < w * h || maxFeatures <= 0) return false;
        try
        {
            fixed (byte* p = px)
            fixed (float* ox = outX)
            fixed (float* oy = outY)
            fixed (float* os = outScore)
            {
                count = geoapp_harris_detect(p, w, h, maxFeatures, ox, oy, os);
            }
            return count >= 0;
        }
        catch
        {
            return false;
        }
    }

    public static unsafe bool TryBriefCompute(
        byte[] px, int w, int h, float[] kx, float[] ky, int n, ulong[] outDesc)
    {
        if (!IsEnabled || n <= 0 || outDesc.Length < n * 4) return false;
        try
        {
            fixed (byte* p = px)
            fixed (float* fx = kx)
            fixed (float* fy = ky)
            fixed (ulong* od = outDesc)
            {
                return geoapp_brief_compute(p, w, h, fx, fy, n, od) == n;
            }
        }
        catch
        {
            return false;
        }
    }

    public static unsafe bool TryHammingMatch(
        ulong[] aDesc, int aN, ulong[] bDesc, int bN, int words, int maxDist, double ratio,
        int[] outI, int[] outJ, int[] outDist, out int matchCount)
    {
        matchCount = 0;
        if (!IsEnabled || aN <= 0 || bN <= 0) return false;
        try
        {
            fixed (ulong* a = aDesc)
            fixed (ulong* b = bDesc)
            fixed (int* oi = outI)
            fixed (int* oj = outJ)
            fixed (int* od = outDist)
            {
                matchCount = geoapp_hamming_match(
                    a, aN, b, bN, words, maxDist, ratio, oi, oj, od, outI.Length);
            }
            return matchCount >= 0;
        }
        catch
        {
            return false;
        }
    }
}
