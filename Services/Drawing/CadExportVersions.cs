using System.Collections.Generic;
using System.Linq;
using ACadSharp;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Katalog wersji AutoCAD dostępnych przy eksporcie / konwersji DXF/DWG (ACadSharp).
/// Formaty plików: AC1027 = 2013–2017 (w tym 2015); AC1032 = 2018–2020+.
/// </summary>
public static class CadExportVersions
{
    public static ACadVersion DefaultVersion { get; } = ACadVersion.AC1032;

    /// <summary>
    /// Wersje praktyczne do wymiany z AutoCAD / ewMAPA / C-Geo.
    /// DWG: AC1021 (2007) nie jest wspierany przez ACadSharp Writer — tylko DXF.
    /// </summary>
    public static IReadOnlyList<CadExportVersionOption> All { get; } =
    [
        new("AutoCAD 2000 (AC1015)", "2000", ACadVersion.AC1015, supportsDwg: true),
        new("AutoCAD 2004 (AC1018)", "2004", ACadVersion.AC1018, supportsDwg: true),
        new("AutoCAD 2007 — tylko DXF (AC1021)", "2007 DXF", ACadVersion.AC1021, supportsDwg: false),
        new("AutoCAD 2010 (AC1024)", "2010", ACadVersion.AC1024, supportsDwg: true),
        new("AutoCAD 2015 / 2013–2017 (AC1027)", "2015", ACadVersion.AC1027, supportsDwg: true),
        new("AutoCAD 2018 (AC1032)", "2018", ACadVersion.AC1032, supportsDwg: true),
        new("AutoCAD 2020 / 2018–2020+ (AC1032)", "2020", ACadVersion.AC1032, supportsDwg: true)
    ];

    public static CadExportVersionOption Default =>
        All.First(o => o.ShortLabel == "2018");

    public static CadExportVersionOption? FindByShortLabel(string? shortLabel) =>
        All.FirstOrDefault(o => o.ShortLabel == shortLabel);

    public static IReadOnlyList<CadExportVersionOption> ForTargetExtension(string extension)
    {
        bool isDwg = extension.Equals(".dwg", System.StringComparison.OrdinalIgnoreCase);
        if (!isDwg)
            return All;
        return All.Where(o => o.SupportsDwg).ToList();
    }
}
