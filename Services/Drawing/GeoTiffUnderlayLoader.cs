using System;
using System.IO;
using Avalonia.Media.Imaging;
using GeoAPP.Models.Drawing;
using MaxRev.Gdal.Core;
using OSGeo.GDAL;
using SkiaSharp;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Podkład GeoTIFF dla Rysowania: georeferencja z GDAL + podgląd PNG
/// (Avalonia Bitmap nie ładuje GeoTIFF bezpośrednio).
/// </summary>
public static class GeoTiffUnderlayLoader
{
    private static bool _configured;

    public static bool IsGeoTiffPath(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".tif" or ".tiff";
    }

    public static (DrawingRasterUnderlay Underlay, Bitmap Preview) Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Nie znaleziono GeoTIFF.", path);

        EnsureGdal();
        Dataset? ds = Gdal.Open(path, Access.GA_ReadOnly);
        if (ds is null)
            throw new InvalidOperationException($"GDAL nie otworzył rastra: {path}");

        try
        {
            int cols = ds.RasterXSize;
            int rows = ds.RasterYSize;
            if (cols < 1 || rows < 1)
                throw new InvalidOperationException("Pusty GeoTIFF.");

            double[] gt = new double[6];
            ds.GetGeoTransform(gt);
            // gt: origin easting, pixelW, rot, origin northing (top), rot, pixelH (zwykle ujemny)
            // GeoAPP: X = northing, Y = easting
            double east0 = gt[0];
            double north0 = gt[3];
            double east1 = gt[0] + gt[1] * cols + gt[2] * rows;
            double north1 = gt[3] + gt[4] * cols + gt[5] * rows;

            var underlay = new DrawingRasterUnderlay
            {
                Enabled = true,
                FilePath = path,
                MinX = Math.Min(north0, north1),
                MaxX = Math.Max(north0, north1),
                MinY = Math.Min(east0, east1),
                MaxY = Math.Max(east0, east1)
            };

            const int maxSide = 2048;
            double scale = Math.Min(1.0, maxSide / (double)Math.Max(cols, rows));
            int outW = Math.Max(1, (int)Math.Round(cols * scale));
            int outH = Math.Max(1, (int)Math.Round(rows * scale));

            using var skBitmap = new SKBitmap(outW, outH, SKColorType.Rgba8888, SKAlphaType.Premul);
            int bands = ds.RasterCount;
            if (bands >= 3)
            {
                var r = new byte[outW * outH];
                var g = new byte[outW * outH];
                var b = new byte[outW * outH];
                ds.GetRasterBand(1).ReadRaster(0, 0, cols, rows, r, outW, outH, 0, 0);
                ds.GetRasterBand(2).ReadRaster(0, 0, cols, rows, g, outW, outH, 0, 0);
                ds.GetRasterBand(3).ReadRaster(0, 0, cols, rows, b, outW, outH, 0, 0);
                for (int i = 0; i < r.Length; i++)
                    skBitmap.SetPixel(i % outW, i / outW, new SKColor(r[i], g[i], b[i]));
            }
            else
            {
                Band band = ds.GetRasterBand(1);
                var gray = new byte[outW * outH];
                band.ReadRaster(0, 0, cols, rows, gray, outW, outH, 0, 0);
                for (int i = 0; i < gray.Length; i++)
                {
                    byte v = gray[i];
                    skBitmap.SetPixel(i % outW, i / outW, new SKColor(v, v, v));
                }
            }

            using var image = SKImage.FromBitmap(skBitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 90);
            using var ms = new MemoryStream();
            data.SaveTo(ms);
            ms.Position = 0;
            var bmp = new Bitmap(ms);
            return (underlay, bmp);
        }
        finally
        {
            ds.Dispose();
        }
    }

    private static void EnsureGdal()
    {
        if (_configured) return;
        GdalBase.ConfigureAll();
        Gdal.AllRegister();
        _configured = true;
    }
}
