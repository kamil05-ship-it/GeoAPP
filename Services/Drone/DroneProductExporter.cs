using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.PointCloud;
using SkiaSharp;

namespace GeoAPP.Services.Drone;

/// <summary>Eksport produktów nalotu: LAZ dense, GeoTIFF-lite (PNG+TFW / GDAL gdy dostępne), kamery CSV.</summary>
public static class DroneProductExporter
{
    public static async Task<DroneProductPaths> ExportDenseAsync(
        DroneDenseProductResult products,
        string outputDirectory,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(outputDirectory);
        var paths = new DroneProductPaths();

        if (products.DenseCloud is { Count: > 0 } cloud)
        {
            string laz = Path.Combine(outputDirectory, "dense.laz");
            await PointCloudLazIo.SaveLazAsync(cloud, laz, compress: true, ct).ConfigureAwait(false);
            paths.DenseLazPath = laz;
            paths.Written.Add(laz);
        }

        if (products.Dsm is not null)
        {
            string p = Path.Combine(outputDirectory, "dsm");
            await WriteHeightGridAsync(products.Dsm, p, ct).ConfigureAwait(false);
            paths.DsmPath = p + ".tif.png";
            paths.Written.Add(paths.DsmPath);
            paths.Written.Add(p + ".tfw");
            TryWriteGeoTiff(products.Dsm, Path.Combine(outputDirectory, "dsm.tif"), paths);
        }

        if (products.Dtm is not null)
        {
            string p = Path.Combine(outputDirectory, "dtm");
            await WriteHeightGridAsync(products.Dtm, p, ct).ConfigureAwait(false);
            paths.DtmPath = p + ".tif.png";
            paths.Written.Add(paths.DtmPath);
            paths.Written.Add(p + ".tfw");
            TryWriteGeoTiff(products.Dtm, Path.Combine(outputDirectory, "dtm.tif"), paths);
        }

        if (products.Ortho is not null)
        {
            string png = Path.Combine(outputDirectory, "ortho.png");
            string tfw = Path.Combine(outputDirectory, "ortho.pgw");
            await WriteOrthoPngAsync(products.Ortho, png, tfw, ct).ConfigureAwait(false);
            paths.OrthoPath = png;
            paths.OrthoWorldPath = tfw;
            paths.Written.Add(png);
            paths.Written.Add(tfw);
        }

        if (products.VegetationOrtho is not null)
        {
            string png = Path.Combine(outputDirectory, "ortho-vegetation.png");
            string tfw = Path.Combine(outputDirectory, "ortho-vegetation.pgw");
            await WriteOrthoPngAsync(products.VegetationOrtho, png, tfw, ct).ConfigureAwait(false);
            paths.Written.Add(png);
            paths.Written.Add(tfw);
        }

        return paths;
    }

    public static async Task ExportCamerasCsvAsync(
        IReadOnlyList<DroneCameraPose> cameras,
        string path,
        CancellationToken ct = default)
    {
        await using var w = new StreamWriter(path, false, Encoding.UTF8);
        await w.WriteLineAsync("photo_id,filename,x,y,z,yaw_rad,pitch_rad,roll_rad,aligned,matches,residual_px")
            .ConfigureAwait(false);
        foreach (var c in cameras)
        {
            ct.ThrowIfCancellationRequested();
            await w.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                $"{Escape(c.PhotoId)},{Escape(c.FileName)},{c.X:F6},{c.Y:F6},{c.Z:F6}," +
                $"{c.YawRad:F6},{c.PitchRad:F6},{c.RollRad:F6},{(c.Aligned ? 1 : 0)},{c.MatchCount},{c.ResidualPx:F3}"))
                .ConfigureAwait(false);
        }
    }

    public static async Task WriteHeightGridAsync(HeightGrid grid, string pathWithoutExt, CancellationToken ct = default)
    {
        // Visual GeoTIFF-lite: PNG hillshade-ish + world file (.tfw)
        string png = pathWithoutExt + ".tif.png";
        string tfw = pathWithoutExt + ".tfw";
        int w = grid.Columns, h = grid.Rows;
        using var bmp = new SKBitmap(w, h);
        double span = Math.Max(1e-6, grid.MaxH - grid.MinH);
        for (int r = 0; r < h; r++)
        for (int c = 0; c < w; c++)
        {
            ct.ThrowIfCancellationRequested();
            if (!grid.HasValue[r, c])
            {
                bmp.SetPixel(c, h - 1 - r, SKColors.Transparent);
                continue;
            }
            double t = (grid.Values[r, c] - grid.MinH) / span;
            byte v = (byte)Math.Clamp((int)(t * 255), 0, 255);
            bmp.SetPixel(c, h - 1 - r, new SKColor(v, v, v));
        }
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        await using (var fs = File.OpenWrite(png))
            data.SaveTo(fs);

        // World file: pixel size X, 0, 0, -pixel size Y, center of upper-left pixel X/Y
        // Map X north / Y east — store as easting=OriginX+… using OriginX as map X, OriginY as map Y
        double a = grid.CellSize;
        double e = -grid.CellSize;
        double c0 = grid.OriginX + grid.CellSize * 0.5;
        double f = grid.OriginY + (h - 0.5) * grid.CellSize;
        var sb = new StringBuilder();
        sb.AppendLine(Inv(a));
        sb.AppendLine("0.0");
        sb.AppendLine("0.0");
        sb.AppendLine(Inv(e));
        sb.AppendLine(Inv(c0));
        sb.AppendLine(Inv(f));
        await File.WriteAllTextAsync(tfw, sb.ToString(), ct).ConfigureAwait(false);

        // Also dump ASCII grid for QA tooling
        string asc = pathWithoutExt + ".asc";
        await using var aw = new StreamWriter(asc, false, Encoding.UTF8);
        await aw.WriteLineAsync($"ncols {w}").ConfigureAwait(false);
        await aw.WriteLineAsync($"nrows {h}").ConfigureAwait(false);
        await aw.WriteLineAsync($"xllcorner {Inv(grid.OriginX)}").ConfigureAwait(false);
        await aw.WriteLineAsync($"yllcorner {Inv(grid.OriginY)}").ConfigureAwait(false);
        await aw.WriteLineAsync($"cellsize {Inv(grid.CellSize)}").ConfigureAwait(false);
        await aw.WriteLineAsync("NODATA_value -9999").ConfigureAwait(false);
        for (int r = h - 1; r >= 0; r--)
        {
            ct.ThrowIfCancellationRequested();
            var line = new StringBuilder();
            for (int c = 0; c < w; c++)
            {
                if (c > 0) line.Append(' ');
                line.Append(grid.HasValue[r, c] ? Inv(grid.Values[r, c]) : "-9999");
            }
            await aw.WriteLineAsync(line.ToString()).ConfigureAwait(false);
        }
    }

    public static SKBitmap OrthoToBitmap(DroneOrthoImage ortho, CancellationToken ct = default)
    {
        var info = new SKImageInfo(ortho.Width, ortho.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var bmp = new SKBitmap(info);
        int stride = bmp.RowBytes;
        var row = new byte[ortho.Width * 4];
        IntPtr pixels = bmp.GetPixels();
        for (int r = 0; r < ortho.Height; r++)
        {
            ct.ThrowIfCancellationRequested();
            int srcRow = ortho.Height - 1 - r;
            Buffer.BlockCopy(ortho.Rgba, srcRow * ortho.Width * 4, row, 0, row.Length);
            Marshal.Copy(row, 0, pixels + r * stride, row.Length);
        }
        return bmp;
    }

    public static async Task WriteOrthoPngAsync(
        DroneOrthoImage ortho, string pngPath, string worldPath, CancellationToken ct = default)
    {
        using var bmp = OrthoToBitmap(ortho, ct);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 95);
        await using (var fs = File.OpenWrite(pngPath))
            data.SaveTo(fs);

        double aPix = ortho.PixelSizeX;
        double ePix = -Math.Abs(ortho.PixelSizeY);
        double c0 = ortho.OriginX + ortho.PixelSizeX * 0.5;
        double f = ortho.OriginY + (ortho.Height - 0.5) * Math.Abs(ortho.PixelSizeY);
        var sb = new StringBuilder();
        sb.AppendLine(Inv(aPix));
        sb.AppendLine("0.0");
        sb.AppendLine("0.0");
        sb.AppendLine(Inv(ePix));
        sb.AppendLine(Inv(c0));
        sb.AppendLine(Inv(f));
        await File.WriteAllTextAsync(worldPath, sb.ToString(), ct).ConfigureAwait(false);
    }

    private static void TryWriteGeoTiff(HeightGrid grid, string path, DroneProductPaths paths)
    {
        try
        {
            DemRasterIo.ExportGeoTiff(grid, path);
            paths.Written.Add(path);
        }
        catch
        {
            // PNG+world pozostaje fallbackiem gdy GDAL niedostępny
        }
    }

    private static string Inv(double v) => v.ToString("G17", CultureInfo.InvariantCulture);
    private static string Escape(string s) =>
        s.Contains(',') || s.Contains('"') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
}
