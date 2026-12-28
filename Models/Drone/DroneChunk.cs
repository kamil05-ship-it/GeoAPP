using System.Collections.Generic;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Models.Drone;

/// <summary>Chunk nalotu (wzorzec fotogrametria chunk) — bbox + produkty lokalne.</summary>
public sealed class DroneChunk
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double MinX { get; set; }
    public double MinY { get; set; }
    public double MaxX { get; set; }
    public double MaxY { get; set; }
    public List<DroneCameraPose> Cameras { get; set; } = new();
    public List<DroneSparsePoint> SparsePoints { get; set; } = new();
    public PointCloudBuffer? DenseCloud { get; set; }
    public int DensePointCount => DenseCloud?.Count ?? 0;
}

public sealed class DroneChunkMergeResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public int ChunkCount { get; set; }
    public int MergedSparseCount { get; set; }
    public int MergedDenseCount { get; set; }
    public int PairCount { get; set; }
    public double MergeRmseM { get; set; }
    public List<DroneCameraPose> MergedCameras { get; set; } = new();
    public List<DroneSparsePoint> MergedSparse { get; set; } = new();
    public PointCloudBuffer? MergedDense { get; set; }
    public SimilarityTransform3D LastChunkTransform { get; set; } = SimilarityTransform3D.Identity;
}

public sealed class DroneGcpResidualReport
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public string ReportText { get; set; } = "";
    public int ControlCount { get; set; }
    public int CheckCount { get; set; }
    public double RmseX { get; set; }
    public double RmseY { get; set; }
    public double RmseZ { get; set; }
    public double Rmse3D { get; set; }
    public double CheckRmse3D { get; set; }
    public double Ce90M { get; set; }
    public double Le90M { get; set; }
    public double MaxDelta3D { get; set; }
    public List<DroneGcpResidual> Residuals { get; set; } = new();
    public List<(string Bucket, int Count)> Histogram3D { get; set; } = new();
}

public sealed class DroneMeshCleanupResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public int RemovedDegenerate { get; set; }
    public int RemovedSpikes { get; set; }
    public int RemovedComponents { get; set; }
    public int VerticesBefore { get; set; }
    public int TrianglesBefore { get; set; }
    public int VerticesAfter { get; set; }
    public int TrianglesAfter { get; set; }
    public DroneMeshResult Mesh { get; set; } = new();
}

public sealed class DroneTextureAtlasResult
{
    public bool Success { get; set; }
    public string Summary { get; set; } = "";
    public int AtlasWidth { get; set; }
    public int AtlasHeight { get; set; }
    public int UvCount { get; set; }
    public List<(double U, double V)> Uvs { get; set; } = new();
    public byte[]? AtlasRgba { get; set; }
    public string? ObjPath { get; set; }
    public string? MtlPath { get; set; }
    public string? AtlasPngPath { get; set; }
}
