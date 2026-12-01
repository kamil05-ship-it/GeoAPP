using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Lekki runner ORT dla map depth / semantic z obrazu RGB.
/// Gdy I/O grafu nie pasuje — rzuca; caller robi fallback classical.
/// </summary>
public sealed class SceneAiOnnxInfer : IDisposable
{
    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly string _outputName;
    private readonly int _inH;
    private readonly int _inW;
    private readonly bool _depthLike;

    public string WeightsPath { get; }
    public int InputHeight => _inH;
    public int InputWidth => _inW;
    public string InputName => _inputName;
    public string OutputName => _outputName;
    public bool DepthLike => _depthLike;

    private SceneAiOnnxInfer(
        InferenceSession session,
        string weightsPath,
        string inputName,
        string outputName,
        int inH,
        int inW,
        bool depthLike)
    {
        _session = session;
        WeightsPath = weightsPath;
        _inputName = inputName;
        _outputName = outputName;
        _inH = inH;
        _inW = inW;
        _depthLike = depthLike;
    }

    public static SceneAiOnnxInfer Open(
        string weightsPath,
        int preferredH = 0,
        int preferredW = 0,
        string? preferredInput = null,
        string? preferredOutput = null,
        bool preferDepth = true)
    {
        var opts = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_BASIC,
            InterOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2),
            IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2)
        };
        var session = new InferenceSession(weightsPath, opts);
        try
        {
            var inputMeta = session.InputMetadata.First();
            string inName = !string.IsNullOrWhiteSpace(preferredInput) &&
                            session.InputMetadata.ContainsKey(preferredInput)
                ? preferredInput!
                : inputMeta.Key;

            string outName;
            if (!string.IsNullOrWhiteSpace(preferredOutput) &&
                session.OutputMetadata.ContainsKey(preferredOutput))
            {
                outName = preferredOutput!;
            }
            else
            {
                outName = preferDepth
                    ? session.OutputMetadata.Keys.FirstOrDefault(k =>
                          k.Contains("depth", StringComparison.OrdinalIgnoreCase))
                      ?? session.OutputMetadata.Keys.First()
                    : session.OutputMetadata.Keys.FirstOrDefault(k =>
                          k.Contains("logit", StringComparison.OrdinalIgnoreCase)
                          || k.Contains("out", StringComparison.OrdinalIgnoreCase)
                          || k.Contains("seg", StringComparison.OrdinalIgnoreCase))
                      ?? session.OutputMetadata.Keys.First();
            }

            var dims = session.InputMetadata[inName].Dimensions;
            int h = preferredH > 0 ? preferredH : GuessSpatial(dims, 1, 518);
            int w = preferredW > 0 ? preferredW : GuessSpatial(dims, 2, h);
            // NCHW vs NHWC heuristic
            if (dims.Length >= 4 && dims[1] is 3 or 1)
            {
                if (preferredH <= 0) h = dims[2] > 0 ? dims[2] : h;
                if (preferredW <= 0) w = dims[3] > 0 ? dims[3] : w;
            }
            else if (dims.Length >= 4 && dims[3] is 3 or 1)
            {
                if (preferredH <= 0) h = dims[1] > 0 ? dims[1] : h;
                if (preferredW <= 0) w = dims[2] > 0 ? dims[2] : w;
            }

            h = Math.Clamp(h, 64, 1024);
            w = Math.Clamp(w, 64, 1024);

            bool depthLike = preferDepth ||
                             outName.Contains("depth", StringComparison.OrdinalIgnoreCase) ||
                             session.OutputMetadata[outName].Dimensions.Length <= 3 ||
                             (session.OutputMetadata[outName].Dimensions.Length == 4
                              && session.OutputMetadata[outName].Dimensions is [_, 1, _, _]);

            return new SceneAiOnnxInfer(session, weightsPath, inName, outName, h, w, depthLike);
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <summary>Zwraca mapę float HxW (depth względna albo score klasy semantycznej / id).</summary>
    public float[,] InferMap(SKBitmap bmp, bool asSemanticClassIds = false)
    {
        ArgumentNullException.ThrowIfNull(bmp);
        using var resized = bmp.Resize(new SKImageInfo(_inW, _inH), new SKSamplingOptions(SKFilterMode.Linear))
                           ?? throw new InvalidOperationException("Resize bitmapy nieudany.");

        var tensor = new DenseTensor<float>(new[] { 1, 3, _inH, _inW });
        // ImageNet normalize
        const float meanR = 0.485f, meanG = 0.456f, meanB = 0.406f;
        const float stdR = 0.229f, stdG = 0.224f, stdB = 0.225f;
        for (int y = 0; y < _inH; y++)
        for (int x = 0; x < _inW; x++)
        {
            var c = resized.GetPixel(x, y);
            tensor[0, 0, y, x] = ((c.Red / 255f) - meanR) / stdR;
            tensor[0, 1, y, x] = ((c.Green / 255f) - meanG) / stdG;
            tensor[0, 2, y, x] = ((c.Blue / 255f) - meanB) / stdB;
        }

        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(_inputName, tensor)
        };

        using var results = _session.Run(inputs);
        var outVal = results.First(r => r.Name == _outputName || results.Count() == 1);
        var outTensor = outVal.AsTensor<float>();
        var dims = outTensor.Dimensions.ToArray();

        if (asSemanticClassIds || (!_depthLike && dims.Length == 4 && dims[1] > 1))
            return ArgMaxChannels(outTensor, dims);

        return FlattenSpatial(outTensor, dims);
    }

    private static float[,] FlattenSpatial(Tensor<float> t, int[] dims)
    {
        int h, w;
        if (dims.Length == 4)
        {
            h = dims[2]; w = dims[3];
            var map = new float[h, w];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                map[y, x] = t[0, 0, y, x];
            return map;
        }
        if (dims.Length == 3)
        {
            h = dims[1]; w = dims[2];
            var map = new float[h, w];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                map[y, x] = t[0, y, x];
            return map;
        }
        if (dims.Length == 2)
        {
            h = dims[0]; w = dims[1];
            var map = new float[h, w];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                map[y, x] = t[y, x];
            return map;
        }
        throw new InvalidOperationException("Nieobsługiwany kształt wyjścia ORT: [" + string.Join(',', dims) + "]");
    }

    private static float[,] ArgMaxChannels(Tensor<float> t, int[] dims)
    {
        if (dims.Length != 4)
            return FlattenSpatial(t, dims);
        int c = dims[1], h = dims[2], w = dims[3];
        var map = new float[h, w];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int best = 0;
            float bestV = float.NegativeInfinity;
            for (int k = 0; k < c; k++)
            {
                float v = t[0, k, y, x];
                if (v > bestV) { bestV = v; best = k; }
            }
            map[y, x] = best;
        }
        return map;
    }

    private static int GuessSpatial(int[] dims, int index, int fallback)
    {
        if (dims.Length > index && dims[index] > 0) return dims[index];
        return fallback;
    }

    public void Dispose() => _session.Dispose();
}
