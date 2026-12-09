using System;
using System.Collections.Generic;
using System.Linq;
using GeoAPP.Models.Automation;
using GeoAPP.Models.Modeling;

namespace GeoAPP.Services.Automation;

/// <summary>Wbudowane makra 1-klik — skróty whitelisty (nie drag-drop edytor).</summary>
public static class MacroCatalog
{
    public static IReadOnlyList<MacroDefinition> BuiltIn { get; } = CreateBuiltIn();

    private static List<MacroDefinition> CreateBuiltIn()
    {
        var list = new List<MacroDefinition>
        {
            MacroDefinition.From(
                "Operaty: Raport działek",
                MacroModule.Operaty,
                "Uruchamia wbudowany workflow Raport działek (CSV→tabela→PDF).",
                (MacroActionIds.RunWorkflowByName, Dict("name", "Raport działek"))),

            MacroDefinition.From(
                "Operaty: Faza2 Analizy/BIM-lite",
                MacroModule.Operaty,
                "Workflow: punkty → count-in-polygon → aspect → extrude.",
                (MacroActionIds.RunWorkflowByName, Dict("name", "Faza2 Analizy/BIM-lite"))),

            MacroDefinition.From(
                "Modelowanie: Ściany→podłogi→dach (detect+auto)",
                MacroModule.Modelowanie,
                "Detekcja + automodel Wall/Floor/Roof z chmury projektu (lub demo).",
                (MacroActionIds.ObjectLibDetectThenAutoModel, Dict("categories", "Wall,Floor,Roof"))),

            MacroDefinition.From(
                "Modelowanie: Tory + stal + podesty",
                MacroModule.Modelowanie,
                "ObjectLib Track/Steel/SteelPlatform — detect + automodel.",
                (MacroActionIds.ObjectLibDetectThenAutoModel, Dict("categories", "Track,Steel,SteelPlatform"))),

            MacroDefinition.From(
                "Modelowanie: BIM batch detect",
                MacroModule.Modelowanie,
                "Batch detekcji: Wall, Floor, Roof, Pipe, Column, Opening, Mass, Track, Space, Ramp.",
                (MacroActionIds.ObjectLibDetectBatch, Dict(
                    "categories",
                    "Wall,Floor,Roof,Pipe,Column,Opening,Mass,Track,Space,Ramp"))),

            MacroDefinition.From(
                "Modelowanie: MEP lite (rury+stal+słupy)",
                MacroModule.Modelowanie,
                "Pipe cylinder-v3.2 (size/h-v) + Steel-v3.1 (bright) + Column-v3.1.",
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Pipe))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Steel))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Column)))),

            MacroDefinition.From(
                "Modelowanie: Rury + otwory",
                MacroModule.Modelowanie,
                "Detekcja cylindrów (Pipe) i otworów w ścianach (Opening v3).",
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Pipe))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Opening)))),

            MacroDefinition.From(
                "Modelowanie: Słupy + krawężniki",
                MacroModule.Modelowanie,
                "Detekcja Column (v3 kołowość) + Curb (linear-v3) + merge bliskich.",
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Column))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Curb))),
                (MacroActionIds.ObjectLibMergeClose, Dict("meters", "1.5"))),

            MacroDefinition.From(
                "Modelowanie: Ściany + otwory",
                MacroModule.Modelowanie,
                "Wall-v3.1 strips + Opening wall-gap-v3.1 (door/window) + merge ≤2 m.",
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Wall))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Opening))),
                (MacroActionIds.ObjectLibMergeClose, Dict("meters", "2.0"))),

            MacroDefinition.From(
                "Modelowanie: Pojazdy + roślinność",
                MacroModule.Modelowanie,
                "ASPRS Vehicle/Vegetation detect v3 (box / wysokość).",
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Vehicle))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Vegetation))),
                (MacroActionIds.ObjectLibMergeClose, Dict("meters", "1.2"))),

            MacroDefinition.From(
                "Modelowanie: Dach + sufit + przestrzenie",
                MacroModule.Modelowanie,
                "Roof-v3.1 pitch kind + Ceiling size + Space-v3.1 clearHeight kind.",
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Roof))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Ceiling))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Space)))),

            MacroDefinition.From(
                "Modelowanie: Podłogi + sufity",
                MacroModule.Modelowanie,
                "Floor + Ceiling horiz-plane-v3 (Ground/Building class pref).",
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Floor))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Ceiling))),
                (MacroActionIds.ObjectLibMergeClose, Dict("meters", "2.0"))),

            MacroDefinition.From(
                "Modelowanie: Teren + rampy + krawężniki",
                MacroModule.Modelowanie,
                "Terrain-v3.1 flatness + Ramp-v3.1 access + Curb-v3.2 Road↔Sidewalk.",
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Terrain))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Ramp))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Curb)))),

            MacroDefinition.From(
                "Modelowanie: Szyny + tory (gauge)",
                MacroModule.Modelowanie,
                "Rail-v3.1 span + Track gauge (~1435 mm) + merge.",
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Rail))),
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Track))),
                (MacroActionIds.ObjectLibMergeClose, Dict("meters", "1.0"))),

            MacroDefinition.From(
                "Modelowanie: Bryły budynków (Mass)",
                MacroModule.Modelowanie,
                "Mass-v3.1 footprint + storeys/size (ASPRS Building / height) + merge.",
                (MacroActionIds.ObjectLibDetectCategory, Dict("category", nameof(ObjectLibCategory.Mass))),
                (MacroActionIds.ObjectLibMergeClose, Dict("meters", "3.0"))),

            MacroDefinition.From(
                "Analizy: Faza2 BIM-lite (via workflow)",
                MacroModule.Analizy,
                "Uruchamia workflow Faza2 Analizy/BIM-lite z whitelisty.",
                (MacroActionIds.RunWorkflowByName, Dict("name", "Faza2 Analizy/BIM-lite"))),

            MacroDefinition.From(
                "Drony: Szachownica → Zhang-lite",
                MacroModule.Drony,
                "Synth board (noise + rot5°) detect v3.1 → multi-view Zhang-lite (Umeyama residual).",
                (MacroActionIds.ChessboardCalibDemo, null)),

            MacroDefinition.From(
                "Shared: Eksport katalogu makr JSON",
                MacroModule.Shared,
                "Zapis MacroCatalog.BuiltIn do macros-catalog.json (dokumentacja / batch).",
                (MacroActionIds.ExportMacroCatalogJson, null)),

            MacroDefinition.From(
                "Drony: Pakiet produktów post-flight",
                MacroModule.Drony,
                "Demo pakietu DSM/DTM/NMPT/TIN/mesh z chmury dense.",
                (MacroActionIds.PostFlightProductsDemo, null)),

            MacroDefinition.From(
                "Skanery: Klasyfikacja Hybrid",
                MacroModule.Skanery,
                "GeoAppHybrid classify na chmurze projektu / synth smoke.",
                (MacroActionIds.ClassifyCloudHybrid, null)),

            MacroDefinition.From(
                "Shared: Smoke detekcji (tory/otwory/szachownica)",
                MacroModule.Shared,
                "Regresja detect v3.2: track gauge, wall strip, door/window size, roof pitch, ramp access, space clearH, rail span, terrain flatness, mass storeys, pipe size, steel/platform, veh/veg kind + chessboard/Zhang.",
                (MacroActionIds.DetectImproveSmoke, null))
        };

        foreach (var m in list)
            m.Validate();
        return list;
    }

    public static IEnumerable<MacroDefinition> ForModule(MacroModule module) =>
        BuiltIn
            .Where(m => m.Module == module || m.Module == MacroModule.Shared)
            .OrderBy(m => m.Module == MacroModule.Shared ? 1 : 0)
            .ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase);

    public static MacroDefinition? FindByName(string name) =>
        BuiltIn.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));

    public static MacroDefinition? FindById(string id) =>
        BuiltIn.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    private static Dictionary<string, string> Dict(string k, string v) =>
        new(StringComparer.OrdinalIgnoreCase) { [k] = v };

    private static Dictionary<string, string> Dict(string k1, string v1, string k2, string v2) =>
        new(StringComparer.OrdinalIgnoreCase) { [k1] = v1, [k2] = v2 };
}
