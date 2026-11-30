using System;

namespace GeoAPP.Models.Drone;

/// <summary>Pozycja / orientacja kamery po wyrównaniu (układ lokalny ENU / projektu).</summary>
public sealed class DroneCameraPose
{
    public string PhotoId { get; set; } = "";
    public string FileName { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    /// <summary>Yaw (rad) wokół Z lokalnego — 0 = wschód.</summary>
    public double YawRad { get; set; }
    /// <summary>Pitch (rad) — 0 = horyzont, −π/2 ≈ nadir.</summary>
    public double PitchRad { get; set; } = -Math.PI / 2;
    public double RollRad { get; set; }
    public bool Aligned { get; set; }
    public int MatchCount { get; set; }
    public double ResidualPx { get; set; }
}
