using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Indeksy spektralne (NDVI / NDRE / GNDVI / SAVI / OSAVI / EVI / SR) na stosie pasm MS.
/// GeoAPP C# — nie 1:1 fotogrametria.
/// </summary>
public static class DroneMsIndexService
{
    public static IReadOnlyList<DroneMsIndexKind> AvailableIndices(DroneMsBandStack stack)
    {
        var list = new List<DroneMsIndexKind>();
        bool Has(DroneSpectralBandKind k) => stack.Bands.ContainsKey(k);
        if (Has(DroneSpectralBandKind.Nir) && Has(DroneSpectralBandKind.Red))
        {
            list.Add(DroneMsIndexKind.Ndvi);
            list.Add(DroneMsIndexKind.Savi);
            list.Add(DroneMsIndexKind.Osavi);
            list.Add(DroneMsIndexKind.SimpleRatio);
        }
        if (Has(DroneSpectralBandKind.Nir) && Has(DroneSpectralBandKind.RedEdge))
            list.Add(DroneMsIndexKind.Ndre);
        if (Has(DroneSpectralBandKind.Nir) && Has(DroneSpectralBandKind.Green))
            list.Add(DroneMsIndexKind.Gndvi);
        if (Has(DroneSpectralBandKind.Nir) && Has(DroneSpectralBandKind.Red) && Has(DroneSpectralBandKind.Blue))
            list.Add(DroneMsIndexKind.Evi);
        return list;
    }

    public static async Task<DroneMsIndexResult> ComputeAsync(
        DroneMsBandStack stack,
        DroneMsIndexKind index,
        CancellationToken ct = default)
    {
        return await Task.Run(() => Compute(stack, index), ct).ConfigureAwait(false);
    }

    public static DroneMsIndexResult Compute(DroneMsBandStack stack, DroneMsIndexKind index)
    {
        if (stack.Width <= 0 || stack.Height <= 0 || stack.Bands.Count == 0)
        {
            return new DroneMsIndexResult
            {
                Success = false,
                Index = index,
                IndexName = NameOf(index),
                Summary = "Pusty stos MS."
            };
        }

        int n = stack.Width * stack.Height;
        var values = new float[n];
        var valid = new bool[n];
        double sum = 0, min = double.PositiveInfinity, max = double.NegativeInfinity;
        int count = 0;

        float[]? nir = Get(stack, DroneSpectralBandKind.Nir);
        float[]? red = Get(stack, DroneSpectralBandKind.Red);
        float[]? green = Get(stack, DroneSpectralBandKind.Green);
        float[]? blue = Get(stack, DroneSpectralBandKind.Blue);
        float[]? re = Get(stack, DroneSpectralBandKind.RedEdge);

        for (int i = 0; i < n; i++)
        {
            double? v = index switch
            {
                DroneMsIndexKind.Ndvi => NormDiff(nir, red, i),
                DroneMsIndexKind.Ndre => NormDiff(nir, re, i),
                DroneMsIndexKind.Gndvi => NormDiff(nir, green, i),
                DroneMsIndexKind.Savi => Savi(nir, red, i, L: 0.5),
                DroneMsIndexKind.Osavi => Savi(nir, red, i, L: 0.16),
                DroneMsIndexKind.Evi => Evi(nir, red, blue, i),
                DroneMsIndexKind.SimpleRatio => SimpleRatio(nir, red, i),
                _ => null
            };
            if (v is null || !double.IsFinite(v.Value)) continue;
            float f = (float)Math.Clamp(v.Value, -2, 5);
            values[i] = f;
            valid[i] = true;
            sum += f;
            if (f < min) min = f;
            if (f > max) max = f;
            count++;
        }

        if (count == 0)
        {
            return new DroneMsIndexResult
            {
                Success = false,
                Index = index,
                IndexName = NameOf(index),
                Width = stack.Width,
                Height = stack.Height,
                Summary = $"Brak poprawnych pikseli dla {NameOf(index)} (wymagane pasma)."
            };
        }

        double mean = sum / count;
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"{NameOf(index)} · {stack.Width}×{stack.Height} · valid={count}/{n}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"min={min:F4} mean={mean:F4} max={max:F4}");
        sb.AppendLine("source=" + (stack.Source ?? ""));

        return new DroneMsIndexResult
        {
            Success = true,
            Index = index,
            IndexName = NameOf(index),
            Width = stack.Width,
            Height = stack.Height,
            Values = values,
            Valid = valid,
            Min = min,
            Max = max,
            Mean = mean,
            ValidCount = count,
            Summary = $"{NameOf(index)}: mean={mean:F3} [{min:F3}…{max:F3}] · {count:N0} px",
            ReportText = sb.ToString()
        };
    }

    public static async Task<IReadOnlyList<DroneMsIndexResult>> ComputeAllAvailableAsync(
        DroneMsBandStack stack,
        CancellationToken ct = default)
    {
        var kinds = AvailableIndices(stack);
        var results = new List<DroneMsIndexResult>();
        foreach (var k in kinds)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(await ComputeAsync(stack, k, ct).ConfigureAwait(false));
        }
        return results;
    }

    /// <summary>Buduje stos z listy przypisań kanałów (ładuje obrazy Skia → float 0…1).</summary>
    public static async Task<DroneMsBandStack> BuildStackFromAssignmentsAsync(
        IReadOnlyList<DroneMsChannelAssignment> assignments,
        int maxSide = 256,
        CancellationToken ct = default)
    {
        var byBand = assignments
            .Where(a => a.Band != DroneSpectralBandKind.Unknown && !string.IsNullOrWhiteSpace(a.FilePath))
            .GroupBy(a => a.Band)
            .ToDictionary(g => g.Key, g => g.First());

        if (byBand.Count == 0)
            return new DroneMsBandStack { Width = 0, Height = 0, Source = "empty" };

        int tw = 0, th = 0;
        var bands = new Dictionary<DroneSpectralBandKind, float[]>();
        foreach (var kv in byBand)
        {
            ct.ThrowIfCancellationRequested();
            var gray = await ImageGrayDecoder.LoadDownscaledAsync(kv.Value.FilePath, maxSide, ct)
                .ConfigureAwait(false);
            if (tw == 0)
            {
                tw = gray.Width;
                th = gray.Height;
            }
            var data = new float[tw * th];
            // resample if sizes differ (nearest)
            for (int y = 0; y < th; y++)
            for (int x = 0; x < tw; x++)
            {
                int sx = Math.Min(gray.Width - 1, x * gray.Width / tw);
                int sy = Math.Min(gray.Height - 1, y * gray.Height / th);
                data[y * tw + x] = gray.Pixels[sy * gray.Width + sx] / 255f;
            }
            bands[kv.Key] = data;
        }

        return new DroneMsBandStack
        {
            Width = tw,
            Height = th,
            Bands = bands,
            Source = "photos:" + string.Join(",", byBand.Keys)
        };
    }

    /// <summary>Syntetyczny stos MS do smoke / demo (strefy NDVI).</summary>
    public static DroneMsBandStack CreateSyntheticStack(int size = 64)
    {
        size = Math.Clamp(size, 8, 512);
        int n = size * size;
        var red = new float[n];
        var nir = new float[n];
        var green = new float[n];
        var blue = new float[n];
        var re = new float[n];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int i = y * size + x;
            double t = (double)x / (size - 1); // 0=soil … 1=veg
            red[i] = (float)(0.35 - 0.22 * t);
            nir[i] = (float)(0.25 + 0.45 * t);
            green[i] = (float)(0.30 - 0.10 * t);
            blue[i] = (float)(0.20 - 0.08 * t);
            re[i] = (float)(0.28 + 0.25 * t);
        }
        return new DroneMsBandStack
        {
            Width = size,
            Height = size,
            Bands = new Dictionary<DroneSpectralBandKind, float[]>
            {
                [DroneSpectralBandKind.Red] = red,
                [DroneSpectralBandKind.Nir] = nir,
                [DroneSpectralBandKind.Green] = green,
                [DroneSpectralBandKind.Blue] = blue,
                [DroneSpectralBandKind.RedEdge] = re
            },
            Source = "synthetic"
        };
    }

    public static string NameOf(DroneMsIndexKind index) => index switch
    {
        DroneMsIndexKind.Ndvi => "NDVI",
        DroneMsIndexKind.Ndre => "NDRE",
        DroneMsIndexKind.Gndvi => "GNDVI",
        DroneMsIndexKind.Savi => "SAVI",
        DroneMsIndexKind.Osavi => "OSAVI",
        DroneMsIndexKind.Evi => "EVI",
        DroneMsIndexKind.SimpleRatio => "SR",
        _ => index.ToString()
    };

    private static float[]? Get(DroneMsBandStack stack, DroneSpectralBandKind k) =>
        stack.Bands.TryGetValue(k, out var a) ? a : null;

    private static double? NormDiff(float[]? a, float[]? b, int i)
    {
        if (a is null || b is null) return null;
        double hi = a[i], lo = b[i];
        double d = hi + lo;
        if (Math.Abs(d) < 1e-6) return null;
        return (hi - lo) / d;
    }

    private static double? Savi(float[]? nir, float[]? red, int i, double L)
    {
        if (nir is null || red is null) return null;
        double n = nir[i], r = red[i];
        double d = n + r + L;
        if (Math.Abs(d) < 1e-6) return null;
        return ((n - r) / d) * (1 + L);
    }

    private static double? Evi(float[]? nir, float[]? red, float[]? blue, int i)
    {
        if (nir is null || red is null || blue is null) return null;
        double n = nir[i], r = red[i], b = blue[i];
        double d = n + 6 * r - 7.5 * b + 1;
        if (Math.Abs(d) < 1e-6) return null;
        return 2.5 * (n - r) / d;
    }

    private static double? SimpleRatio(float[]? nir, float[]? red, int i)
    {
        if (nir is null || red is null) return null;
        if (Math.Abs(red[i]) < 1e-6) return null;
        return nir[i] / red[i];
    }
}
