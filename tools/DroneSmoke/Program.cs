using System.Globalization;
using System.Text;
using GeoAPP.Models.Drone;
using GeoAPP.Services.Drone;
using SkiaSharp;

static void Log(string m) => Console.WriteLine(m);

Log($"GeoAPP Drones 0.4.0 smoke — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");

// 1) Synthetic demo (no files)
var demo = PhotogrammetryAligner.CreateSyntheticDemo();
Log($"Demo: success={demo.Success} cameras={demo.AlignedPhotoCount} sparse={demo.SparsePointCount}");
if (!demo.Success || demo.SparsePointCount < 100)
    throw new Exception("Demo alignment failed.");

// 2) Generate patterned JPEGs + GNSS CSV → import + Hybrid align
string dir = Path.Combine(Path.GetTempPath(), "geoapp_drone_smoke_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
Directory.CreateDirectory(dir);
Log("Temp: " + dir);

const double lat0 = 52.23;
const double lon0 = 21.01;
double mLat = 111_320.0;
double mLon = 111_320.0 * Math.Cos(lat0 * Math.PI / 180.0);
var csv = new StringBuilder();
csv.AppendLine("filename,lat,lon,alt");

var paths = new List<string>();
for (int i = 0; i < 6; i++)
{
    string name = $"IMG_{i:D3}.jpg";
    string path = Path.Combine(dir, name);
    WritePatternJpeg(path, seed: i);
    paths.Add(path);
    double e = (i % 3) * 20.0;
    double n = (i / 3) * 25.0;
    double lat = lat0 + n / mLat;
    double lon = lon0 + e / mLon;
    csv.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{name},{lat:F8},{lon:F8},{120.0 + i * 0.1:F2}"));
}
string csvPath = Path.Combine(dir, "gnss.csv");
File.WriteAllText(csvPath, csv.ToString());

var photos = await DronePhotoImporter.ImportAsync(paths);
Log($"Import: {photos.Count} · EXIF={photos.Count(p => p.HasExif)} · GNSS(exif)={photos.Count(p => p.HasGnss)}");

var samples = ExternalGnssReader.Load(csvPath);
int applied = ExternalGnssReader.ApplyToPhotos(photos, samples);
Log($"External GNSS applied: {applied}/{photos.Count}");
if (applied < photos.Count)
    throw new Exception("GNSS CSV apply incomplete.");

var align = await PhotogrammetryAligner.AlignAsync(photos);
Log(align.ReportText);
Log($"Align: success={align.Success} method={align.Method} sparse={align.SparsePointCount} pairs={align.MatchedPairCount}");
if (!align.Success || align.AlignedPhotoCount < 2)
    throw new Exception("Hybrid align failed.");

// 3) Session serialize round-trip
var session = DroneFlightSessionStore.FromAlignment("smoke", photos, align);
byte[] bytes = DroneFlightSessionStore.Serialize(session);
var back = DroneFlightSessionStore.Deserialize(bytes);
Log($"Session JSON: {bytes.Length} B · photos={back.Photos.Count} · sparse={back.SparsePoints.Count}");
if (back.Photos.Count != photos.Count)
    throw new Exception("Session round-trip photo count mismatch.");

Log("SMOKE OK");
return;

static void WritePatternJpeg(string path, int seed)
{
    // Shared ground grid projected with a small parallax shift per frame → real matches.
    const int w = 800, h = 600;
    using var bmp = new SKBitmap(w, h);
    using var canvas = new SKCanvas(bmp);
    canvas.Clear(new SKColor(35, 42, 50));
    using var paint = new SKPaint { IsAntialias = false };

    double shiftX = (seed % 3) * 12.0;
    double shiftY = (seed / 3) * 10.0;
    for (int gy = -8; gy <= 8; gy++)
    for (int gx = -10; gx <= 10; gx++)
    {
        double wx = gx * 18.0 - shiftX;
        double wy = gy * 18.0 - shiftY;
        // Simple pinhole nadir: u = f*X/Z + cx
        const double z = 80.0;
        const double f = 520.0;
        float u = (float)(w * 0.5 + f * wx / z);
        float v = (float)(h * 0.5 + f * wy / z);
        if (u < 4 || v < 4 || u >= w - 4 || v >= h - 4) continue;
        byte tone = (byte)(70 + ((gx + 20) * 7 + (gy + 20) * 11) % 140);
        paint.Color = new SKColor(tone, (byte)(tone * 0.85), (byte)(tone * 0.65));
        canvas.DrawCircle(u, v, 5, paint);
        paint.Color = SKColors.White;
        canvas.DrawCircle(u, v, 2, paint);
    }

    using var image = SKImage.FromBitmap(bmp);
    using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
    using var fs = File.OpenWrite(path);
    data.SaveTo(fs);
}
