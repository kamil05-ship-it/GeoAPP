using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;

namespace GeoAPP.Services.Drone;

/// <summary>Punkty trajektorii nalotu do czyszczenia (kamery po align lub GNSS ENU).</summary>
public static class DroneTrajectoryCleanBuilder
{
    public sealed class Marker
    {
        public required string PhotoId { get; init; }
        public required string FileName { get; init; }
        public required string FilePath { get; init; }
        public required double X { get; init; }
        public required double Y { get; init; }
        public required double Z { get; init; }
        public required int OrderIndex { get; init; }
        public required bool Rejected { get; init; }
        public required string Source { get; init; }
    }

    public static IReadOnlyList<Marker> Build(
        IReadOnlyList<DronePhoto> photos,
        IReadOnlyList<DroneCameraPose>? cameras = null)
    {
        if (photos.Count == 0) return Array.Empty<Marker>();

        var byId = photos.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
        var markers = new List<Marker>(photos.Count);

        if (cameras is { Count: > 0 })
        {
            int i = 0;
            foreach (var cam in cameras.OrderBy(c => c.FileName, StringComparer.OrdinalIgnoreCase))
            {
                if (!byId.TryGetValue(cam.PhotoId, out var photo) &&
                    !string.IsNullOrWhiteSpace(cam.FileName))
                {
                    photo = photos.FirstOrDefault(p =>
                        p.FileName.Equals(cam.FileName, StringComparison.OrdinalIgnoreCase));
                }
                if (photo is null) continue;
                markers.Add(new Marker
                {
                    PhotoId = photo.Id,
                    FileName = photo.FileName,
                    FilePath = photo.FilePath,
                    X = cam.X,
                    Y = cam.Y,
                    Z = cam.Z,
                    OrderIndex = i++,
                    Rejected = photo.Rejected,
                    Source = "camera"
                });
            }
            if (markers.Count > 0)
                return markers;
        }

        var frame = GnssLocalFrame.FromPhotos(photos);
        if (frame is null) return Array.Empty<Marker>();

        var ordered = photos
            .Where(p => p.HasGnss)
            .OrderBy(p => p.CapturedAt ?? DateTimeOffset.MinValue)
            .ThenBy(p => p.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int idx = 0;
        foreach (var photo in ordered)
        {
            if (!frame.TryPhotoEnu(photo, out double e, out double n, out double u))
                continue;
            markers.Add(new Marker
            {
                PhotoId = photo.Id,
                FileName = photo.FileName,
                FilePath = photo.FilePath,
                X = e,
                Y = n,
                Z = u,
                OrderIndex = idx++,
                Rejected = photo.Rejected,
                Source = "gnss"
            });
        }

        return markers;
    }

    public static IReadOnlyList<TrajectoryPose> ToTrajectoryPoses(IReadOnlyList<Marker> markers)
    {
        var poses = new List<TrajectoryPose>(markers.Count);
        foreach (var m in markers.OrderBy(x => x.OrderIndex))
        {
            poses.Add(new TrajectoryPose
            {
                Label = m.FileName,
                X = m.X,
                Y = m.Y,
                Z = m.Z,
                Time = m.OrderIndex
            });
        }
        return poses;
    }
}
