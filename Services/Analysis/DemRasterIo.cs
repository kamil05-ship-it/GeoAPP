using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models.Analysis;
using MaxRev.Gdal.Core;
using OSGeo.GDAL;

namespace GeoAPP.Services.Analysis;

/// <summary>Eksport / import DEM: GeoTIFF, ESRI ASC, XYZ.</summary>
public static class DemRasterIo
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const double NoData = -9999;
    private static bool _gdalReady;

    public static void EnsureGdal()
    {
        if (_gdalReady) return;
        GdalBase.ConfigureAll();
        Gdal.AllRegister();
        _gdalReady = true;
    }

    public static void Export(HeightGrid grid, string filePath)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        switch (ext)
        {
            case ".tif":
            case ".tiff":
                ExportGeoTiff(grid, filePath);
                break;
            case ".asc":
            case ".grd":
                ExportAsc(grid, filePath);
                break;
            case ".xyz":
            case ".txt":
            case ".csv":
                ExportXyz(grid, filePath);
                break;
            default:
                throw new InvalidOperationException(
                    "Nieobsługiwany format DEM. Użyj .tif / .asc / .xyz.");
        }
    }

    public static HeightGrid Import(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Brak pliku DEM.", filePath);

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".tif" or ".tiff" => ImportGeoTiff(filePath),
            ".asc" or ".grd" => ImportAsc(filePath),
            ".xyz" or ".txt" or ".csv" => ImportXyz(filePath),
            _ => throw new InvalidOperationException(
                "Nieobsługiwany format. Użyj GeoTIFF (.tif), ASC lub XYZ.")
        };
    }

    public static void ExportAsc(HeightGrid grid, string path)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"ncols         {grid.Columns}");
        sb.AppendLine($"nrows         {grid.Rows}");
        sb.AppendLine($"xllcorner     {grid.OriginX.ToString("G17", Inv)}");
        sb.AppendLine($"yllcorner     {grid.OriginY.ToString("G17", Inv)}");
        sb.AppendLine($"cellsize      {grid.CellSize.ToString("G17", Inv)}");
        sb.AppendLine($"NODATA_value  {NoData.ToString(Inv)}");

        // ASC: row 0 = north (top)
        for (int r = grid.Rows - 1; r >= 0; r--)
        {
            for (int c = 0; c < grid.Columns; c++)
            {
                if (c > 0) sb.Append(' ');
                if (grid.HasValue[r, c] && double.IsFinite(grid.Values[r, c]))
                    sb.Append(grid.Values[r, c].ToString("G17", Inv));
                else
                    sb.Append(NoData.ToString(Inv));
            }

            sb.AppendLine();
        }

        File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
    }

    public static void ExportXyz(HeightGrid grid, string path)
    {
        using var sw = new StreamWriter(path, false, Encoding.ASCII);
        for (int r = 0; r < grid.Rows; r++)
        for (int c = 0; c < grid.Columns; c++)
        {
            if (!grid.HasValue[r, c] || !double.IsFinite(grid.Values[r, c])) continue;
            double x = grid.OriginX + c * grid.CellSize;
            double y = grid.OriginY + r * grid.CellSize;
            sw.WriteLine(string.Create(Inv, $"{x:G17} {y:G17} {grid.Values[r, c]:G17}"));
        }
    }

    public static void ExportGeoTiff(HeightGrid grid, string path)
    {
        EnsureGdal();
        Driver? drv = Gdal.GetDriverByName("GTiff");
        if (drv is null)
            throw new InvalidOperationException("Sterownik GTiff niedostępny (GDAL).");

        // north-up: row 0 = top = max Y
        double[] gt =
        [
            grid.OriginX,
            grid.CellSize,
            0,
            grid.OriginY + (grid.Rows - 1) * grid.CellSize,
            0,
            -grid.CellSize
        ];

        Dataset? ds = drv.Create(path, grid.Columns, grid.Rows, 1, DataType.GDT_Float64, null);
        if (ds is null)
            throw new InvalidOperationException($"Nie utworzono GeoTIFF: {path}");

        try
        {
            ds.SetGeoTransform(gt);
            Band band = ds.GetRasterBand(1);
            band.SetNoDataValue(NoData);

            var rowBuf = new double[grid.Columns];
            for (int outRow = 0; outRow < grid.Rows; outRow++)
            {
                int srcR = grid.Rows - 1 - outRow;
                for (int c = 0; c < grid.Columns; c++)
                {
                    rowBuf[c] = grid.HasValue[srcR, c] && double.IsFinite(grid.Values[srcR, c])
                        ? grid.Values[srcR, c]
                        : NoData;
                }

                band.WriteRaster(0, outRow, grid.Columns, 1, rowBuf, grid.Columns, 1, 0, 0);
            }

            band.FlushCache();
            ds.FlushCache();
        }
        finally
        {
            ds.Dispose();
        }
    }

    public static HeightGrid ImportAsc(string path)
    {
        string[] lines = File.ReadAllLines(path)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToArray();
        if (lines.Length < 6)
            throw new InvalidOperationException("ASC: zbyt krótki plik.");

        int ncols = 0, nrows = 0;
        double xll = 0, yll = 0, cell = 0, nodata = NoData;
        int header = 0;
        for (; header < Math.Min(12, lines.Length); header++)
        {
            string[] parts = lines[header].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) break;
            string key = parts[0].ToLowerInvariant();
            double.TryParse(parts[1].Replace(',', '.'), NumberStyles.Float, Inv, out double val);
            switch (key)
            {
                case "ncols": ncols = (int)val; break;
                case "nrows": nrows = (int)val; break;
                case "xllcorner":
                case "xllcenter": xll = val; break;
                case "yllcorner":
                case "yllcenter": yll = val; break;
                case "cellsize": cell = val; break;
                case "nodata_value": nodata = val; break;
                default:
                    goto data;
            }
        }

        data:
        if (ncols < 1 || nrows < 1 || cell <= 0)
            throw new InvalidOperationException("ASC: niepoprawny nagłówek.");

        var values = new double[nrows, ncols];
        var has = new bool[nrows, ncols];
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        int dataLine = header;
        for (int outR = 0; outR < nrows; outR++)
        {
            if (dataLine >= lines.Length)
                throw new InvalidOperationException("ASC: za mało wierszy danych.");
            string[] toks = lines[dataLine++].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (toks.Length < ncols)
                throw new InvalidOperationException($"ASC: wiersz {outR} ma {toks.Length} kolumn, oczekiwano {ncols}.");

            int srcR = nrows - 1 - outR; // top → our row index from south
            for (int c = 0; c < ncols; c++)
            {
                double v = double.Parse(toks[c].Replace(',', '.'), NumberStyles.Float, Inv);
                if (Math.Abs(v - nodata) < 1e-9 || !double.IsFinite(v))
                {
                    has[srcR, c] = false;
                    values[srcR, c] = 0;
                }
                else
                {
                    has[srcR, c] = true;
                    values[srcR, c] = v;
                    minH = Math.Min(minH, v);
                    maxH = Math.Max(maxH, v);
                }
            }
        }

        return new HeightGrid
        {
            OriginX = xll,
            OriginY = yll,
            CellSize = cell,
            Columns = ncols,
            Rows = nrows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(minH) ? minH : 0,
            MaxH = double.IsFinite(maxH) ? maxH : 0,
            Source = $"ASC:{Path.GetFileName(path)}"
        };
    }

    public static HeightGrid ImportXyz(string path)
    {
        var pts = new System.Collections.Generic.List<(double X, double Y, double H)>();
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//")) continue;
            string[] p = line.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 3) continue;
            if (!double.TryParse(p[0].Replace(',', '.'), NumberStyles.Float, Inv, out double x)) continue;
            if (!double.TryParse(p[1].Replace(',', '.'), NumberStyles.Float, Inv, out double y)) continue;
            if (!double.TryParse(p[2].Replace(',', '.'), NumberStyles.Float, Inv, out double h)) continue;
            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(h)) continue;
            pts.Add((x, y, h));
        }

        if (pts.Count < 4)
            throw new InvalidOperationException("XYZ: za mało punktów (≥4).");

        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
        double minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        // estimate cell from median nearest neighbor on unique X
        var xs = pts.Select(p => p.X).Distinct().OrderBy(v => v).ToList();
        double cell = 1.0;
        if (xs.Count >= 2)
        {
            var gaps = new System.Collections.Generic.List<double>();
            for (int i = 1; i < xs.Count; i++)
            {
                double g = xs[i] - xs[i - 1];
                if (g > 1e-9) gaps.Add(g);
            }

            if (gaps.Count > 0)
            {
                gaps.Sort();
                cell = gaps[gaps.Count / 2];
            }
        }

        int cols = Math.Max(2, (int)Math.Round((maxX - minX) / cell) + 1);
        int rows = Math.Max(2, (int)Math.Round((maxY - minY) / cell) + 1);
        cols = Math.Min(cols, 2000);
        rows = Math.Min(rows, 2000);

        var values = new double[rows, cols];
        var has = new bool[rows, cols];
        double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;
        foreach (var (x, y, h) in pts)
        {
            int c = (int)Math.Round((x - minX) / cell);
            int r = (int)Math.Round((y - minY) / cell);
            if (c < 0 || r < 0 || c >= cols || r >= rows) continue;
            values[r, c] = h;
            has[r, c] = true;
            minH = Math.Min(minH, h);
            maxH = Math.Max(maxH, h);
        }

        return new HeightGrid
        {
            OriginX = minX,
            OriginY = minY,
            CellSize = cell,
            Columns = cols,
            Rows = rows,
            Values = values,
            HasValue = has,
            MinH = double.IsFinite(minH) ? minH : 0,
            MaxH = double.IsFinite(maxH) ? maxH : 0,
            Source = $"XYZ:{Path.GetFileName(path)}"
        };
    }

    public static HeightGrid ImportGeoTiff(string path)
    {
        EnsureGdal();
        Dataset? ds = Gdal.Open(path, Access.GA_ReadOnly);
        if (ds is null)
            throw new InvalidOperationException($"Nie otwarto rastra: {path}");

        try
        {
            int cols = ds.RasterXSize;
            int rows = ds.RasterYSize;
            if (cols < 1 || rows < 1)
                throw new InvalidOperationException("Pusty raster.");

            double[] gt = new double[6];
            ds.GetGeoTransform(gt);
            // gt: [ox, pxW, 0, oy, 0, pxH] — pxH usually negative for north-up
            double cellX = Math.Abs(gt[1]);
            double cellY = Math.Abs(gt[5]) > 1e-12 ? Math.Abs(gt[5]) : cellX;
            double cell = (cellX + cellY) * 0.5;
            bool northUp = gt[5] < 0;

            Band band = ds.GetRasterBand(1);
            band.GetNoDataValue(out double nodata, out int hasNodata);
            if (hasNodata == 0) nodata = NoData;

            var buf = new double[cols];
            var values = new double[rows, cols];
            var has = new bool[rows, cols];
            double minH = double.PositiveInfinity, maxH = double.NegativeInfinity;

            for (int outRow = 0; outRow < rows; outRow++)
            {
                band.ReadRaster(0, outRow, cols, 1, buf, cols, 1, 0, 0);
                int srcR = northUp ? rows - 1 - outRow : outRow;
                for (int c = 0; c < cols; c++)
                {
                    double v = buf[c];
                    if ((hasNodata != 0 && Math.Abs(v - nodata) < 1e-9) || !double.IsFinite(v))
                    {
                        has[srcR, c] = false;
                        values[srcR, c] = 0;
                    }
                    else
                    {
                        has[srcR, c] = true;
                        values[srcR, c] = v;
                        minH = Math.Min(minH, v);
                        maxH = Math.Max(maxH, v);
                    }
                }
            }

            // lower-left corner in map coords
            double originX = gt[0];
            double originY = northUp
                ? gt[3] + gt[5] * (rows - 1) // top + (negative)*… → south
                : gt[3];

            return new HeightGrid
            {
                OriginX = originX,
                OriginY = originY,
                CellSize = cell,
                Columns = cols,
                Rows = rows,
                Values = values,
                HasValue = has,
                MinH = double.IsFinite(minH) ? minH : 0,
                MaxH = double.IsFinite(maxH) ? maxH : 0,
                Source = $"GeoTIFF:{Path.GetFileName(path)}"
            };
        }
        finally
        {
            ds.Dispose();
        }
    }
}
