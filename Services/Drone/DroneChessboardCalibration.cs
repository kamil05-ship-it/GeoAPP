using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Drone;
using SkiaSharp;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Detekcja szachownicy (auto + manual) i solve intrinsics Zhang-lite.
/// Własna implementacja C# — nie kalibracja 1:1.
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
        double noise = 0,
        double rotationDeg = 0)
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

        if (Math.Abs(rotationDeg) > 1e-6)
        {
            canvas.Translate(widthPx * 0.5f, heightPx * 0.5f);
            canvas.RotateDegrees((float)rotationDeg);
            canvas.Translate(-widthPx * 0.5f, -heightPx * 0.5f);
        }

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

    /// <summary>
    /// Auto-detekcja narożników v3: Sobel + polarity + pitch + opcjonalny drobny obrót θ + sub-pixel.
    /// </summary>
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

        // Checker-saddle response: | (TL+BR) − (TR+BL) | on r×r patches — peaks at true corners, not edge midpoints
        const int patchR = 4;
        var saddle = new float[width * height];
        for (int y = patchR + 1; y < height - patchR - 1; y++)
        for (int x = patchR + 1; x < width - patchR - 1; x++)
        {
            if (mag[y * width + x] < 25) continue;
            double tl = 0, tr = 0, bl = 0, br = 0;
            int n = patchR * patchR;
            for (int dy = 0; dy < patchR; dy++)
            for (int dx = 0; dx < patchR; dx++)
            {
                tl += gray[(y - 1 - dy) * width + (x - 1 - dx)];
                tr += gray[(y - 1 - dy) * width + (x + 1 + dx)];
                bl += gray[(y + 1 + dy) * width + (x - 1 - dx)];
                br += gray[(y + 1 + dy) * width + (x + 1 + dx)];
            }
            tl /= n; tr /= n; bl /= n; br /= n;
            saddle[y * width + x] = (float)Math.Abs((tl + br) - (tr + bl));
        }

        var raw = new List<(double X, double Y, float Score)>();
        for (int y = patchR + 2; y < height - patchR - 2; y++)
        for (int x = patchR + 2; x < width - patchR - 2; x++)
        {
            float s = saddle[y * width + x];
            if (s < 40) continue;
            bool isMax = true;
            for (int dy = -2; dy <= 2 && isMax; dy++)
            for (int dx = -2; dx <= 2; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                if (saddle[(y + dy) * width + (x + dx)] > s) { isMax = false; break; }
            }
            if (!isMax) continue;

            float refineX = Refine1D(saddle[y * width + (x - 1)], s, saddle[y * width + (x + 1)]);
            float refineY = Refine1D(saddle[(y - 1) * width + x], s, saddle[(y + 1) * width + x]);
            raw.Add((x + refineX, y + refineY, s));
        }

        int need = innerCornersX * innerCornersY;
        if (raw.Count < need / 2)
            return FailDetect($"Za mało kandydatów narożników ({raw.Count}).");

        raw.Sort((p, q) => q.Score.CompareTo(p.Score));

        static List<(double X, double Y, float Score)> Nms(
            List<(double X, double Y, float Score)> src, double sep, int maxKeep)
        {
            double sep2 = sep * sep;
            var outList = new List<(double X, double Y, float Score)>();
            foreach (var c in src)
            {
                bool keep = true;
                for (int i = 0; i < outList.Count; i++)
                {
                    double dx = outList[i].X - c.X, dy = outList[i].Y - c.Y;
                    if (dx * dx + dy * dy < sep2) { keep = false; break; }
                }
                if (!keep) continue;
                outList.Add(c);
                if (outList.Count >= maxKeep) break;
            }
            return outList;
        }

        // Light NMS then axis-separated pitch histograms (dx with small dy, dy with small dx)
        var light = Nms(raw, sep: 6, maxKeep: 300);
        if (light.Count < need / 2)
            return FailDetect($"Za mało narożników po NMS ({light.Count}).");

        static double HistPeak(List<double> samples, double minV, double maxV, int bins)
        {
            if (samples.Count == 0) return (minV + maxV) * 0.5;
            var hist = new int[bins];
            double step = (maxV - minV) / bins;
            if (step < 1e-6) return samples[samples.Count / 2];
            foreach (double v in samples)
            {
                int b = (int)Math.Clamp((v - minV) / step, 0, bins - 1);
                hist[b]++;
            }
            int bestB = 0;
            for (int i = 1; i < bins; i++)
                if (hist[i] > hist[bestB]) bestB = i;
            return minV + (bestB + 0.5) * step;
        }

        var dxSamples = new List<double>();
        var dySamples = new List<double>();
        int lim = Math.Min(120, light.Count);
        for (int i = 0; i < lim; i++)
        for (int j = i + 1; j < lim; j++)
        {
            double dx = Math.Abs(light[i].X - light[j].X);
            double dy = Math.Abs(light[i].Y - light[j].Y);
            if (dy < 6 && dx > 12 && dx < Math.Min(width, height) * 0.4) dxSamples.Add(dx);
            if (dx < 6 && dy > 12 && dy < Math.Min(width, height) * 0.4) dySamples.Add(dy);
        }

        double pitchX = dxSamples.Count >= 4
            ? HistPeak(dxSamples, 12, Math.Min(width, height) / 3.0, 48)
            : 40;
        double pitchY = dySamples.Count >= 4
            ? HistPeak(dySamples, 12, Math.Min(width, height) / 3.0, 48)
            : pitchX;
        double pitch = 0.5 * (pitchX + pitchY);

        // Under board rotation, axis-aligned dx/dy samples thin out — fall back to NN distances.
        // Prefer median NN (robust) over hist peak which can latch onto board diagonals.
        bool axesWeak = dxSamples.Count < 8 || dySamples.Count < 8
                        || Math.Abs(pitchX - pitchY) > pitch * 0.25
                        || pitch > 70;
        if (axesWeak)
        {
            var nn = new List<double>();
            int limNn = Math.Min(100, light.Count);
            for (int i = 0; i < limNn; i++)
            {
                double best = double.MaxValue;
                for (int j = 0; j < limNn; j++)
                {
                    if (i == j) continue;
                    double ddx = light[i].X - light[j].X, ddy = light[i].Y - light[j].Y;
                    double d = Math.Sqrt(ddx * ddx + ddy * ddy);
                    // nearest neighbour in square-pitch band (avoid long diagonals)
                    if (d >= 14 && d <= 90 && d < best)
                        best = d;
                }
                if (best < double.MaxValue) nn.Add(best);
            }
            if (nn.Count >= 8)
            {
                nn.Sort();
                pitch = nn[nn.Count / 2];
            }
            // Guard: bad pitch makes NMS wipe corners (sep∝pitch).
            pitch = Math.Clamp(pitch, 16, Math.Min(width, height) / 6.0);
        }

        var top = Nms(raw, sep: Math.Max(12, pitch * 0.55), maxKeep: 200);
        if (top.Count < need / 2)
            top = light;

        // Try θ≈0 and denser small rotations; keep best match (v3.1 robustness)
        double[] thetas =
        [
            0,
            -2 * Math.PI / 180, 2 * Math.PI / 180,
            -4 * Math.PI / 180, 4 * Math.PI / 180,
            -6 * Math.PI / 180, 6 * Math.PI / 180,
            -8 * Math.PI / 180, 8 * Math.PI / 180,
            -10 * Math.PI / 180, 10 * Math.PI / 180,
            -11 * Math.PI / 180, 11 * Math.PI / 180,
            -12 * Math.PI / 180, 12 * Math.PI / 180,
            -13 * Math.PI / 180, 13 * Math.PI / 180,
            -14 * Math.PI / 180, 14 * Math.PI / 180,
            -15 * Math.PI / 180, 15 * Math.PI / 180,
            -16 * Math.PI / 180, 16 * Math.PI / 180,
            -18 * Math.PI / 180, 18 * Math.PI / 180
        ];
        // Pitch scale tweaks — also under non-zero θ (rotated boards often mis-estimate pitch).
        double[] pitchScales = [1.0, 0.97, 1.03, 0.94, 1.06, 0.90, 1.10];
        int bestMatched = -1;
        double bestTheta = 0;
        double bestPitch = pitch;
        List<(double U, double V)> bestAccepted = [];

        double cx = top.Take(Math.Min(need, top.Count)).Average(p => p.X);
        double cy = top.Take(Math.Min(need, top.Count)).Average(p => p.Y);

        bool perfect = false;
        foreach (double theta in thetas)
        {
            if (perfect) break;
            foreach (double pScale in pitchScales)
            {
                double usePitch = pitch * pScale;
                double cth = Math.Cos(theta), sth = Math.Sin(theta);
                // two-pass: seed from top centroid, then refine from matched points
                double seedCx = cx, seedCy = cy;
                List<(double U, double V)> accepted = [];
                int matched = 0;
                for (int pass = 0; pass < 2; pass++)
                {
                    double ox = seedCx - ((innerCornersX - 1) * usePitch * 0.5) * cth + ((innerCornersY - 1) * usePitch * 0.5) * sth;
                    double oy = seedCy - ((innerCornersX - 1) * usePitch * 0.5) * sth - ((innerCornersY - 1) * usePitch * 0.5) * cth;
                    accepted = new List<(double U, double V)>(need);
                    var used = new bool[top.Count];
                    matched = 0;
                    double matchRad = usePitch * (pass == 0 ? 0.48 : 0.42);
                    var matchedPts = new List<(double X, double Y)>();

                    for (int iy = 0; iy < innerCornersY; iy++)
                    for (int ix = 0; ix < innerCornersX; ix++)
                    {
                        double tx = ox + ix * usePitch * cth - iy * usePitch * sth;
                        double ty = oy + ix * usePitch * sth + iy * usePitch * cth;
                        int bestIdx = -1;
                        double bestD = matchRad;
                        for (int i = 0; i < top.Count; i++)
                        {
                            if (used[i]) continue;
                            double ddx = top[i].X - tx;
                            double ddy = top[i].Y - ty;
                            double d = Math.Sqrt(ddx * ddx + ddy * ddy);
                            if (d < bestD) { bestD = d; bestIdx = i; }
                        }
                        if (bestIdx < 0)
                        {
                            accepted.Add((tx, ty));
                        }
                        else
                        {
                            used[bestIdx] = true;
                            matched++;
                            accepted.Add((top[bestIdx].X, top[bestIdx].Y));
                            matchedPts.Add((top[bestIdx].X, top[bestIdx].Y));
                        }
                    }

                    if (matchedPts.Count >= need / 3)
                    {
                        seedCx = matchedPts.Average(p => p.X);
                        seedCy = matchedPts.Average(p => p.Y);
                    }
                    else break;
                }

                if (matched > bestMatched)
                {
                    bestMatched = matched;
                    bestTheta = theta;
                    bestPitch = usePitch;
                    bestAccepted = accepted;
                }
                if (matched >= need)
                {
                    perfect = true;
                    break;
                }
            }
        }
        pitch = bestPitch;

        double score = bestMatched / (double)need;
        bool ok = bestMatched >= need * 0.85;
        return new DroneChessboardDetectionResult
        {
            Success = ok,
            Summary = ok
                ? $"Szachownica auto v3.1: {bestMatched}/{need} · pitch≈{pitch.ToString("F1", Inv)} px · θ≈{(bestTheta * 180 / Math.PI).ToString("F1", Inv)}°"
                : $"Słaba detekcja v3.1: {bestMatched}/{need} (pitch≈{pitch.ToString("F1", Inv)} px)",
            InnerCornersX = innerCornersX,
            InnerCornersY = innerCornersY,
            SquareSizeM = squareSizeM,
            CornersPx = bestAccepted,
            FromManualMarks = false,
            DetectionScore = score
        };
    }

    static float Refine1D(float left, float center, float right)
    {
        double denom = left - 2 * center + right;
        if (Math.Abs(denom) < 1e-6) return 0;
        double delta = 0.5 * (left - right) / denom;
        return (float)Math.Clamp(delta, -0.5, 0.5);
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

            // Reprojection residual vs ideal grid fitted by similarity (scale+rot+trans)
            FitSimilarity(view, out double s, out double cth, out double sth, out double tx, out double ty);
            for (int iy = 0; iy < ny; iy++)
            for (int ix = 0; ix < nx; ix++)
            {
                int idx = iy * nx + ix;
                if (idx >= view.CornersPx.Count) continue;
                double ox = ix * sq;
                double oy = iy * sq;
                double pu = s * (cth * ox - sth * oy) + tx;
                double pv = s * (sth * ox + cth * oy) + ty;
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

    /// <summary>2D similarity (Umeyama-lite): object grid → image corners.</summary>
    static void FitSimilarity(
        DroneChessboardDetectionResult view,
        out double s, out double cth, out double sth, out double tx, out double ty)
    {
        int nx = view.InnerCornersX;
        int ny = view.InnerCornersY;
        double sq = view.SquareSizeM > 0 ? view.SquareSizeM : 0.05;
        int n = Math.Min(view.CornersPx.Count, nx * ny);
        if (n < 2)
        {
            s = 1; cth = 1; sth = 0; tx = 0; ty = 0;
            return;
        }

        double mx = 0, my = 0, mu = 0, mv = 0;
        for (int i = 0; i < n; i++)
        {
            int ix = i % nx, iy = i / nx;
            mx += ix * sq; my += iy * sq;
            mu += view.CornersPx[i].U; mv += view.CornersPx[i].V;
        }
        mx /= n; my /= n; mu /= n; mv /= n;

        double sxx = 0, sxy = 0, syx = 0, syy = 0, varObj = 0;
        for (int i = 0; i < n; i++)
        {
            int ix = i % nx, iy = i / nx;
            double ox = ix * sq - mx, oy = iy * sq - my;
            double iu = view.CornersPx[i].U - mu, iv = view.CornersPx[i].V - mv;
            sxx += ox * iu; sxy += ox * iv;
            syx += oy * iu; syy += oy * iv;
            varObj += ox * ox + oy * oy;
        }

        // R from covariance (2D): prefer rotation that maps obj→img
        double a = sxx + syy;
        double b = sxy - syx;
        double norm = Math.Sqrt(a * a + b * b);
        if (norm < 1e-12 || varObj < 1e-12)
        {
            s = 1; cth = 1; sth = 0; tx = mu - mx; ty = mv - my;
            return;
        }
        cth = a / norm;
        sth = b / norm;
        s = norm / varObj;
        tx = mu - s * (cth * mx - sth * my);
        ty = mv - s * (sth * mx + cth * my);
    }

    static DroneChessboardDetectionResult FailDetect(string msg) => new()
    {
        Success = false,
        Summary = msg
    };
}
