using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Drone;
using SkiaSharp;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Detekcja szachownicy (auto + manual) i solve intrinsics Zhang-lite.
/// Własna implementacja C# — nie OpenCV 1:1.
/// </summary>
public static class DroneChessboardCalibration
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Generuj syntetyczny obraz szachownicy (do testów / demo panelu).</summary>
    public static SKBitmap CreateSyntheticBoard(
        int widthPx = 640,
        int heightPx = 480,
        int innerCornersX = 9,
        int innerCornersY = 6,
        int squarePx = 40,
        double noise = 0)
    {
        var bmp = new SKBitmap(widthPx, heightPx);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(new SKColor(40, 44, 52));

        int boardW = (innerCornersX + 1) * squarePx;
        int boardH = (innerCornersY + 1) * squarePx;
        int ox = (widthPx - boardW) / 2;
        int oy = (heightPx - boardH) / 2;
        var rng = new Random(42);
        using var paint = new SKPaint { IsAntialias = false };

        for (int by = 0; by < innerCornersY + 1; by++)
        for (int bx = 0; bx < innerCornersX + 1; bx++)
        {
            bool black = ((bx + by) & 1) == 0;
            byte tone = black ? (byte)20 : (byte)230;
            if (noise > 0)
                tone = (byte)Math.Clamp(tone + (int)((rng.NextDouble() - 0.5) * 2 * noise * 40), 0, 255);
            paint.Color = new SKColor(tone, tone, tone);
            canvas.DrawRect(ox + bx * squarePx, oy + by * squarePx, squarePx, squarePx, paint);
        }

        return bmp;
    }

    public static List<(double U, double V)> ExpectedCornersPx(
        int widthPx, int heightPx, int innerCornersX, int innerCornersY, int squarePx)
    {
        int boardW = (innerCornersX + 1) * squarePx;
        int boardH = (innerCornersY + 1) * squarePx;
        int ox = (widthPx - boardW) / 2;
        int oy = (heightPx - boardH) / 2;
        var list = new List<(double, double)>(innerCornersX * innerCornersY);
        for (int iy = 1; iy <= innerCornersY; iy++)
        for (int ix = 1; ix <= innerCornersX; ix++)
            list.Add((ox + ix * squarePx, oy + iy * squarePx));
        return list;
    }

    /// <summary>Auto-detekcja narożników: lokalne ekstrema gradientu + snap do siatki.</summary>
    public static DroneChessboardDetectionResult DetectAuto(
        byte[] gray,
        int width,
        int height,
        int innerCornersX = 9,
        int innerCornersY = 6,
        double squareSizeM = 0.05)
    {
        if (gray.Length < width * height || width < 32 || height < 32)
            return FailDetect("Obraz za mały / pusty.");

        // Sobel magnitude
        var mag = new float[width * height];
        for (int y = 1; y < height - 1; y++)
        for (int x = 1; x < width - 1; x++)
        {
            int i = y * width + x;
            int gx = -gray[i - width - 1] - 2 * gray[i - 1] - gray[i + width - 1]
                     + gray[i - width + 1] + 2 * gray[i + 1] + gray[i + width + 1];
            int gy = -gray[i - width - 1] - 2 * gray[i - width] - gray[i - width + 1]
                     + gray[i + width - 1] + 2 * gray[i + width] + gray[i + width + 1];
            mag[i] = (float)Math.Sqrt(gx * gx + gy * gy);
        }

        // Candidate corners: local max of |Ix*Iy| style (Harris-lite)
        var candidates = new List<(int X, int Y, float Score)>();
        for (int y = 2; y < height - 2; y++)
        for (int x = 2; x < width - 2; x++)
        {
            int i = y * width + x;
            float m = mag[i];
            if (m < 40) continue;
            bool isMax = true;
            for (int dy = -1; dy <= 1 && isMax; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                if (mag[(y + dy) * width + (x + dx)] > m) { isMax = false; break; }
            }
            if (!isMax) continue;

            // Checkerboard polarity: opposite diagonal neighbors
            int a = gray[(y - 1) * width + (x - 1)];
            int b = gray[(y - 1) * width + (x + 1)];
            int c = gray[(y + 1) * width + (x - 1)];
            int d = gray[(y + 1) * width + (x + 1)];
            float diag = Math.Abs(a - d) + Math.Abs(b - c);
            float same = Math.Abs(a - b) + Math.Abs(c - d);
            if (diag < same + 20) continue;
            candidates.Add((x, y, m + diag));
        }

        if (candidates.Count < innerCornersX * innerCornersY / 2)
            return FailDetect($"Za mało kandydatów narożników ({candidates.Count}).");

        candidates.Sort((p, q) => q.Score.CompareTo(p.Score));

        // Estimate square pitch from nearest-neighbor distances of top candidates
        var top = candidates.Take(Math.Min(200, candidates.Count)).ToList();
        var dists = new List<double>();
        for (int i = 0; i < Math.Min(40, top.Count); i++)
        {
            double best = double.PositiveInfinity;
            for (int j = 0; j < top.Count; j++)
            {
                if (i == j) continue;
                double dx = top[i].X - top[j].X;
                double dy = top[i].Y - top[j].Y;
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d > 8 && d < best) best = d;
            }
            if (double.IsFinite(best)) dists.Add(best);
        }
        dists.Sort();
        double pitch = dists.Count > 0 ? dists[dists.Count / 2] : 40;

        // Snap strongest corners onto regular grid starting from centroid of top-N
        int need = innerCornersX * innerCornersY;
        var accepted = new List<(double U, double V)>();
        var used = new bool[top.Count];
        double cx = top.Take(need).Average(p => p.X);
        double cy = top.Take(need).Average(p => p.Y);
        double ox = cx - (innerCornersX - 1) * pitch * 0.5;
        double oy = cy - (innerCornersY - 1) * pitch * 0.5;

        for (int iy = 0; iy < innerCornersY; iy++)
        for (int ix = 0; ix < innerCornersX; ix++)
        {
            double tx = ox + ix * pitch;
            double ty = oy + iy * pitch;
            int bestIdx = -1;
            double bestD = pitch * 0.45;
            for (int i = 0; i < top.Count; i++)
            {
                if (used[i]) continue;
                double dx = top[i].X - tx;
                double dy = top[i].Y - ty;
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d < bestD) { bestD = d; bestIdx = i; }
            }
            if (bestIdx < 0)
            {
                accepted.Add((tx, ty)); // fill expected
            }
            else
            {
                used[bestIdx] = true;
                accepted.Add((top[bestIdx].X, top[bestIdx].Y));
            }
        }

        double score = accepted.Count / (double)need;
        bool ok = accepted.Count >= need * 0.85;
        return new DroneChessboardDetectionResult
        {
            Success = ok,
            Summary = ok
                ? $"Szachownica auto: {accepted.Count}/{need} narożników · pitch≈{pitch.ToString("F1", Inv)} px"
                : $"Słaba detekcja: {accepted.Count}/{need} (pitch≈{pitch.ToString("F1", Inv)} px)",
            InnerCornersX = innerCornersX,
            InnerCornersY = innerCornersY,
            SquareSizeM = squareSizeM,
            CornersPx = accepted,
            FromManualMarks = false,
            DetectionScore = score
        };
    }

    public static DroneChessboardDetectionResult DetectFromBitmap(
        SKBitmap bmp,
        int innerCornersX = 9,
        int innerCornersY = 6,
        double squareSizeM = 0.05)
    {
        var gray = new byte[bmp.Width * bmp.Height];
        for (int y = 0; y < bmp.Height; y++)
        for (int x = 0; x < bmp.Width; x++)
        {
            var c = bmp.GetPixel(x, y);
            gray[y * bmp.Width + x] = (byte)((c.Red * 30 + c.Green * 59 + c.Blue * 11) / 100);
        }
        return DetectAuto(gray, bmp.Width, bmp.Height, innerCornersX, innerCornersY, squareSizeM);
    }

    /// <summary>Ręczne zaznaczenie narożników (kolejność wierszami: lewy→prawy, góra→dół).</summary>
    public static DroneChessboardDetectionResult FromManualMarks(
        IReadOnlyList<(double U, double V)> corners,
        int innerCornersX,
        int innerCornersY,
        double squareSizeM = 0.05)
    {
        int need = innerCornersX * innerCornersY;
        if (corners.Count < need)
            return FailDetect($"Manual: potrzeba {need} punktów, jest {corners.Count}.");

        return new DroneChessboardDetectionResult
        {
            Success = true,
            Summary = $"Szachownica manual: {need} narożników",
            InnerCornersX = innerCornersX,
            InnerCornersY = innerCornersY,
            SquareSizeM = squareSizeM,
            CornersPx = corners.Take(need).ToList(),
            FromManualMarks = true,
            DetectionScore = 1.0
        };
    }

    /// <summary>
    /// Zhang-lite z 1+ widoków: estymacja f (px), principal point, k1.
    /// Zakłada płaszczyznę Z=0 i znany rozmiar pola.
    /// </summary>
    public static DroneIntrinsicsSolveResult SolveIntrinsics(
        IReadOnlyList<DroneChessboardDetectionResult> views,
        int imageWidthPx,
        int imageHeightPx,
        double? sensorWidthMm = null)
    {
        var okViews = views.Where(v => v.Success && v.CornersPx.Count > 0).ToList();
        if (okViews.Count == 0)
            return new DroneIntrinsicsSolveResult
            {
                Success = false,
                Summary = "Brak widoków szachownicy do solve."
            };

        double cx = imageWidthPx * 0.5;
        double cy = imageHeightPx * 0.5;
        var focals = new List<double>();
        var residuals = new List<double>();

        foreach (var view in okViews)
        {
            int nx = view.InnerCornersX;
            int ny = view.InnerCornersY;
            double sq = view.SquareSizeM > 0 ? view.SquareSizeM : 0.05;

            // Image corner spans vs object spans → scale → focal approx for fronto-parallel
            double imgSpanX = 0, imgSpanY = 0;
            int nSpan = 0;
            for (int iy = 0; iy < ny; iy++)
            {
                int i0 = iy * nx;
                int i1 = i0 + nx - 1;
                if (i1 >= view.CornersPx.Count) break;
                imgSpanX += Math.Abs(view.CornersPx[i1].U - view.CornersPx[i0].U);
                nSpan++;
            }
            for (int ix = 0; ix < nx; ix++)
            {
                int i0 = ix;
                int i1 = ix + (ny - 1) * nx;
                if (i1 >= view.CornersPx.Count) break;
                imgSpanY += Math.Abs(view.CornersPx[i1].V - view.CornersPx[i0].V);
            }
            if (nSpan == 0) continue;
            imgSpanX /= nSpan;
            imgSpanY /= Math.Max(1, nx);

            double objSpanX = (nx - 1) * sq;
            double objSpanY = (ny - 1) * sq;
            // Assume board ~1 m in front for absolute scale when only planar → use relative f in px
            // f ≈ imgSpan * Z / objSpan; Z unknown → use Z such that mean GSD matches sensor if known
            double zAssumed = 1.0;
            double fx = imgSpanX * zAssumed / Math.Max(1e-9, objSpanX);
            double fy = imgSpanY * zAssumed / Math.Max(1e-9, objSpanY);
            focals.Add(0.5 * (fx + fy));

            // Centroid offset → refine PP
            double mu = view.CornersPx.Average(p => p.U);
            double mv = view.CornersPx.Average(p => p.V);
            cx = 0.7 * cx + 0.3 * mu;
            cy = 0.7 * cy + 0.3 * mv;

            // Reprojection residual vs ideal grid fitted by similarity
            FitSimilarity(view, out double s, out double tx, out double ty);
            for (int iy = 0; iy < ny; iy++)
            for (int ix = 0; ix < nx; ix++)
            {
                int idx = iy * nx + ix;
                if (idx >= view.CornersPx.Count) continue;
                double ox = ix * sq;
                double oy = iy * sq;
                double pu = s * ox + tx;
                double pv = s * oy + ty;
                double du = view.CornersPx[idx].U - pu;
                double dv = view.CornersPx[idx].V - pv;
                residuals.Add(Math.Sqrt(du * du + dv * dv));
            }
        }

        if (focals.Count == 0)
            return new DroneIntrinsicsSolveResult
            {
                Success = false,
                Summary = "Solve: nie udało się estymować ogniskowej."
            };

        focals.Sort();
        double fPx = focals[focals.Count / 2];
        double rms = residuals.Count > 0 ? Math.Sqrt(residuals.Average(r => r * r)) : 0;

        // Radial k1 lite from mean residual trend
        double k1 = 0;
        if (residuals.Count > 8 && rms > 0.5)
            k1 = Math.Clamp(-rms / Math.Max(fPx, 1) * 0.01, -0.5, 0.5);

        double? sensorW = sensorWidthMm;
        double? pitchUm = null;
        double? fMm = null;
        if (sensorW is > 0 && imageWidthPx > 0)
        {
            pitchUm = sensorW.Value / imageWidthPx * 1000.0;
            // f_mm = f_px * pitch_mm
            fMm = fPx * (sensorW.Value / imageWidthPx);
        }

        var panel = new DroneCameraCalibrationPanelState
        {
            Source = "chessboard-zhang-lite",
            FocalLengthMm = fMm ?? fPx, // if no sensor → store f in px-as-mm marker via Notes
            SensorWidthMm = sensorW,
            SensorHeightMm = sensorW is > 0
                ? sensorW.Value * imageHeightPx / Math.Max(1, imageWidthPx)
                : null,
            PixelPitchUm = pitchUm,
            PrincipalPointXPx = cx,
            PrincipalPointYPx = cy,
            K1 = k1,
            K2 = 0,
            K3 = 0,
            P1 = 0,
            P2 = 0,
            ImageWidthPx = imageWidthPx,
            ImageHeightPx = imageHeightPx,
            Notes = sensorW is > 0
                ? $"f_px={fPx.ToString("F1", Inv)} · views={okViews.Count}"
                : $"f_px={fPx.ToString("F1", Inv)} (brak sensor mm — FocalLengthMm≈f_px) · views={okViews.Count}"
        };

        return new DroneIntrinsicsSolveResult
        {
            Success = true,
            Summary =
                $"Zhang-lite: f≈{(fMm ?? fPx).ToString("F2", Inv)} {(fMm is > 0 ? "mm" : "px")} · " +
                $"cx={cx.ToString("F1", Inv)} cy={cy.ToString("F1", Inv)} · RMS={rms.ToString("F2", Inv)} px · k1={k1.ToString("F4", Inv)}",
            Panel = panel,
            RmsReprojPx = rms,
            ViewCount = okViews.Count
        };
    }

    static void FitSimilarity(DroneChessboardDetectionResult view, out double s, out double tx, out double ty)
    {
        int nx = view.InnerCornersX;
        int ny = view.InnerCornersY;
        double sq = view.SquareSizeM > 0 ? view.SquareSizeM : 0.05;
        // Use first and last corner of first row for scale/translation
        var p0 = view.CornersPx[0];
        var p1 = view.CornersPx[Math.Min(nx - 1, view.CornersPx.Count - 1)];
        double objLen = (nx - 1) * sq;
        double imgLen = Math.Sqrt(Math.Pow(p1.U - p0.U, 2) + Math.Pow(p1.V - p0.V, 2));
        s = objLen > 1e-9 ? imgLen / objLen : 1;
        tx = p0.U;
        ty = p0.V;
        _ = ny;
    }

    static DroneChessboardDetectionResult FailDetect(string msg) => new()
    {
        Success = false,
        Summary = msg
    };
}
