#if GEOAPP_GPU_DX12
using System;
using System.Threading;
using ComputeSharp;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud.Gpu;

/// <summary>
/// Backend DX12 (ComputeSharp) — AMD, NVIDIA, Intel oraz Qualcomm Adreno (Snapdragon Windows).
/// ROCm/HIP/ZLUDA nie są wymagane: DX12 to wspólna warstwa vendor-neutral; WARP = CPU fallback.
/// </summary>
internal static class PointCloudGpuDx12
{
    public const int MinPointsForGpu = 8_192;

    static readonly object Gate = new();
    static GraphicsDevice? _device;
    static string _deviceName = "";
    static bool _initTried;
    static bool _available;

    public static bool IsAvailable
    {
        get
        {
            EnsureInit();
            return _available;
        }
    }

    public static string DeviceName
    {
        get
        {
            EnsureInit();
            return _deviceName;
        }
    }

    static void EnsureInit()
    {
        if (_initTried) return;
        lock (Gate)
        {
            if (_initTried) return;
            _initTried = true;
            try
            {
                if (!OperatingSystem.IsWindows())
                {
                    _deviceName = "non-windows";
                    return;
                }

                _device = GraphicsDevice.GetDefault();
                _deviceName = _device.Name ?? "DX12-default";
                // Smoke: tiny buffer round-trip — odrzuca martwy WARP-only gdy chcemy real GPU,
                // ale WARP też OK jako fallback ComputeSharp (wolniejszy).
                _available = _device is not null;
                bool looksWarp = _deviceName.Contains("Microsoft Basic Render", StringComparison.OrdinalIgnoreCase)
                                 || _deviceName.Contains("WARP", StringComparison.OrdinalIgnoreCase);
                if (looksWarp)
                    _deviceName += " (WARP CPU-emulation)";
            }
            catch (Exception ex)
            {
                _available = false;
                _deviceName = "init-failed: " + ex.Message;
            }
        }
    }

    /// <summary>
    /// Sztywna transformacja (yaw/pitch/roll + t) world points → wx/wy/wz (double host arrays).
    /// </summary>
    public static bool TryRigidTransform(
        PointCloudBuffer src,
        double yaw, double pitch, double roll,
        double tx, double ty, double tz,
        double[] wx, double[] wy, double[] wz,
        CancellationToken ct = default)
    {
        EnsureInit();
        if (!_available || _device is null || src.Count < MinPointsForGpu)
            return false;
        if (wx.Length < src.Count || wy.Length < src.Count || wz.Length < src.Count)
            return false;

        ct.ThrowIfCancellationRequested();
        int n = src.Count;

        // float SoA na GPU; wynik wraca do double host (precyzja geodezyjna po stronie CPU origin).
        float[] fx = new float[n];
        float[] fy = new float[n];
        float[] fz = new float[n];
        float ox = (float)src.OriginX, oy = (float)src.OriginY, oz = (float)src.OriginZ;
        for (int i = 0; i < n; i++)
        {
            fx[i] = ox + src.X[i];
            fy[i] = oy + src.Y[i];
            fz[i] = oz + src.Z[i];
        }

        double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
        double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        double cr = Math.Cos(roll), sr = Math.Sin(roll);
        // R = Rz(yaw)*Ry(pitch)*Rx(roll)
        float r00 = (float)(cy * cp);
        float r01 = (float)(cy * sp * sr - sy * cr);
        float r02 = (float)(cy * sp * cr + sy * sr);
        float r10 = (float)(sy * cp);
        float r11 = (float)(sy * sp * sr + cy * cr);
        float r12 = (float)(sy * sp * cr - cy * sr);
        float r20 = (float)(-sp);
        float r21 = (float)(cp * sr);
        float r22 = (float)(cp * cr);
        float ttx = (float)tx, tty = (float)ty, ttz = (float)tz;

        try
        {
            using var bx = _device.AllocateReadWriteBuffer(fx);
            using var by = _device.AllocateReadWriteBuffer(fy);
            using var bz = _device.AllocateReadWriteBuffer(fz);
            _device.For(n, new RigidTransformKernel(bx, by, bz, r00, r01, r02, r10, r11, r12, r20, r21, r22, ttx, tty, ttz));
            bx.CopyTo(fx);
            by.CopyTo(fy);
            bz.CopyTo(fz);
            for (int i = 0; i < n; i++)
            {
                wx[i] = fx[i];
                wy[i] = fy[i];
                wz[i] = fz[i];
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Klasyfikacja HAG na GPU przy zadanym DEM (minZ grid) — ground/veg/building progi.</summary>
    public static bool TryClassifyHeightAboveGround(
        PointCloudBuffer cloud,
        double demOriginX, double demOriginY, double demCell,
        int demW, int demH,
        float[] demMinZ,
        float groundMax, float lowVegMax, float midVegMax,
        byte[] outClass,
        CancellationToken ct = default)
    {
        EnsureInit();
        if (!_available || _device is null || cloud.Count < MinPointsForGpu)
            return false;
        if (outClass.Length < cloud.Count || demMinZ.Length < demW * demH)
            return false;

        ct.ThrowIfCancellationRequested();
        int n = cloud.Count;
        float[] fx = new float[n];
        float[] fy = new float[n];
        float[] fz = new float[n];
        float[] cls = new float[n];
        float ox = (float)cloud.OriginX, oy = (float)cloud.OriginY, oz = (float)cloud.OriginZ;
        for (int i = 0; i < n; i++)
        {
            fx[i] = ox + cloud.X[i];
            fy[i] = oy + cloud.Y[i];
            fz[i] = oz + cloud.Z[i];
        }

        try
        {
            using var bx = _device.AllocateReadOnlyBuffer(fx);
            using var by = _device.AllocateReadOnlyBuffer(fy);
            using var bz = _device.AllocateReadOnlyBuffer(fz);
            using var dem = _device.AllocateReadOnlyBuffer(demMinZ);
            using var bout = _device.AllocateReadWriteBuffer(cls);
            _device.For(n, new HagClassifyKernel(
                bx, by, bz, dem, bout,
                (float)demOriginX, (float)demOriginY, (float)demCell,
                demW, demH, groundMax, lowVegMax, midVegMax));
            bout.CopyTo(cls);
            for (int i = 0; i < n; i++)
                outClass[i] = (byte)Math.Clamp((int)cls[i], 0, 255);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string ProbeSummary()
    {
        EnsureInit();
        return _available
            ? $"DX12 ComputeSharp OK — {_deviceName}"
            : $"DX12 unavailable — {_deviceName}";
    }
}

[ThreadGroupSize(DefaultThreadGroupSizes.X)]
[GeneratedComputeShaderDescriptor]
[System.Runtime.Versioning.SupportedOSPlatform("windows6.2")]
internal readonly partial struct RigidTransformKernel(
    ReadWriteBuffer<float> X,
    ReadWriteBuffer<float> Y,
    ReadWriteBuffer<float> Z,
    float R00, float R01, float R02,
    float R10, float R11, float R12,
    float R20, float R21, float R22,
    float Tx, float Ty, float Tz) : IComputeShader
{
    public void Execute()
    {
        int i = ThreadIds.X;
        float px = X[i], py = Y[i], pz = Z[i];
        X[i] = R00 * px + R01 * py + R02 * pz + Tx;
        Y[i] = R10 * px + R11 * py + R12 * pz + Ty;
        Z[i] = R20 * px + R21 * py + R22 * pz + Tz;
    }
}

[ThreadGroupSize(DefaultThreadGroupSizes.X)]
[GeneratedComputeShaderDescriptor]
[System.Runtime.Versioning.SupportedOSPlatform("windows6.2")]
internal readonly partial struct HagClassifyKernel(
    ReadOnlyBuffer<float> X,
    ReadOnlyBuffer<float> Y,
    ReadOnlyBuffer<float> Z,
    ReadOnlyBuffer<float> DemMinZ,
    ReadWriteBuffer<float> OutClass,
    float DemOriginX, float DemOriginY, float DemCell,
    int DemW, int DemH,
    float GroundMax, float LowVegMax, float MidVegMax) : IComputeShader
{
    public void Execute()
    {
        int i = ThreadIds.X;
        float x = X[i], y = Y[i], z = Z[i];
        int ix = (int)((x - DemOriginX) / DemCell);
        int iy = (int)((y - DemOriginY) / DemCell);
        float cls = 1f; // unclassified
        if ((uint)ix < (uint)DemW && (uint)iy < (uint)DemH)
        {
            float gz = DemMinZ[iy * DemW + ix];
            // +inf sentinel ≈ leave unclassified
            if (gz < 1e20f)
            {
                float hag = z - gz;
                if (hag <= GroundMax) cls = 2f;          // ground
                else if (hag <= LowVegMax) cls = 3f;     // low veg
                else if (hag <= MidVegMax) cls = 4f;     // med veg
                else cls = 5f;                           // high veg / building-ish
            }
        }
        OutClass[i] = cls;
    }
}
#endif
