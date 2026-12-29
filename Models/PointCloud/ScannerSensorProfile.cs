using System;

namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Numeric lidar/IMU profile for one sensor head.
/// Other scanners (Avia, Horizon, HAP, Mid-360S/L, …) come later — add a sibling
/// on <see cref="ScannerSensorProfiles"/>; do not copy these numbers into assembly code.
/// </summary>
public sealed class ScannerSensorProfile
{
    public required string Id { get; init; }
    public required string Model { get; init; }
    public required string Vendor { get; init; }

    /// <summary>First-return point rate.</summary>
    public int PointRateHz { get; init; }
    /// <summary>Point interval at full rate (µs).</summary>
    public double PointIntervalMicroseconds { get; init; }
    /// <summary>Typical published frame rate. Not the Mandeye file chunk length.</summary>
    public double FrameRateHz { get; init; }
    public int PointsPerTypicalFrame { get; init; }

    public string ImuChip { get; init; } = "";
    public int ImuRateHz { get; init; }
    /// <summary>Default IMU sample period in nanoseconds (Mandeye CSV timestamps).</summary>
    public long ImuDtNanoseconds { get; init; }
    public double ImuDtSeconds => ImuDtNanoseconds * 1e-9;
    public double ImuDtMilliseconds => ImuDtNanoseconds * 1e-6;

    /// <summary>Livox wire units: gyro rad/s, accel g. GeoAPP already converts both (g or m/s²).</summary>
    public string GyroUnit { get; init; } = "rad/s";
    public string AccelUnit { get; init; } = "g";

    public double FovHorizontalDeg { get; init; }
    public double FovVerticalMinDeg { get; init; }
    public double FovVerticalMaxDeg { get; init; }

    /// <summary>Datasheet blind zone. Not the sesja FOSS XY processing filter.</summary>
    public double BlindZoneMeters { get; init; }
    public double RangeAt10PercentReflectivityMeters { get; init; }
    public double RangeAt80PercentReflectivityMeters { get; init; }
    public double RangePrecisionMetersAt10m { get; init; }
    public double AngularPrecisionDeg { get; init; }

    public bool NonRepetitiveScan { get; init; }
    public int WavelengthNm { get; init; }

    /// <summary>
    /// IMU origin in the cloud frame (manual). Stored for a later extrinsic;
    /// GeoAPP has no IMU-to-lidar lever-arm pipeline to apply this yet.
    /// </summary>
    public double ImuOffsetXMm { get; init; }
    public double ImuOffsetYMm { get; init; }
    public double ImuOffsetZMm { get; init; }

    /// <summary>Mandeye project chunks (inventory), not the 10 Hz lidar frame.</summary>
    public double MandeyeChunkSeconds { get; init; }
    public int MandeyeChunkPointsApprox { get; init; }
    public int MandeyeChunkImuRowsApprox { get; init; }
}

/// <summary>
/// Confirmed sensor profiles. Only Livox Mid-360 is filled in; other heads wait
/// until assembly works on this scanner.
/// </summary>
public static class ScannerSensorProfiles
{
    public static ScannerSensorProfile LivoxMid360 { get; } = new()
    {
        Id = "livox-mid360",
        Model = "Livox Mid-360",
        Vendor = "Livox",
        PointRateHz = 200_000,
        PointIntervalMicroseconds = 5,
        FrameRateHz = 10,
        PointsPerTypicalFrame = 20_000,
        ImuChip = "ICM40609",
        ImuRateHz = 200,
        ImuDtNanoseconds = 5_000_000,
        GyroUnit = "rad/s",
        AccelUnit = "g",
        FovHorizontalDeg = 360,
        FovVerticalMinDeg = -7,
        FovVerticalMaxDeg = 52,
        BlindZoneMeters = 0.1,
        RangeAt10PercentReflectivityMeters = 40,
        RangeAt80PercentReflectivityMeters = 70,
        RangePrecisionMetersAt10m = 0.02,
        AngularPrecisionDeg = 0.15,
        NonRepetitiveScan = true,
        WavelengthNm = 905,
        ImuOffsetXMm = 11.0,
        ImuOffsetYMm = 23.29,
        ImuOffsetZMm = -44.12,
        MandeyeChunkSeconds = 10,
        MandeyeChunkPointsApprox = 2_000_000,
        MandeyeChunkImuRowsApprox = 2_000
    };

    /// <summary>
    /// Active Mandeye/Livox continuous-scan head. Other profiles plug in here later.
    /// </summary>
    public static ScannerSensorProfile ActiveContinuous => LivoxMid360;

    public static ScannerSensorProfile? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (LivoxMid360.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            return LivoxMid360;
        return null;
    }
}
