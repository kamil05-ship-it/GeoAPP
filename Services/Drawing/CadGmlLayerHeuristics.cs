using System.Collections.Generic;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Services.Drawing;

/// <summary>
/// Facade: CAD layer → GML via <see cref="CadGmlKeywordCatalog"/>
/// (fragmenty/keywords DROG/KRAW/CHOD/BUD + fuzzy + opcjonalny plik konfiguracyjny).
/// </summary>
public static class CadGmlLayerHeuristics
{
    public static CadGmlLayerMapping Propose(string sourceLayer) =>
        CadGmlKeywordCatalog.Propose(sourceLayer);

    public static List<CadGmlLayerMapping> ProposeAll(IEnumerable<string> sourceLayers) =>
        CadGmlKeywordCatalog.ProposeAll(sourceLayers);

    public static List<CadGmlLayerMapping> ProposeWithPreset(
        IEnumerable<string> sourceLayers,
        CadGmlMappingPreset? preset) =>
        CadGmlKeywordCatalog.ProposeWithPreset(sourceLayers, preset);
}
