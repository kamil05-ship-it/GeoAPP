using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Drone;

/// <summary>
/// Integracja produktów nalotu z projektem: orto → raster Rysowania,
/// footprinty + trajektoria → warstwy 2D.
/// </summary>
public static class DroneProjectIntegration
{
    public const string FootprintsLayerName = "Drony footprinty";
    public const string TrajectoryLayerName = "Drony trajektoria";
    public const string GpsTrajectoryLayerName = "Drony trajektoria GPS";

    public static async Task<string> PublishOrthoToDrawingAsync(
        string projectPath,
        DroneOrthoImage ortho,
        string? productsDirectory = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new InvalidOperationException("Brak otwartego projektu (.prj).");

        string dir = productsDirectory
                     ?? Path.Combine(Path.GetDirectoryName(projectPath) ?? ".", "drone-products");
        Directory.CreateDirectory(dir);
        string png = Path.Combine(dir, "ortho.png");
        string pgw = Path.Combine(dir, "ortho.pgw");
        await DroneProductExporter.WriteOrthoPngAsync(ortho, png, pgw, ct).ConfigureAwait(false);

        var doc = DrawingDocumentStore.LoadFromProject(projectPath);
        doc.Raster = new DrawingRasterUnderlay
        {
            Enabled = true,
            FilePath = png,
            Opacity = 0.85,
            DrawOrder = -90,
            MinX = ortho.OriginY, // map X=north often; store bbox from world
            MinY = ortho.OriginX,
            MaxX = ortho.OriginY + ortho.Height * Math.Abs(ortho.PixelSizeY),
            MaxY = ortho.OriginX + ortho.Width * ortho.PixelSizeX
        };
        // Prefer world-file extents via reader if possible
        if (WorldFileReader.TryRead(png, ortho.Width, ortho.Height, out var underlay))
        {
            underlay.Enabled = true;
            underlay.Opacity = 0.85;
            doc.Raster = underlay;
        }

        DrawingDocumentStore.SaveToProject(projectPath, doc);
        return png;
    }

    public static int PublishFootprintsAndTrajectory(
        string projectPath,
        IReadOnlyList<DronePhotoFootprint> footprints,
        IReadOnlyList<DroneCameraPose> cameras)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new InvalidOperationException("Brak otwartego projektu (.prj).");

        var doc = DrawingDocumentStore.LoadFromProject(projectPath);
        DrawingDocumentStore.EnsureDefaults(doc);

        var fpLayer = EnsureLayer(doc, FootprintsLayerName, DrawingGeometryKind.Line, "#4FC3F7", 40);
        var trLayer = EnsureLayer(doc, TrajectoryLayerName, DrawingGeometryKind.Line, "#FFD54F", 41);

        // Remove previous drone entities on these layers
        doc.Entities.RemoveAll(e => e.LayerId == fpLayer.Id || e.LayerId == trLayer.Id);

        int added = 0;
        foreach (var fp in footprints)
        {
            if (fp.Corners.Count < 4) continue;
            var verts = fp.Corners.Select(c => new MapVertex(c.Y, c.X)).ToList(); // X=north, Y=east
            if (verts.Count > 0)
                verts.Add(verts[0].Clone()); // close
            doc.Entities.Add(new DrawingEntity
            {
                LayerId = fpLayer.Id,
                Kind = DrawingEntityKind.Polyline,
                Vertices = verts,
                Text = fp.FileName,
                Attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["photo"] = fp.FileName,
                    ["gsd_cm"] = fp.GsdCm.ToString("F2")
                }
            });
            added++;
        }

        var ordered = cameras.Where(c => c.Aligned).OrderBy(c => c.FileName).ToList();
        if (ordered.Count >= 2)
        {
            doc.Entities.Add(new DrawingEntity
            {
                LayerId = trLayer.Id,
                Kind = DrawingEntityKind.Polyline,
                Vertices = ordered.Select(c => new MapVertex(c.Y, c.X)).ToList(),
                Text = "trajektoria"
            });
            added++;
        }

        DrawingDocumentStore.SaveToProject(projectPath, doc);
        return added;
    }

    /// <summary>Publikuje polilinię trajektorii (po GPS align) na warstwę mapy 2D.</summary>
    public static int PublishTrajectoryPoses(
        string projectPath,
        IReadOnlyList<TrajectoryPose> poses,
        string layerName = GpsTrajectoryLayerName,
        string strokeColor = "#69F0AE")
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            throw new InvalidOperationException("Brak otwartego projektu (.prj).");
        if (poses.Count < 2) return 0;

        var doc = DrawingDocumentStore.LoadFromProject(projectPath);
        DrawingDocumentStore.EnsureDefaults(doc);
        var layer = EnsureLayer(doc, layerName, DrawingGeometryKind.Line, strokeColor, 42);
        doc.Entities.RemoveAll(e => e.LayerId == layer.Id);

        doc.Entities.Add(new DrawingEntity
        {
            LayerId = layer.Id,
            Kind = DrawingEntityKind.Polyline,
            // X=north (Y pose), Y=east (X pose) — jak footprinty ENU
            Vertices = poses.Select(p => new MapVertex(p.Y, p.X)).ToList(),
            Text = "trajektoria GPS"
        });
        DrawingDocumentStore.SaveToProject(projectPath, doc);
        return 1;
    }

    private static DrawingLayer EnsureLayer(
        DrawingDocument doc, string name, DrawingGeometryKind kind, string color, int order)
    {
        var existing = doc.Layers.FirstOrDefault(l =>
            l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        var layer = new DrawingLayer
        {
            Name = name,
            GeometryKind = kind,
            DrawOrder = order,
            GroupId = "drony",
            GroupName = "Drony",
            Style = new DrawingStyle
            {
                StrokeColor = color,
                FillEnabled = false,
                StrokeWidth = 1.5
            }
        };
        doc.Layers.Add(layer);
        return layer;
    }
}
