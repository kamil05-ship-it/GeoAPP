using System;
using System.IO;
using System.Threading;
using GeoAPP.Models.PointCloud;
using LASzip.Net;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Tymczasowe LAZ, gdy chmura nie mieści się w RAM. Pliki są kasowane przy Dispose.
/// </summary>
public sealed class CloudLazSpill : IDisposable
{
    static readonly AsyncLocal<CloudLazSpill?> CurrentLocal = new();

    readonly string _dir;
    bool _disposed;

    public static CloudLazSpill? Current
    {
        get => CurrentLocal.Value;
        set => CurrentLocal.Value = value;
    }

    public string DirectoryPath => _dir;

    CloudLazSpill(string dir) => _dir = dir;

    public static CloudLazSpill Create(string tag)
    {
        string dir = Path.Combine(
            Path.GetTempPath(),
            "geoapp-laz-spill",
            tag + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return new CloudLazSpill(dir);
    }

    public string FramePath(int index) => Path.Combine(_dir, $"frame_{index:D4}.laz");

    public string WindowPath(int index) => Path.Combine(_dir, $"window_{index:D4}.laz");

    public void SaveFrame(int index, PointCloudBuffer cloud) =>
        PointCloudLazIo.SaveLazSync(cloud, FramePath(index), compress: true);

    public PointCloudBuffer LoadFrame(int index) =>
        PointCloudLazIo.LoadSync(FramePath(index), everyNth: 1, maxPoints: 0);

    public void SaveWindow(int index, PointCloudBuffer cloud) =>
        PointCloudLazIo.SaveLazSync(cloud, WindowPath(index), compress: true);

    public PointCloudBuffer LoadWindow(int index) =>
        PointCloudLazIo.LoadSync(WindowPath(index), everyNth: 1, maxPoints: 0);

    /// <summary>
    /// Przed otwarciem: strumieniowo zapisuje tymczasowe LAZ i zwraca podgląd co n-ty punkt.
    /// Pełna chmura nie zostaje w RAM.
    /// </summary>
    public static (PointCloudBuffer Preview, string TileDir, int TileCount) SplitForOpen(
        string path, long pointCount, CancellationToken ct = default)
    {
        var spill = Create("open");
        long budgetPts = Math.Max(250_000, CloudRamBudget.UsableBytes() / CloudRamBudget.BytesPerPoint);
        int tileTarget = (int)Math.Clamp(budgetPts / 4, 250_000, 4_000_000);
        int previewCap = 2_000_000;
        int nth = pointCount > previewCap
            ? (int)Math.Max(1, (pointCount + previewCap - 1) / previewCap)
            : 1;

        var preview = new PointCloudBuffer
        {
            Name = Path.GetFileNameWithoutExtension(path) + "_preview",
            SourcePath = path,
            ScannerKind = ScannerKind.Mls
        };
        var tileCloud = NewTile(0);
        int tile = 0;
        long seen = 0;

        var zip = laszip.create();
        int err = zip.open_reader(path, out _);
        if (err != 0)
            throw new InvalidDataException($"LAZ/LAS open failed: {zip.get_error()}");
        try
        {
            zip.get_number_of_point(out long npoints);
            if (npoints <= 0) npoints = pointCount;
            var coords = new double[3];
            for (long i = 0; i < npoints; i++)
            {
                ct.ThrowIfCancellationRequested();
                err = zip.read_point();
                if (err != 0) break;
                zip.get_coordinates(coords);
                var pt = zip.get_point_pointer();
                double? time = pt.gps_time != 0 ? pt.gps_time : null;
                tileCloud.AddWorldPoint(coords[0], coords[1], coords[2], pt.intensity, time: time);
                if (seen % nth == 0)
                    preview.AddWorldPoint(coords[0], coords[1], coords[2], pt.intensity, time: time);
                seen++;
                if (tileCloud.Count >= tileTarget)
                {
                    tileCloud.Trim();
                    PointCloudLazIo.SaveLazSync(tileCloud, Path.Combine(spill._dir, $"tile_{tile:D4}.laz"), compress: true);
                    tile++;
                    tileCloud = NewTile(tile);
                }
            }
        }
        finally
        {
            zip.close_reader();
        }

        if (tileCloud.Count > 0)
        {
            tileCloud.Trim();
            PointCloudLazIo.SaveLazSync(tileCloud, Path.Combine(spill._dir, $"tile_{tile:D4}.laz"), compress: true);
            tile++;
        }

        preview.Trim();
        spill._disposed = true;
        return (preview, spill._dir, tile);
    }

    static PointCloudBuffer NewTile(int index) => new()
    {
        Name = $"tile_{index:D4}",
        ScannerKind = ScannerKind.Mls
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (ReferenceEquals(Current, this))
            Current = null;
        try
        {
            if (Directory.Exists(_dir))
                Directory.Delete(_dir, recursive: true);
        }
        catch
        {
            // temp cleanup is best-effort
        }
    }
}
