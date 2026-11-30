using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>Mesh lite z DSM (siatka trójkątów) + opcjonalny eksport OBJ.</summary>
public static class DroneMeshBuilder
{
    public static DroneMeshResult FromDsm(HeightGrid dsm, int stride = 1)
    {
        stride = Math.Max(1, stride);
        int cols = (dsm.Columns + stride - 1) / stride;
        int rows = (dsm.Rows + stride - 1) / stride;
        var verts = new List<(double X, double Y, double Z)>();
        var index = new int[rows, cols];
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            int sr = Math.Min(dsm.Rows - 1, r * stride);
            int sc = Math.Min(dsm.Columns - 1, c * stride);
            if (!dsm.HasValue[sr, sc])
            {
                index[r, c] = -1;
                continue;
            }
            double x = dsm.OriginX + sc * dsm.CellSize;
            double y = dsm.OriginY + sr * dsm.CellSize;
            double z = dsm.Values[sr, sc];
            index[r, c] = verts.Count;
            verts.Add((x, y, z));
        }

        var tris = new List<(int A, int B, int C)>();
        for (int r = 0; r < rows - 1; r++)
        for (int c = 0; c < cols - 1; c++)
        {
            int i00 = index[r, c];
            int i10 = index[r, c + 1];
            int i01 = index[r + 1, c];
            int i11 = index[r + 1, c + 1];
            if (i00 >= 0 && i10 >= 0 && i01 >= 0)
                tris.Add((i00, i10, i01));
            if (i10 >= 0 && i11 >= 0 && i01 >= 0)
                tris.Add((i10, i11, i01));
        }

        return new DroneMeshResult
        {
            Success = verts.Count >= 3 && tris.Count > 0,
            VertexCount = verts.Count,
            TriangleCount = tris.Count,
            Vertices = verts,
            Triangles = tris,
            Summary = $"Mesh DSM: {verts.Count:N0} vtx · {tris.Count:N0} tri · stride={stride}"
        };
    }

    public static async Task ExportObjAsync(DroneMeshResult mesh, string path, CancellationToken ct = default)
    {
        await using var w = new StreamWriter(path, false, Encoding.UTF8);
        await w.WriteLineAsync("# GeoAPP drone mesh").ConfigureAwait(false);
        foreach (var (x, y, z) in mesh.Vertices)
        {
            ct.ThrowIfCancellationRequested();
            await w.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"v {x:G9} {y:G9} {z:G9}"))
                .ConfigureAwait(false);
        }
        foreach (var (a, b, c) in mesh.Triangles)
        {
            ct.ThrowIfCancellationRequested();
            // OBJ is 1-based
            await w.WriteLineAsync($"f {a + 1} {b + 1} {c + 1}").ConfigureAwait(false);
        }
        mesh.ObjPath = path;
    }
}
