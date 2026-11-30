using System;
using System.Collections.Generic;
using System.Text.Json;
using GeoAPP.Models.Drone;
using GeoAPP.Services;

namespace GeoAPP.Services.Drone;

/// <summary>Zapis / odczyt sesji nalotu w archiwum projektu (drone-flight.json).</summary>
public static class DroneFlightSessionStore
{
    public const string EntryName = "drone-flight.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static byte[] Serialize(DroneFlightSession session) =>
        JsonSerializer.SerializeToUtf8Bytes(session, JsonOptions);

    public static DroneFlightSession Deserialize(byte[] content)
    {
        if (content is null || content.Length == 0)
            return new DroneFlightSession();
        return JsonSerializer.Deserialize<DroneFlightSession>(content, JsonOptions)
               ?? new DroneFlightSession();
    }

    public static DroneFlightSession? TryLoad(string projectPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath) || !System.IO.File.Exists(projectPath))
            return null;
        return ProjectArchiveStore.ReadDroneFlight(projectPath);
    }

    public static void Save(string projectPath, DroneFlightSession session)
    {
        session.UpdatedAt = DateTimeOffset.Now;
        ProjectArchiveStore.SaveDroneFlight(projectPath, session);
    }

    public static DroneFlightSession FromAlignment(
        string name,
        IReadOnlyList<DronePhoto> photos,
        DroneAlignmentResult alignment)
    {
        return new DroneFlightSession
        {
            Name = name,
            Photos = new List<DronePhoto>(photos),
            CameraPoses = new List<DroneCameraPose>(alignment.Cameras),
            SparsePoints = new List<DroneSparsePoint>(alignment.SparsePoints),
            LastAlignment = new DroneAlignmentSummary
            {
                CompletedAt = DateTimeOffset.Now,
                Method = alignment.Method,
                PhotoCount = alignment.PhotoCount,
                AlignedPhotoCount = alignment.AlignedPhotoCount,
                RejectedPairCount = alignment.RejectedPairCount,
                SparsePointCount = alignment.SparsePointCount,
                MeanResidualPx = alignment.MeanResidualPx,
                CoverageRatio = alignment.CoverageRatio,
                ReportText = alignment.ReportText
            }
        };
    }
}
