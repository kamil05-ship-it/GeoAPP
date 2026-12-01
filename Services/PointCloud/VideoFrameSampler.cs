using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Ekstrakcja klatek z MP4 (ffmpeg jeśli dostępny) lub z katalogu sekwencji obrazów.
/// Używane przez MLS RGB oraz eksperymentalny video→chmura.
/// </summary>
public static class VideoFrameSampler
{
    public sealed class ExtractResult
    {
        public List<SKBitmap> Frames { get; } = new();
        public List<string> LogLines { get; } = new();
        public string Source { get; init; } = "";
    }

    public static async Task<ExtractResult> ExtractFramesAsync(
        string videoOrSequencePath,
        int maxFrames,
        CancellationToken ct = default)
    {
        maxFrames = Math.Clamp(maxFrames, 1, 128);
        var result = new ExtractResult { Source = videoOrSequencePath };

        if (Directory.Exists(videoOrSequencePath))
        {
            result.LogLines.Add("Sekwencja obrazów z katalogu.");
            await LoadImageSequenceAsync(videoOrSequencePath, maxFrames, result, ct).ConfigureAwait(false);
            return result;
        }

        string ext = Path.GetExtension(videoOrSequencePath).ToLowerInvariant();
        if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp")
        {
            var bmp = SKBitmap.Decode(videoOrSequencePath);
            if (bmp is not null)
            {
                result.Frames.Add(bmp);
                result.LogLines.Add("Pojedyncza klatka obrazu.");
            }
            return result;
        }

        // katalog sibling z tą samą nazwą bazową?
        string? ffmpeg = FindFfmpeg();
        if (ffmpeg is null)
        {
            result.LogLines.Add("ffmpeg niedostępny — spróbuj katalogu klatek lub zainstaluj ffmpeg.");
            // spróbuj katalogu obok pliku
            string sibling = Path.Combine(
                Path.GetDirectoryName(videoOrSequencePath) ?? "",
                Path.GetFileNameWithoutExtension(videoOrSequencePath) + "_frames");
            if (Directory.Exists(sibling))
            {
                result.LogLines.Add("Użyto katalogu *_frames obok wideo.");
                await LoadImageSequenceAsync(sibling, maxFrames, result, ct).ConfigureAwait(false);
            }
            return result;
        }

        string tmp = Path.Combine(Path.GetTempPath(), "GeoAPP", "video-frames-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            // fps dobrany tak, by dostać ~maxFrames (przy założeniu ~30 s / nieznany czas — limitujemy liczbą)
            string pattern = Path.Combine(tmp, "frame_%04d.jpg");
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                ArgumentList =
                {
                    "-y", "-i", videoOrSequencePath,
                    "-vf", $"fps=2",
                    "-frames:v", maxFrames.ToString(CultureInfo.InvariantCulture),
                    pattern
                },
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                result.LogLines.Add("Nie uruchomiono ffmpeg.");
                return result;
            }

            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            result.LogLines.Add($"ffmpeg exit={proc.ExitCode}");
            await LoadImageSequenceAsync(tmp, maxFrames, result, ct).ConfigureAwait(false);
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { /* ignore */ }
        }

        return result;
    }

    private static async Task LoadImageSequenceAsync(string dir, int maxFrames, ExtractResult result, CancellationToken ct)
    {
        var files = Directory.EnumerateFiles(dir)
            .Where(f =>
            {
                string e = Path.GetExtension(f).ToLowerInvariant();
                return e is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp";
            })
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Take(maxFrames)
            .ToList();

        foreach (string f in files)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
            var bmp = SKBitmap.Decode(f);
            if (bmp is not null)
                result.Frames.Add(bmp);
        }
        result.LogLines.Add($"Wczytano {result.Frames.Count} klatek z {dir}.");
    }

    private static string? FindFfmpeg()
    {
        foreach (string name in new[] { "ffmpeg", "ffmpeg.exe" })
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = name,
                    ArgumentList = { "-version" },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                if (p is null) continue;
                p.WaitForExit(2000);
                if (p.ExitCode == 0 || p.ExitCode == 1)
                    return name;
            }
            catch
            {
                // try next
            }
        }
        return null;
    }
}
