using System;

namespace GeoAPP.Models.PointCloud;

/// <summary>Próbka śladu GNSS (NMEA / GPX / CSV) — czas UTC + geodezja.</summary>
public sealed class GpsTrackSample
{
    /// <summary>Czas w sekundach (Unix UTC lub relatywny — spójny w ramach śladu).</summary>
    public double TimeSeconds { get; init; }

    public double LatitudeDeg { get; init; }
    public double LongitudeDeg { get; init; }
    public double AltitudeM { get; init; }

    /// <summary>Opcjonalny znacznik źródłowy (np. raw NMEA time, GPX ISO).</summary>
    public DateTimeOffset? Utc { get; init; }

    public string Source { get; init; } = "";
    public int FixQuality { get; init; }
}
