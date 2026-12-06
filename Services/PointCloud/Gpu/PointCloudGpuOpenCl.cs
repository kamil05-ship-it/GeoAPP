#if GEOAPP_GPU_DX12
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud.Gpu;

/// <summary>
/// Native OpenCL via OpenCL.dll — AMD APP (RX 6700 XT), Qualcomm Adreno (Snapdragon Windows),
/// Intel/NVIDIA gdy OpenCL dostępne. Bez CUDA/HIP/ZLUDA.
/// </summary>
internal static unsafe class PointCloudGpuOpenCl
{
    public const int MinPointsForGpu = 8_192;

    const uint CL_DEVICE_TYPE_GPU = 1 << 2;
    const uint CL_MEM_READ_WRITE = 1 << 0;
    const uint CL_MEM_COPY_HOST_PTR = 1 << 5;
    const uint CL_DEVICE_NAME = 0x102B;
    const uint CL_TRUE = 1;

    const string KernelSource = @"
__kernel void rigid_xform(
    __global float* X, __global float* Y, __global float* Z,
    const float r00, const float r01, const float r02,
    const float r10, const float r11, const float r12,
    const float r20, const float r21, const float r22,
    const float tx, const float ty, const float tz)
{
    int i = get_global_id(0);
    float px = X[i], py = Y[i], pz = Z[i];
    X[i] = r00*px + r01*py + r02*pz + tx;
    Y[i] = r10*px + r11*py + r12*pz + ty;
    Z[i] = r20*px + r21*py + r22*pz + tz;
}
";

    static readonly object Gate = new();
    static nint _device, _context, _queue, _program, _kernel;
    static bool _initTried, _available;
    static string _deviceName = "";

    public static bool IsAvailable { get { EnsureInit(); return _available; } }
    public static string DeviceName { get { EnsureInit(); return _deviceName; } }

    static void EnsureInit()
    {
        if (_initTried) return;
        lock (Gate)
        {
            if (_initTried) return;
            _initTried = true;
            try
            {
                if (!OperatingSystem.IsWindows()) { _deviceName = "non-windows"; return; }

                int err;
                uint nPlat = 0;
                err = clGetPlatformIDs(0, null, &nPlat);
                if (err != 0 || nPlat == 0) { _deviceName = "no platforms"; return; }

                var plats = new nint[nPlat];
                fixed (nint* pp = plats)
                    err = clGetPlatformIDs(nPlat, pp, null);
                if (err != 0) { _deviceName = "plat-fail"; return; }

                nint best = 0;
                string bestName = "";
                int bestScore = int.MinValue;
                foreach (var plat in plats)
                {
                    uint nDev = 0;
                    if (clGetDeviceIDs(plat, CL_DEVICE_TYPE_GPU, 0, null, &nDev) != 0 || nDev == 0)
                        continue;
                    var devs = new nint[nDev];
                    fixed (nint* pd = devs)
                        clGetDeviceIDs(plat, CL_DEVICE_TYPE_GPU, nDev, pd, null);
                    foreach (var d in devs)
                    {
                        string name = GetDeviceName(d);
                        int score = ScoreGpuDevice(name);
                        if (best == 0 || score > bestScore)
                        {
                            best = d;
                            bestName = name;
                            bestScore = score;
                        }
                    }
                }

                if (best == 0) { _deviceName = "no GPU"; return; }
                _device = best;
                _deviceName = bestName;

                nint deviceLocal = _device;
                _context = clCreateContext(null, 1, &deviceLocal, null, null, &err);
                if (err != 0 || _context == 0) { _deviceName += " ctx=" + err; return; }
                _queue = clCreateCommandQueue(_context, _device, 0, &err);
                if (err != 0) { _deviceName += " q=" + err; return; }

                byte[] src = Encoding.UTF8.GetBytes(KernelSource);
                nuint srcLen = (nuint)src.Length;
                fixed (byte* srcPtr = src)
                {
                    byte* sp = srcPtr;
                    byte** spp = &sp;
                    nuint lenLocal = srcLen;
                    _program = clCreateProgramWithSource(_context, 1, spp, &lenLocal, &err);
                }
                if (err != 0) { _deviceName += " prog=" + err; return; }
                nint buildDev = _device;
                err = clBuildProgram(_program, 1, &buildDev, null, null, null);
                if (err != 0) { _deviceName += " build=" + err; return; }

                byte[] kname = Encoding.ASCII.GetBytes("rigid_xform\0");
                fixed (byte* kn = kname)
                    _kernel = clCreateKernel(_program, kn, &err);
                if (err != 0 || _kernel == 0) { _deviceName += " kern=" + err; return; }

                _available = true;
            }
            catch (Exception ex)
            {
                _available = false;
                _deviceName = "opencl-fail: " + ex.Message;
            }
        }
    }

    /// <summary>
    /// Preferuj Adreno/Qualcomm na Snapdragon, potem dyskretne AMD/NVIDIA, Intel iGPU; unikaj WARP.
    /// </summary>
    static int ScoreGpuDevice(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return 0;
        int score = 10;
        if (name.Contains("Adreno", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Qualcomm", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Snapdragon", StringComparison.OrdinalIgnoreCase)
            || name.Contains("QCOM", StringComparison.OrdinalIgnoreCase))
            score += 100;
        if (name.Contains("Radeon", StringComparison.OrdinalIgnoreCase)
            || name.Contains("AMD", StringComparison.OrdinalIgnoreCase)
            || name.Contains("gfx", StringComparison.OrdinalIgnoreCase))
            score += 50;
        if (name.Contains("6700", StringComparison.OrdinalIgnoreCase))
            score += 25;
        if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)
            || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase)
            || name.Contains("RTX", StringComparison.OrdinalIgnoreCase))
            score += 45;
        if (name.Contains("Intel", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Arc", StringComparison.OrdinalIgnoreCase)
            || name.Contains("UHD", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Iris", StringComparison.OrdinalIgnoreCase))
            score += 30;
        if (name.Contains("WARP", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Microsoft Basic Render", StringComparison.OrdinalIgnoreCase)
            || name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
            score -= 80;
        return score;
    }

    static string GetDeviceName(nint device)
    {
        nuint size = 0;
        clGetDeviceInfo(device, CL_DEVICE_NAME, 0, null, &size);
        if (size == 0) return "";
        byte[] buf = new byte[size];
        fixed (byte* p = buf)
            clGetDeviceInfo(device, CL_DEVICE_NAME, size, p, null);
        int len = buf.Length;
        while (len > 0 && buf[len - 1] == 0) len--;
        return Encoding.UTF8.GetString(buf, 0, len);
    }

    public static bool TryRigidTransform(
        PointCloudBuffer src,
        double yaw, double pitch, double roll,
        double tx, double ty, double tz,
        double[] wx, double[] wy, double[] wz,
        CancellationToken ct = default)
    {
        EnsureInit();
        if (!_available || src.Count < MinPointsForGpu) return false;
        ct.ThrowIfCancellationRequested();

        int n = src.Count;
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
        float r00 = (float)(cy * cp), r01 = (float)(cy * sp * sr - sy * cr), r02 = (float)(cy * sp * cr + sy * sr);
        float r10 = (float)(sy * cp), r11 = (float)(sy * sp * sr + cy * cr), r12 = (float)(sy * sp * cr - cy * sr);
        float r20 = (float)(-sp), r21 = (float)(cp * sr), r22 = (float)(cp * cr);
        float ttx = (float)tx, tty = (float)ty, ttz = (float)tz;

        try
        {
            lock (Gate)
            {
                int err;
                nuint bytes = (nuint)(n * sizeof(float));
                nint bx, by, bz;
                fixed (float* px = fx)
                fixed (float* py = fy)
                fixed (float* pz = fz)
                {
                    bx = clCreateBuffer(_context, CL_MEM_READ_WRITE | CL_MEM_COPY_HOST_PTR, bytes, px, &err);
                    if (err != 0) return false;
                    by = clCreateBuffer(_context, CL_MEM_READ_WRITE | CL_MEM_COPY_HOST_PTR, bytes, py, &err);
                    if (err != 0) { clReleaseMemObject(bx); return false; }
                    bz = clCreateBuffer(_context, CL_MEM_READ_WRITE | CL_MEM_COPY_HOST_PTR, bytes, pz, &err);
                    if (err != 0) { clReleaseMemObject(bx); clReleaseMemObject(by); return false; }
                }

                try
                {
                    SetBuf(0, bx); SetBuf(1, by); SetBuf(2, bz);
                    SetF(3, r00); SetF(4, r01); SetF(5, r02);
                    SetF(6, r10); SetF(7, r11); SetF(8, r12);
                    SetF(9, r20); SetF(10, r21); SetF(11, r22);
                    SetF(12, ttx); SetF(13, tty); SetF(14, ttz);

                    nuint global = (nuint)n;
                    err = clEnqueueNDRangeKernel(_queue, _kernel, 1, null, &global, null, 0, null, null);
                    if (err != 0) return false;
                    clFinish(_queue);

                    fixed (float* px = fx)
                    fixed (float* py = fy)
                    fixed (float* pz = fz)
                    {
                        clEnqueueReadBuffer(_queue, bx, CL_TRUE, 0, bytes, px, 0, null, null);
                        clEnqueueReadBuffer(_queue, by, CL_TRUE, 0, bytes, py, 0, null, null);
                        clEnqueueReadBuffer(_queue, bz, CL_TRUE, 0, bytes, pz, 0, null, null);
                    }
                }
                finally
                {
                    clReleaseMemObject(bx);
                    clReleaseMemObject(by);
                    clReleaseMemObject(bz);
                }
            }

            for (int i = 0; i < n; i++)
            {
                wx[i] = fx[i];
                wy[i] = fy[i];
                wz[i] = fz[i];
            }
            return true;
        }
        catch { return false; }
    }

    static void SetBuf(uint i, nint buf)
    {
        nint v = buf;
        clSetKernelArg(_kernel, i, (nuint)sizeof(nint), &v);
    }

    static void SetF(uint i, float f)
    {
        float v = f;
        clSetKernelArg(_kernel, i, (nuint)sizeof(float), &v);
    }

    public static string ProbeSummary()
    {
        EnsureInit();
        return _available ? $"OpenCL OK — {_deviceName}" : $"OpenCL unavailable — {_deviceName}";
    }

    // ── OpenCL.dll P/Invoke ──────────────────────────────────────────────
    [DllImport("OpenCL", EntryPoint = "clGetPlatformIDs")]
    static extern int clGetPlatformIDs(uint num, nint* platforms, uint* numPlatforms);

    [DllImport("OpenCL", EntryPoint = "clGetDeviceIDs")]
    static extern int clGetDeviceIDs(nint platform, uint type, uint num, nint* devices, uint* numDevices);

    [DllImport("OpenCL", EntryPoint = "clGetDeviceInfo")]
    static extern int clGetDeviceInfo(nint device, uint param, nuint size, void* value, nuint* sizeRet);

    [DllImport("OpenCL", EntryPoint = "clCreateContext")]
    static extern nint clCreateContext(nint* props, uint numDevices, nint* devices, void* pfn, void* user, int* err);

    [DllImport("OpenCL", EntryPoint = "clCreateCommandQueue")]
    static extern nint clCreateCommandQueue(nint context, nint device, ulong props, int* err);

    [DllImport("OpenCL", EntryPoint = "clCreateProgramWithSource")]
    static extern nint clCreateProgramWithSource(nint context, uint count, byte** strings, nuint* lengths, int* err);

    [DllImport("OpenCL", EntryPoint = "clBuildProgram")]
    static extern int clBuildProgram(nint program, uint numDevices, nint* devices, byte* options, void* pfn, void* user);

    [DllImport("OpenCL", EntryPoint = "clCreateKernel")]
    static extern nint clCreateKernel(nint program, byte* name, int* err);

    [DllImport("OpenCL", EntryPoint = "clCreateBuffer")]
    static extern nint clCreateBuffer(nint context, ulong flags, nuint size, void* host, int* err);

    [DllImport("OpenCL", EntryPoint = "clSetKernelArg")]
    static extern int clSetKernelArg(nint kernel, uint index, nuint size, void* value);

    [DllImport("OpenCL", EntryPoint = "clEnqueueNDRangeKernel")]
    static extern int clEnqueueNDRangeKernel(nint queue, nint kernel, uint workDim, nuint* offset, nuint* global, nuint* local, uint numWait, nint* wait, nint* evt);

    [DllImport("OpenCL", EntryPoint = "clEnqueueReadBuffer")]
    static extern int clEnqueueReadBuffer(nint queue, nint buffer, uint blocking, nuint offset, nuint size, void* ptr, uint numWait, nint* wait, nint* evt);

    [DllImport("OpenCL", EntryPoint = "clFinish")]
    static extern int clFinish(nint queue);

    [DllImport("OpenCL", EntryPoint = "clReleaseMemObject")]
    static extern int clReleaseMemObject(nint mem);
}
#endif
