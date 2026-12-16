using System;

namespace GeoAPP.Models.PointCloud;

/// <summary>
/// Ręczna więź między dwiema pozycjami skanera (lidar_A ↔ lidar_B) przed / podczas Składaj.
/// Relative T_AB: pose_B ≈ Compose(pose_A, T_AB) — mapuje punkty B w układ A
/// (jak fine-tune: A=ref, B=ruchoma).
/// </summary>
public sealed class ManualPairConstraint
{
    /// <summary>Indeks 0-based w uporządkowanej liście lidar*.laz (po MaxFrames).</summary>
    public int FrameOrdinalA { get; init; }

    /// <summary>Indeks 0-based w uporządkowanej liście lidar*.laz (po MaxFrames).</summary>
    public int FrameOrdinalB { get; init; }

    /// <summary>Sufiks numeryczny z nazwy pliku A (lidar_N), −1 = nieznany.</summary>
    public int FrameNameIndexA { get; init; } = -1;

    /// <summary>Sufiks numeryczny z nazwy pliku B (lidar_N), −1 = nieznany.</summary>
    public int FrameNameIndexB { get; init; } = -1;

    public double Tx { get; init; }
    public double Ty { get; init; }
    public double Tz { get; init; }
    public double Yaw { get; init; }
    public double Pitch { get; init; }
    public double Roll { get; init; }

    /// <summary>true = 4-DOF (Tx,Ty,Tz,Yaw); pitch/roll ignorowane przy egzekucji.</summary>
    public bool PlanarMotion { get; init; } = true;

    /// <summary>true = twarde wymuszenie + rozkład wzdłuż ścieżki A→B.</summary>
    public bool HardEdge { get; init; } = true;

    /// <summary>Opcjonalny RMSE z snap ICP (informacyjnie).</summary>
    public double? SnapIcpRmse { get; init; }

    public string Label =>
        FrameNameIndexA >= 0 && FrameNameIndexB >= 0
            ? $"lidar_{FrameNameIndexA}↔lidar_{FrameNameIndexB}"
            : $"frame[{FrameOrdinalA}]↔[{FrameOrdinalB}]";

    public string Summary =>
        $"{Label}: T=({Tx:F3},{Ty:F3},{Tz:F3}) " +
        $"yaw={Yaw * 180 / Math.PI:F2}°" +
        (PlanarMotion ? " [4DOF]" : $" p/r=({Pitch * 180 / Math.PI:F1}°,{Roll * 180 / Math.PI:F1}°)") +
        (SnapIcpRmse is double r && double.IsFinite(r) ? $" ICP̄={r:F3}" : "") +
        (HardEdge ? " hard" : " soft");
}
