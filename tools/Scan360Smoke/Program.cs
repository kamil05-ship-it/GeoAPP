using GeoAPP.Models.PointCloud;
using GeoAPP.Services.PointCloud;
using SkiaSharp;

static void Fail(string message)
{
    Console.Error.WriteLine("SCAN360_FAIL: " + message);
    Environment.Exit(1);
}

string tmp = args.Length > 0
    ? args[0]
    : Path.Combine(Path.GetTempPath(), "geoapp-scan360-smoke");
Directory.CreateDirectory(tmp);
string previewDir = args.Length > 1 ? args[1] : Path.Combine(tmp, "preview");
Directory.CreateDirectory(previewDir);

string? scanPath = args.Length > 2 ? args[2] : null;
string? equirectPath = args.Length > 3 ? args[3] : null;

Console.WriteLine($"Scan360 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss} Europe/Warsaw");
Console.WriteLine("tmp=" + tmp);

if (string.IsNullOrWhiteSpace(equirectPath) || !File.Exists(equirectPath))
{
    equirectPath = Path.Combine(tmp, "synthetic-equirect.jpg");
    Panorama360Stitcher.WriteSyntheticEquirectangular(equirectPath);
    Console.WriteLine("equirect=generated " + equirectPath);
}
else
{
    Console.WriteLine("equirect=existing " + equirectPath);
}

if (!ScanPhotoDiscovery.IsLikelyEquirectangular(equirectPath))
    Fail("obraz testowy nie wygląda na equirectangular 2:1");

PointCloudBuffer cloud;
if (!string.IsNullOrWhiteSpace(scanPath) && File.Exists(scanPath))
{
    Console.WriteLine("scan=" + scanPath);
    cloud = await PointCloudLazIo.LoadAsync(scanPath, everyNth: 8, maxPoints: 180_000);
    cloud.ScannerKind = ScannerKind.Tls;
}
else
{
    Console.WriteLine("scan=synthetic TLS");
    cloud = PointCloudBuffer.CreateSynthetic(8_000, kind: ScannerKind.Tls);
    cloud.FillStation(1);
    scanPath = Path.Combine(tmp, "synthetic-scan.las");
}

var discovered = ScanPhotoDiscovery.Discover(scanPath, Path.GetFileNameWithoutExtension(scanPath));
Console.WriteLine("discover: " + discovered.Summary);
if (discovered.HasPhotos && !string.IsNullOrWhiteSpace(scanPath) && scanPath.Contains("Sample", StringComparison.OrdinalIgnoreCase))
    Fail("skan Sample nie powinien mieć zdjęć obok LAS");

if (discovered.HasPhotos)
    Console.WriteLine("UWAGA: przy skanie znaleziono zdjęcia — attach i tak sprawdzam na kopii bez sidecarów.");

// Attach path: scan without photos gets the equirectangular.
var attached = ScanPhotoAttachment.Empty(scanPath ?? "", cloud.Name);
if (attached.HasPhotos)
    Fail("pusty attachment nie powinien mieć zdjęć");
attached.Panorama360Path = equirectPath;
attached.PhotoPaths.Add(equirectPath);
attached.AttachedByUser = true;
if (!attached.HasPhotos || !attached.HasPanorama360)
    Fail("attach nie zapisał zdjęcia 360");
Console.WriteLine("attach: " + attached.Summary);

Console.WriteLine($"cloud count={cloud.Count} HasStation={cloud.HasStation} HasRgb={cloud.HasRgb}");
var color = await PointCloudRgbColorizer.ColorizeTlsFromPanoramaAsync(
    cloud, equirectPath, stationFilter: null,
    manual: new PointCloudRgbColorizer.ManualOrientation { YawRad = 0, PitchRad = 0, RollRad = 0 });
Console.WriteLine(color.Summary);
if (color.ColoredPoints <= 0)
    Fail("koloryzacja z dołączonego 360 nie pokolorowała punktów");

SavePreview(equirectPath, Path.Combine(previewDir, "attached-equirect.jpg"), 1280);

string ringDir = Path.Combine(tmp, "ring7");
var ring = Panorama360Stitcher.ExtractPerspectiveRing(equirectPath, ringDir, count: 7, hfovDeg: 74);
Console.WriteLine($"ring photos={ring.Count}");
if (ring.Count != 7)
    Fail("nie wycięto 7 ujęć z equirectangular");
SavePreview(ring[0], Path.Combine(previewDir, "ring-photo-01.jpg"), 640);

string stitchedPath = Path.Combine(tmp, "stitched-360.jpg");
var stitch = await Panorama360Stitcher.StitchAsync(ring, stitchedPath);
Console.WriteLine(stitch.Summary);
foreach (var line in stitch.LogLines)
    Console.WriteLine("  " + line);
if (!File.Exists(stitchedPath))
    Fail("brak złożonego 360");
if (stitch.Width < stitch.Height * 1.8)
    Fail($"złożony obraz nie jest 2:1 ({stitch.Width}x{stitch.Height})");

SavePreview(stitchedPath, Path.Combine(previewDir, "stitched-360.jpg"), 1280);
SaveSideBySide(equirectPath, stitchedPath, Path.Combine(previewDir, "equirect-vs-stitched.jpg"));

var cloud2 = PointCloudBuffer.CreateSynthetic(4_000, kind: ScannerKind.Tls);
cloud2.FillStation(1);
var color2 = await PointCloudRgbColorizer.ColorizeTlsFromPanoramaAsync(cloud2, stitchedPath, stationFilter: 1);
Console.WriteLine(color2.Summary);
if (color2.ColoredPoints <= 0)
    Fail("koloryzacja ze złożonego 360 nie pokolorowała punktów");

Console.WriteLine("SCAN360_OK");
return 0;

static void SavePreview(string src, string dst, int maxWidth)
{
    using var bmp = SKBitmap.Decode(src) ?? throw new InvalidDataException(src);
    double scale = bmp.Width > maxWidth ? maxWidth / (double)bmp.Width : 1.0;
    int w = Math.Max(1, (int)Math.Round(bmp.Width * scale));
    int h = Math.Max(1, (int)Math.Round(bmp.Height * scale));
    using var resized = bmp.Resize(new SKImageInfo(w, h), new SKSamplingOptions(SKFilterMode.Linear)) ?? bmp;
    using var image = SKImage.FromBitmap(resized);
    using var data = image.Encode(SKEncodedImageFormat.Jpeg, 88);
    File.WriteAllBytes(dst, data.ToArray());
}

static void SaveSideBySide(string leftPath, string rightPath, string dst)
{
    using var left = SKBitmap.Decode(leftPath)!;
    using var right = SKBitmap.Decode(rightPath)!;
    int w = 960;
    int hL = Math.Max(1, (int)Math.Round(left.Height * (w / (double)left.Width)));
    int hR = Math.Max(1, (int)Math.Round(right.Height * (w / (double)right.Width)));
    using var l = left.Resize(new SKImageInfo(w, hL), new SKSamplingOptions(SKFilterMode.Linear))!;
    using var r = right.Resize(new SKImageInfo(w, hR), new SKSamplingOptions(SKFilterMode.Linear))!;
    int h = Math.Max(hL, hR);
    using var canvas = new SKBitmap(w * 2 + 8, h, SKColorType.Rgba8888, SKAlphaType.Opaque);
    canvas.Erase(SKColors.Black);
    using (var c = new SKCanvas(canvas))
    {
        c.DrawBitmap(l, 0, 0);
        c.DrawBitmap(r, w + 8, 0);
    }
    using var image = SKImage.FromBitmap(canvas);
    using var data = image.Encode(SKEncodedImageFormat.Jpeg, 88);
    File.WriteAllBytes(dst, data.ToArray());
}
