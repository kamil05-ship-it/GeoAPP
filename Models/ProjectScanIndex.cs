using System;
using System.Collections.Generic;

namespace GeoAPP.Models;

/// <summary>Indeks chmur zapisanych w archiwum projektu (.prj → scanning/).</summary>
public sealed class ProjectScanIndex
{
    public int Version { get; set; } = 1;
    public List<ProjectScanCloudEntry> Clouds { get; set; } = [];
}

/// <summary>Metadane jednej chmury wynikowej w archiwum projektu.</summary>
public sealed class ProjectScanCloudEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string LazEntry { get; set; } = "";
    public string? TrajectoryEntry { get; set; }
    public int PointCount { get; set; }
    public string ScannerKind { get; set; } = "Auto";
    public string? Summary { get; set; }
    public DateTime SavedAtUtc { get; set; }
    public bool IsLatest { get; set; }
}
