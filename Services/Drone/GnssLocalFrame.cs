using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Drone;

namespace GeoAPP.Services.Drone;

/// <summary>Lokalny układ ENU z pierwszego GNSS (tangent plane).</summary>
public sealed class GnssLocalFrame
{
    public double OriginLatDeg { get; }
    public double OriginLonDeg { get; }
    public double OriginAltM { get; }
    public bool IsValid { get; }

    private readonly double _lat0Rad;
    private readonly double _metersPerDegLat;
    private readonly double _metersPerDegLon;

    public GnssLocalFrame(double latDeg, double lonDeg, double altM)
    {
        OriginLatDeg = latDeg;
        OriginLonDeg = lonDeg;
        OriginAltM = altM;
        _lat0Rad = latDeg * Math.PI / 180.0;
        const double a = 6378137.0;
        _metersPerDegLat = a * Math.PI / 180.0;
        _metersPerDegLon = a * Math.Cos(_lat0Rad) * Math.PI / 180.0;
        IsValid = true;
    }

    public static GnssLocalFrame? FromPhotos(IReadOnlyList<DronePhoto> photos)
    {
        var first = photos.FirstOrDefault(p => p.HasGnss && p.LatitudeDeg is not null && p.LongitudeDeg is not null);
        if (first is null) return null;
        return new GnssLocalFrame(first.LatitudeDeg!.Value, first.LongitudeDeg!.Value, first.AltitudeM ?? 0);
    }

    public (double E, double N, double U) ToEnu(double latDeg, double lonDeg, double altM)
    {
        double e = (lonDeg - OriginLonDeg) * _metersPerDegLon;
        double n = (latDeg - OriginLatDeg) * _metersPerDegLat;
        double u = altM - OriginAltM;
        return (e, n, u);
    }

    public bool TryPhotoEnu(DronePhoto photo, out double e, out double n, out double u)
    {
        e = n = u = 0;
        if (!photo.HasGnss || photo.LatitudeDeg is null || photo.LongitudeDeg is null)
            return false;
        (e, n, u) = ToEnu(photo.LatitudeDeg.Value, photo.LongitudeDeg.Value, photo.AltitudeM ?? OriginAltM);
        return true;
    }
}
