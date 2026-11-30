using System;
using System.Collections.Generic;

namespace GeoAPP.Models.Monitoring;

public enum EpochSourceKind
{
    Mls,
    Tls,
    Drone,
    Tacheometry,
    Other
}

public sealed class EpochRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset EpochDate { get; set; } = DateTimeOffset.Now;
    public EpochSourceKind Source { get; set; } = EpochSourceKind.Mls;
    public string Crs { get; set; } = "EPSG:2180";
    public string Notes { get; set; } = "";
    public string? SurfaceModelId { get; set; }
    public string? ScanCloudId { get; set; }
    public bool FromDroneSession { get; set; }
}

public sealed class EpochRegistry
{
    public List<EpochRecord> Items { get; set; } = [];
}