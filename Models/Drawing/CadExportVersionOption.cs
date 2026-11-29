using ACadSharp;

namespace GeoAPP.Models.Drawing;

/// <summary>
/// Wybór wersji formatu AutoCAD przy eksporcie / konwersji DXF/DWG.
/// </summary>
public sealed class CadExportVersionOption
{
    public CadExportVersionOption(string label, string shortLabel, ACadVersion version, bool supportsDwg)
    {
        Label = label;
        ShortLabel = shortLabel;
        Version = version;
        SupportsDwg = supportsDwg;
    }

    /// <summary>Pełna etykieta (np. „AutoCAD 2018 (AC1032)”).</summary>
    public string Label { get; }

    /// <summary>Krótka etykieta do UI (np. „2018”).</summary>
    public string ShortLabel { get; }

    public ACadVersion Version { get; }

    /// <summary>Czy ACadSharp potrafi zapisać DWG w tej wersji (DXF — tak dla wszystkich na liście).</summary>
    public bool SupportsDwg { get; }

    public override string ToString() => Label;
}
