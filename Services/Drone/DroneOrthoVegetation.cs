using System;
using System.Collections.Generic;
using System.Threading;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Roślinność na ortofoto z istniejącego klasyfikatora skanera.
/// Raster nie wchodzi do PointCloudClassifier, więc piksele orto stają się chmurą z wysokością DSM.
/// Na ortofoto trafia tylko klasa roślinności.
/// </summary>
public static class DroneOrthoVegetation
{
    public sealed class Result
    {
        public DroneOrthoImage? Overlay { get; init; }
        public int SampleCount { get; init; }
        public int VegetationSampleCount { get; init; }
        public int VegetationPixelCount { get; init; }
        public string BandNote { get; init; } = "";
        public string Summary { get; init; } = "";
    }

    public static Result ClassifyAndOverlay(
        DroneOrthoImage ortho,
        HeightGrid? dsm,
        HeightGrid? dtm,
        PointCloudBuffer? dense,
        IReadOnlyList<DronePhoto> photos,
        IProgress<PointCloudJobProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (ortho.Width < 2 || ortho.Height < 2 || ortho.Rgba.Length < ortho.Width * ortho.Height * 4)
            return new Result { Summary = "Roślinność: brak ortofoto." };

        bool multispectral = FlightLooksMultispectral(photos);
        string bandNote = multispectral
            ? "nalot wielospektralny, ale ortofoto ma pasma RGB — roślinność z pasm RGB"
            : "zwykłe RGB — roślinność z pasm RGB";

        int stride = 1;
        while ((ortho.Width / stride) * (ortho.Height / stride) > 900_000)
            stride++;

        PointCloudProgress.Report(progress, "Roślinność: próbki ortofoto…", 0.92, "dense");
        var cloud = new PointCloudBuffer();
        var sampleCol = new List<int>();
        var sampleRow = new List<int>();
        for (int row = 0; row < ortho.Height; row += stride)
        {
            ct.ThrowIfCancellationRequested();
            for (int col = 0; col < ortho.Width; col += stride)
            {
                int idx = (row * ortho.Width + col) * 4;
                if (ortho.Rgba[idx + 3] < 16) continue;
                double x = ortho.OriginX + (col + 0.5) * ortho.PixelSizeX;
                double y = ortho.OriginY + (row + 0.5) * Math.Abs(ortho.PixelSizeY);
                double z = 0;
                if (dsm is not null && dsm.TrySample(x, y, out double hz)) z = hz;
                else if (dtm is not null && dtm.TrySample(x, y, out double gz)) z = gz;
                byte r = ortho.Rgba[idx];
                byte g = ortho.Rgba[idx + 1];
                byte b = ortho.Rgba[idx + 2];
                float intensity = (r + g + b) / 3f;
                cloud.AddWorldPoint(x, y, z, intensity, r, g, b);
                sampleCol.Add(col);
                sampleRow.Add(row);
            }
        }

        if (cloud.Count < 20)
        {
            return OverlayFromDenseOnly(ortho, dense, bandNote);
        }

        PointCloudProgress.Report(progress, "Roślinność: klasyfikator skanera…", 0.94, "dense");
        double cell = Math.Max(ortho.PixelSizeX * stride * 2, 0.5);
        var cls = PointCloudClassifier.Classify(
            cloud,
            ClassificationMethodId.GeoAppHybrid,
            cellSizeMeters: cell,
            ct: ct);
        int rgbMarked = PointCloudClassifier.MarkVegetationFromSensor(cloud, ndvi: null, ct);

        var overlayRgba = new byte[ortho.Rgba.Length];
        Buffer.BlockCopy(ortho.Rgba, 0, overlayRgba, 0, ortho.Rgba.Length);
        int vegSamples = 0;
        int vegPixels = 0;
        var (vr, vg, vb) = AsprsClassification.ColorFor(AsprsClassification.LowVegetation);

        for (int i = 0; i < cloud.Count; i++)
        {
            if (!PointCloudClassifier.IsVegetationClass(cloud.Classification[i])) continue;
            byte pr = cloud.R[i], pg = cloud.G[i], pb = cloud.B[i];
            bool canopy = cloud.Classification[i] is AsprsClassification.MediumVegetation
                or AsprsClassification.HighVegetation;
            if (!canopy && !PointCloudClassifier.LooksLikePlantRgb(pr, pg, pb)) continue;
            vegSamples++;
            vegPixels += PaintBlock(
                overlayRgba, ortho.Width, ortho.Height,
                sampleCol[i], sampleRow[i], stride, vr, vg, vb);
        }

        if (dense is { HasClassification: true })
        {
            for (int i = 0; i < dense.Count; i++)
            {
                if (!PointCloudClassifier.IsVegetationClass(dense.Classification[i])) continue;
                double x = dense.OriginX + dense.X[i];
                double y = dense.OriginY + dense.Y[i];
                int col = (int)Math.Floor((x - ortho.OriginX) / ortho.PixelSizeX);
                int row = (int)Math.Floor((y - ortho.OriginY) / Math.Abs(ortho.PixelSizeY));
                if ((uint)col >= (uint)ortho.Width || (uint)row >= (uint)ortho.Height) continue;
                vegPixels += PaintBlock(
                    overlayRgba, ortho.Width, ortho.Height,
                    col, row, Math.Max(1, stride / 2), vr, vg, vb);
            }
        }

        string summary =
            $"Roślinność na ortofoto: klasyfikator skanera GeoAppHybrid · {bandNote} · " +
            $"próbki {cloud.Count:N0} · roślinność {vegSamples:N0} · RGB dopisał {rgbMarked:N0} · " +
            $"piksele {vegPixels:N0} · {cls.Summary}";

        return new Result
        {
            Overlay = CopyOverlay(ortho, overlayRgba, summary),
            SampleCount = cloud.Count,
            VegetationSampleCount = vegSamples,
            VegetationPixelCount = vegPixels,
            BandNote = bandNote,
            Summary = summary
        };
    }

    private static Result OverlayFromDenseOnly(
        DroneOrthoImage ortho,
        PointCloudBuffer? dense,
        string bandNote)
    {
        var overlayRgba = new byte[ortho.Rgba.Length];
        Buffer.BlockCopy(ortho.Rgba, 0, overlayRgba, 0, ortho.Rgba.Length);
        int vegSamples = 0;
        int vegPixels = 0;
        var (vr, vg, vb) = AsprsClassification.ColorFor(AsprsClassification.LowVegetation);
        if (dense is { HasClassification: true })
        {
            for (int i = 0; i < dense.Count; i++)
            {
                if (!PointCloudClassifier.IsVegetationClass(dense.Classification[i])) continue;
                vegSamples++;
                double x = dense.OriginX + dense.X[i];
                double y = dense.OriginY + dense.Y[i];
                int col = (int)Math.Floor((x - ortho.OriginX) / ortho.PixelSizeX);
                int row = (int)Math.Floor((y - ortho.OriginY) / Math.Abs(ortho.PixelSizeY));
                if ((uint)col >= (uint)ortho.Width || (uint)row >= (uint)ortho.Height) continue;
                vegPixels += PaintBlock(overlayRgba, ortho.Width, ortho.Height, col, row, 1, vr, vg, vb);
            }
        }

        string summary =
            $"Roślinność na ortofoto: klasyfikator skanera GeoAppHybrid · {bandNote} · " +
            $"próbki dense · roślinność {vegSamples:N0} · piksele {vegPixels:N0}";
        return new Result
        {
            Overlay = CopyOverlay(ortho, overlayRgba, summary),
            SampleCount = dense?.Count ?? 0,
            VegetationSampleCount = vegSamples,
            VegetationPixelCount = vegPixels,
            BandNote = bandNote,
            Summary = summary
        };
    }

    private static DroneOrthoImage CopyOverlay(DroneOrthoImage ortho, byte[] rgba, string source) =>
        new()
        {
            Width = ortho.Width,
            Height = ortho.Height,
            OriginX = ortho.OriginX,
            OriginY = ortho.OriginY,
            PixelSizeX = ortho.PixelSizeX,
            PixelSizeY = ortho.PixelSizeY,
            Rgba = rgba,
            Source = source
        };

    private static bool FlightLooksMultispectral(IReadOnlyList<DronePhoto> photos)
    {
        foreach (var photo in photos)
        {
            if (photo.ImagingKind == DroneImagingKind.Multispectral) return true;
            if (photo.DetectedBand is DroneSpectralBandKind.Nir or DroneSpectralBandKind.RedEdge)
                return true;
        }
        return false;
    }

    private static int PaintBlock(
        byte[] rgba, int width, int height,
        int col, int row, int stride,
        byte vr, byte vg, byte vb)
    {
        int painted = 0;
        int c1 = Math.Min(width, col + stride);
        int r1 = Math.Min(height, row + stride);
        for (int r = Math.Max(0, row); r < r1; r++)
        for (int c = Math.Max(0, col); c < c1; c++)
        {
            int idx = (r * width + c) * 4;
            if (rgba[idx + 3] < 16) continue;
            rgba[idx] = (byte)((rgba[idx] * 2 + vr) / 3);
            rgba[idx + 1] = (byte)((rgba[idx + 1] * 2 + vg) / 3);
            rgba[idx + 2] = (byte)((rgba[idx + 2] * 2 + vb) / 3);
            painted++;
        }
        return painted;
    }
}
