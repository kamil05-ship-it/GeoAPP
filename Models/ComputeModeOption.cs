namespace GeoAPP.Models;

/// <summary>
/// Dwie opcje użytkownika: Natywny (OpenCL) vs Emulacja/DX12 — wybrane po A/B na RX 6700 XT.
/// </summary>
public sealed class ComputeModeOption
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public required string Description { get; init; }

    public override string ToString() => Label;
}
