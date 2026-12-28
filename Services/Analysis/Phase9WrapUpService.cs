using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Modeling;

namespace GeoAPP.Services.Analysis;

/// <summary>
/// Krok 9 wrap-up — pozostałe luki P1 z GIS/fotogrametria/BIM/mapa
/// po Fazach 6–8 (własne C#, nie port).
/// </summary>
public static class Phase9WrapUpService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct ClashHit(
        string AId, string AName, string BId, string BName,
        string Kind, double OverlapAreaOrCount, string Note);

    public readonly record struct ClashReport(
        IReadOnlyList<ClashHit> Hits, string Summary);

    public readonly record struct StockpileResult(
        SurfaceVolumeService.VolumeReport Volume,
        double BaseLevel, string Mode, string Summary);

    public readonly record struct PadResult(
        SurfaceVolumeService.VolumeReport CutFill,
        double PadElevation, double AreaM2, string Summary);

    public readonly record struct MeshLodResult(
        SurfaceModel Model, string Preset, double KeepRatio, string Summary);

    public readonly record struct AtlasPage(
        string Name, double MinX, double MinY, double MaxX, double MaxY);

    public readonly record struct AtlasResult(
        IReadOnlyList<AtlasPage> Pages, string Summary);

    /// <summary>Clash solid↔solid (AABB footprint overlap) — wrap-up #40.</summary>
    public static ClashReport ClashSolids(BimLiteModel model, double minOverlapM2 = 0.01)
    {
        var hits = new List<ClashHit>();
        var solids = model.Solids;
        for (int i = 0; i < solids.Count; i++)
        for (int j = i + 1; j < solids.Count; j++)
        {
            var a = solids[i];
            var b = solids[j];
            if (!ZOverlap(a, b)) continue;
            double area = FootprintOverlapArea(a.Footprint, b.Footprint);
            if (area < minOverlapM2) continue;
            hits.Add(new ClashHit(a.Id, a.Name, b.Id, b.Name, "solid-solid", area,
                $"overlap≈{area.ToString("F2", Inv)} m² · Z∩"));
        }

        string summary = hits.Count == 0
            ? "Clash solids: brak kolizji"
            : $"Clash solids: {hits.Count} par (min {minOverlapM2.ToString("F2", Inv)} m²)";
        return new ClashReport(hits, summary);
    }

    /// <summary>Clash chmura vs bryły (punkty w footprint + Z) — wrap-up #41.</summary>
    public static ClashReport ClashCloudVsSolids(
        PointCloudBuffer cloud, BimLiteModel model, int maxSamples = 20_000, int minHits = 3)
    {
        var hits = new List<ClashHit>();
        if (cloud.Count == 0 || model.Solids.Count == 0)
            return new ClashReport(hits, "Clash cloud: brak danych");

        int step = Math.Max(1, cloud.Count / Math.Max(1, maxSamples));
        foreach (var solid in model.Solids)
        {
            if (solid.Footprint.Count < 3) continue;
            int inside = 0;
            for (int i = 0; i < cloud.Count; i += step)
            {
                double x = cloud.OriginX + cloud.X[i];
                double y = cloud.OriginY + cloud.Y[i];
                double z = cloud.OriginZ + cloud.Z[i];
                if (z < solid.BottomZ || z > solid.TopZ) continue;
                if (PointInPolygon(x, y, solid.Footprint)) inside++;
            }

            if (inside >= minHits)
            {
                hits.Add(new ClashHit(cloud.Name ?? "cloud", "cloud", solid.Id, solid.Name,
                    "cloud-solid", inside, $"pkt w bryle≈{inside} (subsample)"));
            }
        }

        string summary = hits.Count == 0
            ? "Clash cloud↔solid: brak"
            : $"Clash cloud↔solid: {hits.Count} brył z ≥{minHits} pkt";
        return new ClashReport(hits, summary);
    }

    /// <summary>Stockpile wizard — wrap-up #37 (base = min / mean / fixed).</summary>
    public static StockpileResult StockpileVolume(HeightGrid dem, string baseMode = "min", double? fixedBase = null)
    {
        double baseLevel = baseMode.ToLowerInvariant() switch
        {
            "mean" or "avg" => MeanValid(dem),
            "fixed" when fixedBase is not null => fixedBase.Value,
            _ => MinValid(dem)
        };
        var vol = SurfaceVolumeService.Compute(dem, baseLevel);
        string summary = $"Stockpile ({baseMode}, H₀={baseLevel.ToString("F3", Inv)}): {vol.Summary}";
        return new StockpileResult(vol, baseLevel, baseMode, summary);
    }

    /// <summary>Building pad / cut-fill — wrap-up #44.</summary>
    public static PadResult BuildingPadCutFill(HeightGrid dem, IReadOnlyList<MapVertex> padPolygon, double padElevation)
    {
        if (padPolygon.Count < 3) throw new ArgumentException("Pad wymaga poligonu ≥3 wierzchołków.");
        var masked = MaskDemToPolygon(dem, padPolygon);
        var vol = SurfaceVolumeService.Compute(masked, padElevation);
        double area = PlanarPolygonArea(padPolygon);
        string summary =
            $"Pad Z={padElevation.ToString("F3", Inv)} P≈{area.ToString("F1", Inv)} m² · " +
            $"wykop={vol.VolumeBelowM3.ToString("F2", Inv)} nasyp={vol.VolumeAboveM3.ToString("F2", Inv)} m³";
        return new PadResult(vol, padElevation, area, summary);
    }

    /// <summary>Mesh LOD presets — wrap-up #32.</summary>
    public static MeshLodResult ApplyMeshLodPreset(SurfaceModel source, string preset)
    {
        double keep = preset.Trim().ToLowerInvariant() switch
        {
            "high" or "hi" => 0.85,
            "medium" or "med" => 0.50,
            "low" or "preview" => 0.20,
            _ => 0.50
        };
        var model = TinSurfaceBuilder.Decimate(source, keep, $"{source.Name} [{preset}]");
        string summary = $"Mesh LOD '{preset}' keep={keep:P0}: {source.Triangles.Count} → {model.Triangles.Count} tris";
        return new MeshLodResult(model, preset, keep, summary);
    }

    /// <summary>Contours from DEM one-shot — wrap-up #31.</summary>
    public static ContourService.ContourResult ContoursFromDsm(
        HeightGrid dem, double interval, string resultLayerId)
    {
        if (interval <= 0) throw new ArgumentOutOfRangeException(nameof(interval));
        return ContourService.GenerateFromGrid(dem, resultLayerId, interval);
    }

    /// <summary>Ortho color balance lite (histogram stretch per band) — wrap-up #35.</summary>
    public static byte[] OrthoColorBalanceRgb(byte[] rgbaOrRgb, int width, int height, bool hasAlpha = true)
    {
        if (width < 1 || height < 1) throw new ArgumentException("Zły rozmiar obrazu.");
        int bpp = hasAlpha ? 4 : 3;
        if (rgbaOrRgb.Length < width * height * bpp)
            throw new ArgumentException("Bufor obrazu za krótki.");

        int n = width * height;
        var r = new byte[n];
        var g = new byte[n];
        var b = new byte[n];
        for (int i = 0; i < n; i++)
        {
            int o = i * bpp;
            r[i] = rgbaOrRgb[o];
            g[i] = rgbaOrRgb[o + 1];
            b[i] = rgbaOrRgb[o + 2];
        }

        StretchInPlace(r);
        StretchInPlace(g);
        StretchInPlace(b);

        var outBuf = new byte[rgbaOrRgb.Length];
        for (int i = 0; i < n; i++)
        {
            int o = i * bpp;
            outBuf[o] = r[i];
            outBuf[o + 1] = g[i];
            outBuf[o + 2] = b[i];
            if (hasAlpha) outBuf[o + 3] = rgbaOrRgb[o + 3];
        }

        return outBuf;
    }

    /// <summary>Dense confidence / density filter — wrap-up #29.</summary>
    public static PointCloudBuffer FilterByLocalDensity(
        PointCloudBuffer src, double cellMeters, int minNeighbors, string? name = null)
    {
        if (cellMeters <= 0) throw new ArgumentOutOfRangeException(nameof(cellMeters));
        var counts = new Dictionary<(int, int), int>();
        double ox = src.OriginX, oy = src.OriginY;
        for (int i = 0; i < src.Count; i++)
        {
            int cx = (int)Math.Floor((ox + src.X[i]) / cellMeters);
            int cy = (int)Math.Floor((oy + src.Y[i]) / cellMeters);
            var key = (cx, cy);
            counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
        }

        var dst = new PointCloudBuffer
        {
            Name = name ?? (src.Name + " [density≥" + minNeighbors + "]"),
            ScannerKind = src.ScannerKind
        };
        dst.SetOrigin(src.OriginX, src.OriginY, src.OriginZ);
        for (int i = 0; i < src.Count; i++)
        {
            int cx = (int)Math.Floor((ox + src.X[i]) / cellMeters);
            int cy = (int)Math.Floor((oy + src.Y[i]) / cellMeters);
            if (counts[(cx, cy)] < minNeighbors) continue;
            float intensity = src.HasIntensity && i < src.Intensity.Length ? src.Intensity[i] : 0;
            byte rr = src.HasRgb && i < src.R.Length ? src.R[i] : (byte)128;
            byte gg = src.HasRgb && i < src.G.Length ? src.G[i] : (byte)128;
            byte bb = src.HasRgb && i < src.B.Length ? src.B[i] : (byte)128;
            dst.AddWorldPoint(
                ox + src.X[i], oy + src.Y[i], src.OriginZ + src.Z[i],
                intensity, rr, gg, bb,
                src.HasTime ? src.Time![i] : null,
                src.HasClassification ? src.Classification[i] : null);
        }

        return dst;
    }

    /// <summary>sparse model cameras.txt + images.txt lite — wrap-up #36.</summary>
    public static string ExportColmapCamerasLite(
        string outDir,
        IReadOnlyList<(string ImageName, double Fx, double Fy, double Cx, double Cy, int W, int H,
            double Qw, double Qx, double Qy, double Qz, double Tx, double Ty, double Tz)> cameras)
    {
        Directory.CreateDirectory(outDir);
        var camPath = Path.Combine(outDir, "cameras.txt");
        var imgPath = Path.Combine(outDir, "images.txt");
        var camSb = new StringBuilder();
        camSb.AppendLine("# sparse model cameras.txt (GeoAPP lite — PINHOLE)");
        var imgSb = new StringBuilder();
        imgSb.AppendLine("# sparse model images.txt (GeoAPP lite)");
        for (int i = 0; i < cameras.Count; i++)
        {
            var c = cameras[i];
            int id = i + 1;
            camSb.AppendLine($"{id} PINHOLE {c.W} {c.H} {c.Fx.ToString(Inv)} {c.Fy.ToString(Inv)} {c.Cx.ToString(Inv)} {c.Cy.ToString(Inv)}");
            imgSb.AppendLine(
                $"{id} {c.Qw.ToString(Inv)} {c.Qx.ToString(Inv)} {c.Qy.ToString(Inv)} {c.Qz.ToString(Inv)} " +
                $"{c.Tx.ToString(Inv)} {c.Ty.ToString(Inv)} {c.Tz.ToString(Inv)} {id} {c.ImageName}");
            imgSb.AppendLine(); // sparse model expects blank line for points2D
        }

        File.WriteAllText(camPath, camSb.ToString(), Encoding.UTF8);
        File.WriteAllText(imgPath, imgSb.ToString(), Encoding.UTF8);
        return $"sparse model lite: {cameras.Count} cam → {camPath}";
    }

    /// <summary>Atlas / map series from parcel extents — wrap-up #22.</summary>
    public static AtlasResult BuildMapAtlasFromPolygons(
        DrawingDocument doc, string polygonLayerId, double marginMeters = 5)
    {
        var pages = new List<AtlasPage>();
        foreach (var e in doc.Entities.Where(x => x.LayerId == polygonLayerId && x.Vertices.Count >= 3))
        {
            double minX = e.Vertices.Min(v => v.X) - marginMeters;
            double minY = e.Vertices.Min(v => v.Y) - marginMeters;
            double maxX = e.Vertices.Max(v => v.X) + marginMeters;
            double maxY = e.Vertices.Max(v => v.Y) + marginMeters;
            string name = string.IsNullOrWhiteSpace(e.Text) ? $"page_{pages.Count + 1}" : e.Text!;
            pages.Add(new AtlasPage(name, minX, minY, maxX, maxY));
        }

        string summary = pages.Count == 0
            ? "Atlas: brak poligonów"
            : $"Atlas: {pages.Count} stron (margin={marginMeters.ToString("F1", Inv)} m)";
        return new AtlasResult(pages, summary);
    }

    /// <summary>Contour labels as point entities on lines — wrap-up #20.</summary>
    public static int AddContourLabels(
        DrawingDocument doc, string contourLayerId, string labelLayerId, int everyNthVertex = 8)
    {
        everyNthVertex = Math.Max(2, everyNthVertex);
        int n = 0;
        foreach (var e in doc.Entities.Where(x => x.LayerId == contourLayerId && x.Vertices.Count >= 2).ToList())
        {
            int mid = Math.Min(e.Vertices.Count - 1, everyNthVertex);
            var v = e.Vertices[mid];
            string label = e.Attributes.TryGetValue("h", out var h) ? h
                : e.Attributes.TryGetValue("H", out var H) ? H
                : e.Text ?? "";
            if (string.IsNullOrWhiteSpace(label)) continue;
            doc.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Point,
                LayerId = labelLayerId,
                Text = label,
                Vertices = [new MapVertex(v.X, v.Y)],
                Attributes = { ["contour_h"] = label }
            });
            n++;
        }

        return n;
    }

    // ── helpers ────────────────────────────────────────────────────────────

    static bool ZOverlap(BimLiteSolid a, BimLiteSolid b) =>
        a.BottomZ <= b.TopZ && b.BottomZ <= a.TopZ;

    static double FootprintOverlapArea(IReadOnlyList<MapVertex> a, IReadOnlyList<MapVertex> b)
    {
        if (a.Count < 3 || b.Count < 3) return 0;
        // Approximate: count sample grid in A∩B bbox
        double minX = Math.Max(a.Min(v => v.X), b.Min(v => v.X));
        double minY = Math.Max(a.Min(v => v.Y), b.Min(v => v.Y));
        double maxX = Math.Min(a.Max(v => v.X), b.Max(v => v.X));
        double maxY = Math.Min(a.Max(v => v.Y), b.Max(v => v.Y));
        if (maxX <= minX || maxY <= minY) return 0;
        double step = Math.Max(0.25, Math.Min(maxX - minX, maxY - minY) / 40.0);
        int hit = 0, tot = 0;
        for (double x = minX + step * 0.5; x < maxX; x += step)
        for (double y = minY + step * 0.5; y < maxY; y += step)
        {
            tot++;
            if (PointInPolygon(x, y, a) && PointInPolygon(x, y, b)) hit++;
        }

        return tot == 0 ? 0 : hit * step * step;
    }

    static bool PointInPolygon(double x, double y, IReadOnlyList<MapVertex> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            double xi = poly[i].X, yi = poly[i].Y;
            double xj = poly[j].X, yj = poly[j].Y;
            if (((yi > y) != (yj > y)) &&
                (x < (xj - xi) * (y - yi) / ((yj - yi) + 1e-15) + xi))
                inside = !inside;
        }

        return inside;
    }

    static double PlanarPolygonArea(IReadOnlyList<MapVertex> poly)
    {
        double sum = 0;
        for (int i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }

        return Math.Abs(sum) * 0.5;
    }

    static double MinValid(HeightGrid g)
    {
        double m = double.PositiveInfinity;
        for (int r = 0; r < g.Rows; r++)
        for (int c = 0; c < g.Columns; c++)
            if (g.HasValue[r, c] && double.IsFinite(g.Values[r, c]))
                m = Math.Min(m, g.Values[r, c]);
        if (!double.IsFinite(m)) throw new InvalidOperationException("DEM bez wartości.");
        return m;
    }

    static double MeanValid(HeightGrid g)
    {
        double s = 0;
        int n = 0;
        for (int r = 0; r < g.Rows; r++)
        for (int c = 0; c < g.Columns; c++)
            if (g.HasValue[r, c] && double.IsFinite(g.Values[r, c]))
            {
                s += g.Values[r, c];
                n++;
            }

        if (n == 0) throw new InvalidOperationException("DEM bez wartości.");
        return s / n;
    }

    static HeightGrid MaskDemToPolygon(HeightGrid src, IReadOnlyList<MapVertex> poly)
    {
        var dst = new HeightGrid
        {
            OriginX = src.OriginX,
            OriginY = src.OriginY,
            CellSize = src.CellSize,
            Columns = src.Columns,
            Rows = src.Rows,
            Values = new double[src.Rows, src.Columns],
            HasValue = new bool[src.Rows, src.Columns]
        };
        for (int r = 0; r < src.Rows; r++)
        for (int c = 0; c < src.Columns; c++)
        {
            if (!src.HasValue[r, c]) continue;
            double x = src.OriginX + (c + 0.5) * src.CellSize;
            double y = src.OriginY + (r + 0.5) * src.CellSize;
            if (!PointInPolygon(x, y, poly)) continue;
            dst.HasValue[r, c] = true;
            dst.Values[r, c] = src.Values[r, c];
        }

        return dst;
    }

    static void StretchInPlace(byte[] channel)
    {
        int lo = 255, hi = 0;
        foreach (byte v in channel)
        {
            if (v < lo) lo = v;
            if (v > hi) hi = v;
        }

        if (hi <= lo) return;
        for (int i = 0; i < channel.Length; i++)
            channel[i] = (byte)Math.Clamp((channel[i] - lo) * 255 / (hi - lo), 0, 255);
    }
}
