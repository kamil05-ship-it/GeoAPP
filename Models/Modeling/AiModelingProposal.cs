using System;
using System.Collections.Generic;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Models.Modeling;

public enum AiProposalKind
{
    BuildingFootprint,
    Breakline,
    BoxSolid,
    LevelPlane,
    SegmentClass
}

public enum AiProposalStatus
{
    Pending,
    Accepted,
    Rejected,
    Edited
}

/// <summary>Propozycja AI (segment / bryła / breakline / poziom) z provenance accept/reject.</summary>
public sealed class AiModelingProposal
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public AiProposalKind Kind { get; set; }
    public AiProposalStatus Status { get; set; } = AiProposalStatus.Pending;
    public string Label { get; set; } = "";
    public string SourceNote { get; set; } = "Hybrid★ / GeoAPP AI-lite";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? ReviewedAt { get; set; }
    public string ReviewNote { get; set; } = "";
    /// <summary>Kontur XY (footprint / breakline / poziom w planie).</summary>
    public List<MapVertex> Contour { get; set; } = new();
    public double ZMin { get; set; }
    public double ZMax { get; set; }
    public double Confidence { get; set; }
    /// <summary>Opcjonalne przypięcie do numerów punktów projektu.</summary>
    public List<string> PinnedPointNumbers { get; set; } = new();
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AiProposalSet
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string SurfaceId { get; set; } = "";
    public DateTimeOffset GeneratedAt { get; set; } = DateTimeOffset.Now;
    public string GeneratorSummary { get; set; } = "";
    public List<AiModelingProposal> Items { get; set; } = new();
}
