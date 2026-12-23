using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PublicationQa;

public static class PhotogrammetryProductQa
{
    public static string AlignmentHonestyReport(
        DroneAlignmentResult align, string cameraParamSource, bool bundleAdjustmentRan)
    {
        int weak = align.Cameras.Count(c => c.Aligned && (c.MatchCount < 3 || c.ResidualPx > 2.5));
        var sb = new StringBuilder();
        sb.AppendLine("Raport wyrównania:");
        sb.AppendLine($"kompletność {align.AlignedPhotoCount}/{align.PhotoCount} ({align.CoverageRatio:P0})");
        sb.AppendLine($"słabe kamery: {weak}");
        sb.AppendLine($"źródło parametrów kamery: {cameraParamSource}");
        sb.AppendLine(bundleAdjustmentRan
            ? "wiązka: tak"
            : "wiązka: nie — GNSS+match, bez BA (reszty par ≠ reszty wiązki)");
        sb.AppendLine($"średnia reszta px={align.MeanResidualPx:F2}");
        return sb.ToString();
    }

    public static bool DenseAllowed(DroneAlignmentResult? align, out string reason)
    {
        if (align is null || !align.Success)
        {
            reason = "Dense zablokowany: brak wyrównania.";
            return false;
        }
        if (align.CoverageRatio < 0.6 || align.AlignedPhotoCount < 2)
        {
            reason = $"Dense zablokowany: kompletność {align.CoverageRatio:P0} / kamery {align.AlignedPhotoCount}.";
            return false;
        }
        int weak = align.Cameras.Count(c => !c.Aligned || c.MatchCount < 2);
        if (weak > align.PhotoCount / 2)
        {
            reason = $"Dense zablokowany: za dużo słabych kamer ({weak}).";
            return false;
        }
        reason = "Wyrównanie zweryfikowane — dense dozwolony.";
        return true;
    }

    public static string CameraSourcePrefer(bool chessboard, bool calibFile, bool exif) =>
        chessboard ? "szachownica" : calibFile ? "plik kalibracji" : exif ? "EXIF (start, nie wynik)" : "nieznane";

    public static string EdgeCheckPointNote(IReadOnlyList<DroneGcp> gcps, double minX, double maxX, double minY, double maxY)
    {
        int edge = 0, check = 0;
        double mx = 0.5 * (minX + maxX), my = 0.5 * (minY + maxY);
        double rx = 0.35 * (maxX - minX), ry = 0.35 * (maxY - minY);
        foreach (var g in gcps)
        {
            if (!g.IsCheckPoint) continue;
            check++;
            if (Math.Abs(g.GeoX - mx) > rx || Math.Abs(g.GeoY - my) > ry) edge++;
        }
        return $"Check points: {check}, w tym poza środkiem nalotu: {edge}.";
    }

    public static int RejectWeakDenseViews(IList<int> viewCounts, int minViews = 2)
    {
        int dropped = 0;
        for (int i = viewCounts.Count - 1; i >= 0; i--)
        {
            if (viewCounts[i] < minViews)
            {
                viewCounts.RemoveAt(i);
                dropped++;
            }
        }
        return dropped;
    }

    public static string DenseMethodLabel(bool sgmMvs) =>
        sgmMvs ? "SGM/MVS" : "MVS-lite (siatka wysokości + zgodność zdjęć; nie SGM i nie mapy głębokości).";

    public static string GcpInBundleHonesty(bool gcpInBa) =>
        gcpInBa
            ? "GCP w wiązce."
            : "GCP: Umeyama po wyrównaniu (sztywne osadzenie), nie wagi GCP w BA.";

    public static string GeometryNotTextureNote() =>
        "Kontrola geometrii: GCP / niezależny pomiar. Teksturowana siatka nie dowodzi kształtu.";

    public static string OrdinaryOrthoLabel() =>
        "ortofoto zwykłe (najbliższa kamera, bez testu widoczności) — nie true-ortho";

    public static string DsmProductCard(
        int gcp, int check, string georef, string flight, string dense, string dtmFilter) =>
        $"Karta DSM/DTM: GCP={gcp}, check={check}, georef={georef}, lot={flight}, dense={dense}, filtr DTM={dtmFilter}.";

    public static string DtmApproxDsmWarning(HeightGrid dsm, HeightGrid dtm)
    {
        double acc = 0;
        int n = 0;
        int rows = Math.Min(dsm.Rows, dtm.Rows), cols = Math.Min(dsm.Columns, dtm.Columns);
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (!dsm.HasValue[r, c] || !dtm.HasValue[r, c]) continue;
            acc += Math.Abs(dsm.Values[r, c] - dtm.Values[r, c]);
            n++;
        }
        double mean = n > 0 ? acc / n : 0;
        return mean < 0.08
            ? $"Ostrzeżenie: DTM≈DSM (średnie |ΔH|={mean:F3} m). Jawna decyzja filtra gruntu."
            : $"DTM≠DSM (średnie |ΔH|={mean:F3} m). Filtr gruntu zadziałał.";
    }

    public static bool IsOccluded(HeightGrid dsm, double camX, double camY, double camZ, double x, double y, double z)
    {
        int steps = 24;
        for (int s = 1; s < steps; s++)
        {
            double u = s / (double)steps;
            double px = camX + (x - camX) * u;
            double py = camY + (y - camY) * u;
            double pz = camZ + (z - camZ) * u;
            if (!dsm.TrySample(px, py, out double h)) continue;
            if (h > pz + 0.15) return true;
        }
        return false;
    }

    public static int TrueOrthoFillCount(
        HeightGrid dsm,
        IReadOnlyList<(double x, double y, double z)> cameras,
        out int occluded)
    {
        occluded = 0;
        int filled = 0;
        if (cameras.Count == 0) return 0;
        for (int r = 0; r < dsm.Rows; r += Math.Max(1, dsm.Rows / 16))
        for (int c = 0; c < dsm.Columns; c += Math.Max(1, dsm.Columns / 16))
        {
            if (!dsm.HasValue[r, c]) continue;
            double x = dsm.OriginX + c * dsm.CellSize;
            double y = dsm.OriginY + r * dsm.CellSize;
            double z = dsm.Values[r, c];
            bool anyVisible = false;
            foreach (var cam in cameras)
            {
                if (!IsOccluded(dsm, cam.x, cam.y, cam.z, x, y, z))
                {
                    anyVisible = true;
                    break;
                }
            }
            if (!anyVisible) occluded++;
            else filled++;
        }
        return filled;
    }

    /// <summary>
    /// True-ortho: komórki zasłonięte dla pierwszej kamery uzupełniane z innej kamery,
    /// jeśli test widoczności na DSM to dopuszcza.
    /// </summary>
    public static int TrueOrthoFillFromAlternate(
        HeightGrid dsm,
        (double x, double y, double z) primary,
        IReadOnlyList<(double x, double y, double z)> alternates,
        out int occludedPrimary,
        out int filledFromAlternate)
    {
        occludedPrimary = 0;
        filledFromAlternate = 0;
        int filled = 0;
        for (int r = 0; r < dsm.Rows; r++)
        for (int c = 0; c < dsm.Columns; c++)
        {
            if (!dsm.HasValue[r, c]) continue;
            double x = dsm.OriginX + c * dsm.CellSize;
            double y = dsm.OriginY + r * dsm.CellSize;
            double z = dsm.Values[r, c];
            if (!IsOccluded(dsm, primary.x, primary.y, primary.z, x, y, z))
            {
                filled++;
                continue;
            }
            occludedPrimary++;
            bool alt = false;
            foreach (var cam in alternates)
            {
                if (!IsOccluded(dsm, cam.x, cam.y, cam.z, x, y, z))
                {
                    alt = true;
                    break;
                }
            }
            if (alt)
            {
                filledFromAlternate++;
                filled++;
            }
        }
        return filled;
    }

    public static string MeshQa(double sectionDeltaM, double normalChangeDeg) =>
        $"QA siatki: przekrój vs chmura Δ={sectionDeltaM:F3} m; zmiana normalnych {normalChangeDeg:F1}°.";

    public static string OrthoFrameManifest() => "Manifest: rama ortofoto = SfM (nie szybka mozaika).";

    public static string RasterAfterSharpLidarNote() =>
        "Produkty rastrowe po ostrej chmurze lidarowej, jeśli źródłem jest MLS. Nalot zdjęciowy idzie własnym torem i nie naprawia remeshu.";
}
