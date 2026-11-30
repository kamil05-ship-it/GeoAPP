using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Zapis / odczyt chmury wynikowej (LAZ) + trajektorii w archiwum projektu .prj.
/// </summary>
public static class ProjectScanCloudStore
{
    public static async Task<ProjectScanCloudEntry> SaveAsync(
        string projectPath,
        PointCloudBuffer cloud,
        IReadOnlyList<TrajectoryPose>? trajectory = null,
        string? summary = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(projectPath))
            throw new InvalidOperationException("Brak ścieżki projektu — otwórz lub utwórz plik .prj przed zapisem chmury.");
        if (cloud is null || cloud.Count == 0)
            throw new InvalidOperationException("Brak chmury wynikowej do zapisu.");

        string tempDir = Path.Combine(Path.GetTempPath(), "GeoAPP", "scan-archive");
        Directory.CreateDirectory(tempDir);
        string tempLaz = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".laz");
        try
        {
            await PointCloudLazIo.SaveLazAsync(cloud, tempLaz, compress: true, ct).ConfigureAwait(false);
            byte[] lazBytes = await File.ReadAllBytesAsync(tempLaz, ct).ConfigureAwait(false);
            byte[]? trajBytes = null;
            if (trajectory is { Count: > 0 })
                trajBytes = Encoding.UTF8.GetBytes(PointCloudIo.SerializeTrajectoryCsv(trajectory));

            return await Task.Run(() => ProjectArchiveStore.SaveScanCloud(
                projectPath,
                lazBytes,
                trajBytes,
                cloud.Name,
                cloud.Count,
                cloud.ScannerKind.ToString(),
                summary), ct).ConfigureAwait(false);
        }
        finally
        {
            try { if (File.Exists(tempLaz)) File.Delete(tempLaz); } catch { /* ignore */ }
        }
    }

    public static async Task<(PointCloudBuffer Cloud, IReadOnlyList<TrajectoryPose> Trajectory, ProjectScanCloudEntry Entry)>
        LoadAsync(string projectPath, string cloudId, CancellationToken ct = default)
    {
        ProjectScanIndex index = ProjectArchiveStore.ReadScanIndex(projectPath);
        ProjectScanCloudEntry entry = index.Clouds.Find(c =>
            c.Id.Equals(cloudId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"Nie znaleziono chmury w archiwum: {cloudId}");

        byte[] lazBytes = ProjectArchiveStore.ReadScanCloudBytes(projectPath, cloudId);
        string tempDir = Path.Combine(Path.GetTempPath(), "GeoAPP", "scan-archive");
        Directory.CreateDirectory(tempDir);
        string tempLaz = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".laz");
        try
        {
            await File.WriteAllBytesAsync(tempLaz, lazBytes, ct).ConfigureAwait(false);
            PointCloudBuffer cloud = await PointCloudIo.LoadAsync(tempLaz, ct: ct).ConfigureAwait(false);
            cloud.Name = entry.Name;
            if (Enum.TryParse(entry.ScannerKind, ignoreCase: true, out ScannerKind kind))
                cloud.ScannerKind = kind;

            IReadOnlyList<TrajectoryPose> trajectory = [];
            byte[]? trajBytes = ProjectArchiveStore.ReadScanTrajectoryBytes(projectPath, cloudId);
            if (trajBytes is { Length: > 0 })
                trajectory = PointCloudIo.ParseTrajectoryCsv(Encoding.UTF8.GetString(trajBytes));

            return (cloud, trajectory, entry);
        }
        finally
        {
            try { if (File.Exists(tempLaz)) File.Delete(tempLaz); } catch { /* ignore */ }
        }
    }

    public static async Task<(PointCloudBuffer Cloud, IReadOnlyList<TrajectoryPose> Trajectory, ProjectScanCloudEntry Entry)?>
        TryLoadLatestAsync(string projectPath, CancellationToken ct = default)
    {
        ProjectScanCloudEntry? latest = ProjectArchiveStore.TryGetLatestScanCloud(projectPath);
        if (latest is null)
            return null;
        return await LoadAsync(projectPath, latest.Id, ct).ConfigureAwait(false);
    }
}
