using System;

namespace GeoAPP.Models.PointCloud;

/// <summary>Punkt śladu GNSS (NMEA / GPX / CSV) — geodezja + czas w sekundach (Unix lub względny).</summary>
public readonly record struct GpsTrackSample(
    double TimeSeconds,
    double LatitudeDeg,
    double LongitudeDeg,
    double AltitudeM,
    string Label = "",
    DateTimeOffset? Utc = null);
