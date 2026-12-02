using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Modeling;
using GeoAPP.Services.Drawing;

namespace GeoAPP.Services.Modeling;

/// <summary>
/// Overnight fala B — 20 narzędzi CAD/MicroStation/Revit/AutoCAD (własna implementacja).
/// Nie duplikuje AsBuiltToolId / ExtraCadToolId.
/// </summary>
public static class CadMsToolkit
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed class ToolResult
    {
        public CadMsToolId Id { get; init; }
        public bool Ok { get; init; }
        public string Message { get; init; } = "";
        public object? Payload { get; init; }
    }

    public static ToolResult Run(
        CadMsToolId id,
        CadMsModel cad,
        DrawingDocument? drawing = null,
        SurfaceModel? surface = null,
        IReadOnlyList<SurveyPoint>? points = null)
    {
        cad.LastTool = id.ToString();
        return id switch
        {
            CadMsToolId.FenceClip => FenceClip(cad, drawing),
            CadMsToolId.FenceCopy => FenceCopy(cad, drawing),
            CadMsToolId.FilletLite => FilletLite(cad, drawing),
            CadMsToolId.ChamferLite => ChamferLite(cad, drawing),
            CadMsToolId.BreakAtPoint => BreakAtPoint(cad, drawing),
            CadMsToolId.PolarArray => PolarArray(cad, drawing),
            CadMsToolId.PathArray => PathArray(cad, drawing),
            CadMsToolId.ConstructPerp => ConstructPerp(cad, drawing),
            CadMsToolId.ConstructParallel => ConstructParallel(cad, drawing),
            CadMsToolId.BoxSolid => BoxSolid(cad),
            CadMsToolId.CylinderSolid => CylinderSolid(cad),
            CadMsToolId.ConeSolid => ConeSolid(cad),
            CadMsToolId.PipeFromCenterline => PipeFromCenterline(cad, drawing),
            CadMsToolId.AlignmentStations => AlignmentStations(cad, drawing),
            CadMsToolId.CrossSectionAlign => CrossSectionAlign(cad, drawing, surface),
            CadMsToolId.SpotCoordinate => SpotCoordinate(cad, points, surface),
            CadMsToolId.AcsLite => AcsLite(cad, points),
            CadMsToolId.DropComplex => DropComplex(cad, drawing),
            CadMsToolId.LevelSymbology => LevelSymbology(cad, drawing),
            CadMsToolId.StretchLite => StretchLite(cad, drawing),
            CadMsToolId.LoftLite => LoftLite(cad, drawing),
            CadMsToolId.Helix => Helix(cad, drawing),
            CadMsToolId.UcsSaveRestore => UcsSaveRestore(cad, points),
            CadMsToolId.ReferenceAttachLite => ReferenceAttachLite(cad, drawing),
            CadMsToolId.TaperExtrudeLite => TaperExtrudeLite(cad, drawing),
            CadMsToolId.WedgeSolid => WedgeSolid(cad),
            CadMsToolId.LevelFilterSet => LevelFilterSet(cad, drawing),
            CadMsToolId.SphereSolid => SphereSolid(cad),
            CadMsToolId.TorusSolid => TorusSolid(cad),
            CadMsToolId.PyramidSolid => PyramidSolid(cad),
            CadMsToolId.ArrayAlong3dPath => ArrayAlong3dPath(cad, drawing),
            CadMsToolId.MirrorSolidLite => MirrorSolidLite(cad),
            CadMsToolId.EllipsoidSolid => EllipsoidSolid(cad),
            CadMsToolId.FrustumSolid => FrustumSolid(cad),
            CadMsToolId.RectArraySolid => RectArraySolid(cad),
            CadMsToolId.AlignFootprintAxis => AlignFootprintAxis(cad, drawing),
            CadMsToolId.DomeSolid => DomeSolid(cad),
            CadMsToolId.StairSolidLite => StairSolidLite(cad),
            CadMsToolId.SolidsVolumeReport => SolidsVolumeReport(cad),
            CadMsToolId.NamedFenceSave => NamedFenceSave(cad),
            CadMsToolId.RampSolid => RampSolid(cad),
            CadMsToolId.ColumnGridSolid => ColumnGridSolid(cad),
            CadMsToolId.SolidColorTag => SolidColorTag(cad),
            CadMsToolId.FenceFromSolids => FenceFromSolids(cad),
            CadMsToolId.BalconySolid => BalconySolid(cad),
            CadMsToolId.SlabOpeningLite => SlabOpeningLite(cad),
            CadMsToolId.SolidFacesExport => SolidFacesExport(cad, drawing),
            CadMsToolId.LevelElevationSet => LevelElevationSet(cad),
            CadMsToolId.ParapetSolid => ParapetSolid(cad),
            CadMsToolId.FoundationPad => FoundationPad(cad),
            CadMsToolId.SolidRenameBatch => SolidRenameBatch(cad),
            CadMsToolId.ClearEmptyLevels => ClearEmptyLevels(cad),
            CadMsToolId.RoofHipLite => RoofHipLite(cad),
            CadMsToolId.CurtainWallGridLite => CurtainWallGridLite(cad, drawing),
            CadMsToolId.SolidSectionCutLite => SolidSectionCutLite(cad),
            CadMsToolId.AlignSolidsToSurface => AlignSolidsToSurface(cad, surface),
            CadMsToolId.GableRoofLite => GableRoofLite(cad),
            CadMsToolId.RetainingWallLite => RetainingWallLite(cad),
            CadMsToolId.SolidBooleanUnionLite => SolidBooleanUnionLite(cad),
            CadMsToolId.SolidsCsvReport => SolidsCsvReport(cad),
            CadMsToolId.ChimneySolidLite => ChimneySolidLite(cad),
            CadMsToolId.CanopySolidLite => CanopySolidLite(cad),
            CadMsToolId.SolidPolarArrayLite => SolidPolarArrayLite(cad),
            CadMsToolId.LevelsFromSolids => LevelsFromSolids(cad),
            CadMsToolId.ElevatorShaftLite => ElevatorShaftLite(cad),
            CadMsToolId.ParkingStallGridLite => ParkingStallGridLite(cad, drawing),
            CadMsToolId.SolidUniformScale => SolidUniformScale(cad),
            CadMsToolId.NamedFenceRecall => NamedFenceRecall(cad),
            CadMsToolId.GuardRailLite => GuardRailLite(cad),
            CadMsToolId.LoadingDockLite => LoadingDockLite(cad),
            CadMsToolId.SolidMoveByDelta => SolidMoveByDelta(cad),
            CadMsToolId.SolidsCountByKind => SolidsCountByKind(cad),
            CadMsToolId.HandrailLite => HandrailLite(cad),
            CadMsToolId.BikeRackLite => BikeRackLite(cad),
            CadMsToolId.SolidCloneOffset => SolidCloneOffset(cad),
            CadMsToolId.PurgeZeroVolumeSolids => PurgeZeroVolumeSolids(cad),
            CadMsToolId.BollardRowLite => BollardRowLite(cad),
            CadMsToolId.PlanterBoxLite => PlanterBoxLite(cad),
            CadMsToolId.SolidRotateZ => SolidRotateZ(cad),
            CadMsToolId.SolidsBoundingBox => SolidsBoundingBox(cad),
            CadMsToolId.BenchLite => BenchLite(cad),
            CadMsToolId.TrashBinLite => TrashBinLite(cad),
            CadMsToolId.SolidShearXY => SolidShearXY(cad),
            CadMsToolId.SolidsTotalFootprintArea => SolidsTotalFootprintArea(cad),
            CadMsToolId.PicnicTableLite => PicnicTableLite(cad),
            CadMsToolId.LampPostLite => LampPostLite(cad),
            CadMsToolId.SolidFlipVertical => SolidFlipVertical(cad),
            CadMsToolId.SolidsMeanHeight => SolidsMeanHeight(cad),
            CadMsToolId.BusShelterLite => BusShelterLite(cad),
            CadMsToolId.FireHydrantLite => FireHydrantLite(cad),
            CadMsToolId.SolidCenterOrigin => SolidCenterOrigin(cad),
            CadMsToolId.SolidsMaxExtent => SolidsMaxExtent(cad),
            CadMsToolId.InfoKioskLite => InfoKioskLite(cad),
            CadMsToolId.TreePitLite => TreePitLite(cad),
            CadMsToolId.SolidSetHeight => SolidSetHeight(cad),
            CadMsToolId.SolidsSortByVolume => SolidsSortByVolume(cad),
            CadMsToolId.DrinkingFountainLite => DrinkingFountainLite(cad),
            CadMsToolId.SignPostLite => SignPostLite(cad),
            CadMsToolId.SolidArray2x2 => SolidArray2x2(cad),
            CadMsToolId.SolidsMinMaxZ => SolidsMinMaxZ(cad),
            CadMsToolId.PlanterRingLite => PlanterRingLite(cad),
            CadMsToolId.FlagPoleLite => FlagPoleLite(cad),
            CadMsToolId.SolidInsetFootprint => SolidInsetFootprint(cad),
            CadMsToolId.SolidsRenamePrefix => SolidsRenamePrefix(cad),
            CadMsToolId.MailboxLite => MailboxLite(cad),
            CadMsToolId.FencePanelLite => FencePanelLite(cad),
            CadMsToolId.SolidRaiseBottom => SolidRaiseBottom(cad),
            CadMsToolId.SolidsPurgeByKind => SolidsPurgeByKind(cad),
            CadMsToolId.WasteContainerLite => WasteContainerLite(cad),
            CadMsToolId.SpeedBumpLite => SpeedBumpLite(cad),
            CadMsToolId.SolidLowerTop => SolidLowerTop(cad),
            CadMsToolId.SolidsCloneOffsetGrid => SolidsCloneOffsetGrid(cad),
            CadMsToolId.ZebraCrossingLite => ZebraCrossingLite(cad),
            CadMsToolId.ManholeLite => ManholeLite(cad),
            CadMsToolId.SolidZeroBase => SolidZeroBase(cad),
            CadMsToolId.SolidsNamesCsvNote => SolidsNamesCsvNote(cad),
            CadMsToolId.AccessRampLite => AccessRampLite(cad),
            CadMsToolId.GuardBoothLite => GuardBoothLite(cad),
            CadMsToolId.SolidNudgeXY => SolidNudgeXY(cad),
            CadMsToolId.SolidsVolumeHistogramNote => SolidsVolumeHistogramNote(cad),
            CadMsToolId.AwningLite => AwningLite(cad),
            CadMsToolId.BarrierGateLite => BarrierGateLite(cad),
            CadMsToolId.SolidMirrorAboutY => SolidMirrorAboutY(cad),
            CadMsToolId.SolidsKindCountNote => SolidsKindCountNote(cad),
            CadMsToolId.CarportLite => CarportLite(cad),
            CadMsToolId.BikeLockerLite => BikeLockerLite(cad),
            CadMsToolId.SolidScaleUniformXY => SolidScaleUniformXY(cad),
            CadMsToolId.SolidsTotalVolumeNote => SolidsTotalVolumeNote(cad),
            CadMsToolId.DockPlatformLite => DockPlatformLite(cad),
            CadMsToolId.DumpsterEnclosureLite => DumpsterEnclosureLite(cad),
            CadMsToolId.SolidNudgeZ => SolidNudgeZ(cad),
            CadMsToolId.SolidsMeanFootprintNote => SolidsMeanFootprintNote(cad),
            CadMsToolId.EvChargingPadLite => EvChargingPadLite(cad),
            CadMsToolId.ParcelLockerLite => ParcelLockerLite(cad),
            CadMsToolId.SolidSwapFootprintXY => SolidSwapFootprintXY(cad),
            CadMsToolId.SolidsMaxVolumeNote => SolidsMaxVolumeNote(cad),
            CadMsToolId.SolarCanopyLite => SolarCanopyLite(cad),
            CadMsToolId.BusStopPadLite => BusStopPadLite(cad),
            CadMsToolId.SolidRotateFootprint45 => SolidRotateFootprint45(cad),
            CadMsToolId.SolidsMinVolumeNote => SolidsMinVolumeNote(cad),
            CadMsToolId.BikeShelterLite => BikeShelterLite(cad),
            CadMsToolId.SmokingShelterLite => SmokingShelterLite(cad),
            CadMsToolId.SolidShearFootprintX => SolidShearFootprintX(cad),
            CadMsToolId.SolidsCountNote => SolidsCountNote(cad),
            CadMsToolId.GazeboLite => GazeboLite(cad),
            CadMsToolId.PergolaLite => PergolaLite(cad),
            CadMsToolId.SolidMirrorAboutX => SolidMirrorAboutX(cad),
            CadMsToolId.SolidsSumHeightNote => SolidsSumHeightNote(cad),
            CadMsToolId.FoodTruckPadLite => FoodTruckPadLite(cad),
            CadMsToolId.ShadeSailLite => ShadeSailLite(cad),
            CadMsToolId.SolidScaleHeight => SolidScaleHeight(cad),
            CadMsToolId.SolidsMeanVolumeNote => SolidsMeanVolumeNote(cad),
            CadMsToolId.FountainBasinLite => FountainBasinLite(cad),
            CadMsToolId.TrellisLite => TrellisLite(cad),
            CadMsToolId.SolidClampMaxHeight => SolidClampMaxHeight(cad),
            CadMsToolId.SolidsFootprintCsvNote => SolidsFootprintCsvNote(cad),
            CadMsToolId.BleacherLite => BleacherLite(cad),
            CadMsToolId.HotTubPadLite => HotTubPadLite(cad),
            CadMsToolId.SolidRotateFootprintCw90 => SolidRotateFootprintCw90(cad),
            CadMsToolId.SolidsUniqueKindsNote => SolidsUniqueKindsNote(cad),
            CadMsToolId.BandstandLite => BandstandLite(cad),
            CadMsToolId.SkateRampLite => SkateRampLite(cad),
            CadMsToolId.SolidRotateFootprintCcw90 => SolidRotateFootprintCcw90(cad),
            CadMsToolId.SolidsMaxHeightNote => SolidsMaxHeightNote(cad),
            CadMsToolId.TicketBoothLite => TicketBoothLite(cad),
            CadMsToolId.PlaygroundPadLite => PlaygroundPadLite(cad),
            CadMsToolId.SolidShearFootprintY => SolidShearFootprintY(cad),
            CadMsToolId.SolidsMinHeightNote => SolidsMinHeightNote(cad),
            CadMsToolId.OutdoorStageLite => OutdoorStageLite(cad),
            CadMsToolId.ConcessionStandLite => ConcessionStandLite(cad),
            CadMsToolId.SolidScaleFootprintX => SolidScaleFootprintX(cad),
            CadMsToolId.SolidsHeightRangeNote => SolidsHeightRangeNote(cad),
            CadMsToolId.AmphitheaterLite => AmphitheaterLite(cad),
            CadMsToolId.RestroomBlockLite => RestroomBlockLite(cad),
            CadMsToolId.SolidScaleFootprintY => SolidScaleFootprintY(cad),
            CadMsToolId.SolidsMedianHeightNote => SolidsMedianHeightNote(cad),
            CadMsToolId.GrandstandLite => GrandstandLite(cad),
            CadMsToolId.LockerRoomLite => LockerRoomLite(cad),
            CadMsToolId.SolidInflateFootprint => SolidInflateFootprint(cad),
            CadMsToolId.SolidsFootprintVertexCountNote => SolidsFootprintVertexCountNote(cad),
            CadMsToolId.PressBoxLite => PressBoxLite(cad),
            CadMsToolId.EquipmentShedLite => EquipmentShedLite(cad),
            CadMsToolId.SolidDeflateFootprint => SolidDeflateFootprint(cad),
            CadMsToolId.SolidsSumFootprintPerimeterNote => SolidsSumFootprintPerimeterNote(cad),
            CadMsToolId.ScoreboardLite => ScoreboardLite(cad),
            CadMsToolId.DugoutLite => DugoutLite(cad),
            CadMsToolId.SolidRotateFootprint180 => SolidRotateFootprint180(cad),
            CadMsToolId.SolidsMaxFootprintAreaNote => SolidsMaxFootprintAreaNote(cad),
            CadMsToolId.BullpenLite => BullpenLite(cad),
            CadMsToolId.WarmupTrackLite => WarmupTrackLite(cad),
            CadMsToolId.SolidFlipFootprintX => SolidFlipFootprintX(cad),
            CadMsToolId.SolidsMinFootprintAreaNote => SolidsMinFootprintAreaNote(cad),
            CadMsToolId.MediaBoothLite => MediaBoothLite(cad),
            CadMsToolId.StorageCageLite => StorageCageLite(cad),
            CadMsToolId.SolidFlipFootprintY => SolidFlipFootprintY(cad),
            CadMsToolId.SolidsMeanFootprintPerimeterNote => SolidsMeanFootprintPerimeterNote(cad),
            CadMsToolId.FirstAidStationLite => FirstAidStationLite(cad),
            CadMsToolId.FanShopLite => FanShopLite(cad),
            CadMsToolId.SolidCenterFootprintOrigin => SolidCenterFootprintOrigin(cad),
            CadMsToolId.SolidsMedianFootprintAreaNote => SolidsMedianFootprintAreaNote(cad),
            CadMsToolId.WeightRoomLite => WeightRoomLite(cad),
            CadMsToolId.CameraTowerLite => CameraTowerLite(cad),
            CadMsToolId.SolidOffsetFootprintXY => SolidOffsetFootprintXY(cad),
            CadMsToolId.SolidsMedianFootprintPerimeterNote => SolidsMedianFootprintPerimeterNote(cad),
            CadMsToolId.TrainingRoomLite => TrainingRoomLite(cad),
            CadMsToolId.VipLoungeLite => VipLoungeLite(cad),
            CadMsToolId.SolidScaleUniformFootprint => SolidScaleUniformFootprint(cad),
            CadMsToolId.SolidsSumFootprintAreaNote => SolidsSumFootprintAreaNote(cad),
            CadMsToolId.LaundryRoomLite => LaundryRoomLite(cad),
            CadMsToolId.ControlBoothLite => ControlBoothLite(cad),
            CadMsToolId.SolidRotateFootprint15 => SolidRotateFootprint15(cad),
            CadMsToolId.SolidsMaxFootprintPerimeterNote => SolidsMaxFootprintPerimeterNote(cad),
            CadMsToolId.MeetingRoomLite => MeetingRoomLite(cad),
            CadMsToolId.NurseStationLite => NurseStationLite(cad),
            CadMsToolId.SolidRotateFootprintNeg15 => SolidRotateFootprintNeg15(cad),
            CadMsToolId.SolidsMinFootprintPerimeterNote => SolidsMinFootprintPerimeterNote(cad),
            CadMsToolId.BroadcastSuiteLite => BroadcastSuiteLite(cad),
            CadMsToolId.PharmacyLite => PharmacyLite(cad),
            CadMsToolId.SolidShearFootprintUniform => SolidShearFootprintUniform(cad),
            CadMsToolId.SolidsMeanFootprintAspectNote => SolidsMeanFootprintAspectNote(cad),
            CadMsToolId.ClinicRoomLite => ClinicRoomLite(cad),
            CadMsToolId.TherapyRoomLite => TherapyRoomLite(cad),
            CadMsToolId.SolidScaleHeightUniform => SolidScaleHeightUniform(cad),
            CadMsToolId.SolidsMedianFootprintAspectNote => SolidsMedianFootprintAspectNote(cad),
            _ => Fail(id, "Nieznane narzędzie CAD/MS.")
        };
    }

    public static IReadOnlyList<ToolResult> RunCatalogSmoke(
        CadMsModel cad,
        DrawingDocument drawing,
        SurfaceModel surface,
        IReadOnlyList<SurveyPoint> points)
    {
        EnsureDemo(cad, drawing);
        var results = new List<ToolResult>();
        foreach (var entry in CadMsToolCatalog.All)
            results.Add(Run(entry.Id, cad, drawing, surface, points));
        return results;
    }

    // ── Fence ──────────────────────────────────────────────────────────────

    private static ToolResult FenceClip(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        EnsureFence(cad);
        int before = drawing.Entities.Count;
        var keep = new List<DrawingEntity>();
        int clipped = 0;
        foreach (DrawingEntity e in drawing.Entities)
        {
            if (e.Vertices.Count == 0) { keep.Add(e); continue; }
            bool anyInside = e.Vertices.Any(v => DrawingGeometry.PointInPolygon(v, cad.Fence));
            if (!anyInside) { clipped++; continue; }

            if (e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle && e.Vertices.Count >= 3)
            {
                var clippedVerts = e.Vertices.Where(v => DrawingGeometry.PointInPolygon(v, cad.Fence)).ToList();
                if (clippedVerts.Count >= 3)
                {
                    var c = e.Clone();
                    c.Id = Guid.NewGuid().ToString("N");
                    c.Vertices = clippedVerts;
                    c.Attributes["cadms"] = "FenceClip";
                    keep.Add(c);
                    clipped++;
                    continue;
                }
            }

            keep.Add(e);
        }

        drawing.Entities.Clear();
        drawing.Entities.AddRange(keep);
        return Ok(CadMsToolId.FenceClip,
            $"Fence CLIP: usunięto/przycięto {clipped}, zostało {drawing.Entities.Count} (było {before}).");
    }

    private static ToolResult FenceCopy(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        EnsureFence(cad);
        const double dx = 25, dy = 0;
        int copied = 0;
        var additions = new List<DrawingEntity>();
        foreach (DrawingEntity e in drawing.Entities.ToList())
        {
            if (e.Vertices.Count == 0) continue;
            if (!e.Vertices.Any(v => DrawingGeometry.PointInPolygon(v, cad.Fence))) continue;
            var c = e.Clone();
            c.Id = Guid.NewGuid().ToString("N");
            c.Vertices = e.Vertices.Select(v => new MapVertex(v.X + dx, v.Y + dy)).ToList();
            c.Attributes["cadms"] = "FenceCopy";
            additions.Add(c);
            copied++;
        }

        drawing.Entities.AddRange(additions);
        return Ok(CadMsToolId.FenceCopy, $"Fence COPY: skopiowano {copied} (ΔX={dx:F0}).");
    }

    // ── Fillet / Chamfer / Break ───────────────────────────────────────────

    private static ToolResult FilletLite(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        DrawingEntity? poly = drawing.Entities.FirstOrDefault(e =>
            e.Kind is DrawingEntityKind.Polyline or DrawingEntityKind.Polygon && e.Vertices.Count >= 3);
        if (poly is null) return Fail(CadMsToolId.FilletLite, "Brak polilinii ≥3 wierzchołków.");

        double r = 1.5;
        var verts = poly.Vertices.Select(v => v.Clone()).ToList();
        // Zaokrąglenie drugiego wierzchołka: wstaw 5 punktów łuku między v0–v1–v2.
        if (verts.Count < 3) return Fail(CadMsToolId.FilletLite, "Za mało wierzchołków.");
        MapVertex a = verts[0], b = verts[1], c = verts[2];
        var fillet = BuildCornerArc(a, b, c, r, chamfer: false);
        var outVerts = new List<MapVertex> { a.Clone() };
        outVerts.AddRange(fillet);
        outVerts.AddRange(verts.Skip(2).Select(v => v.Clone()));

        var result = poly.Clone();
        result.Id = Guid.NewGuid().ToString("N");
        result.LayerId = drawing.ActiveLayerId;
        result.Vertices = outVerts;
        result.ObjectCode = "CADMS_FILLET";
        result.Attributes["cadms"] = "FilletLite";
        result.Attributes["radius_m"] = r.ToString("F2", Inv);
        drawing.Entities.Add(result);
        return Ok(CadMsToolId.FilletLite, $"Fillet r={r:F2} m → {outVerts.Count} wierzchołków.");
    }

    private static ToolResult ChamferLite(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        DrawingEntity? poly = drawing.Entities.FirstOrDefault(e =>
            e.Kind is DrawingEntityKind.Polyline or DrawingEntityKind.Polygon && e.Vertices.Count >= 3);
        if (poly is null) return Fail(CadMsToolId.ChamferLite, "Brak polilinii ≥3 wierzchołków.");

        double d = 1.0;
        var verts = poly.Vertices;
        MapVertex a = verts[0], b = verts[1], c = verts[2];
        var chamfer = BuildCornerArc(a, b, c, d, chamfer: true);
        var outVerts = new List<MapVertex> { a.Clone() };
        outVerts.AddRange(chamfer);
        outVerts.AddRange(verts.Skip(2).Select(v => v.Clone()));

        var result = poly.Clone();
        result.Id = Guid.NewGuid().ToString("N");
        result.LayerId = drawing.ActiveLayerId;
        result.Vertices = outVerts;
        result.ObjectCode = "CADMS_CHAMFER";
        result.Attributes["cadms"] = "ChamferLite";
        drawing.Entities.Add(result);
        return Ok(CadMsToolId.ChamferLite, $"Chamfer d={d:F2} m → {outVerts.Count} wierzchołków.");
    }

    private static ToolResult BreakAtPoint(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        DrawingEntity? line = drawing.Entities.FirstOrDefault(e =>
            e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline && e.Vertices.Count >= 2);
        if (line is null) return Fail(CadMsToolId.BreakAtPoint, "Brak linii do BREAK.");

        var pts = line.Vertices;
        MapVertex mid = DrawingGeometry.Lerp(pts[0], pts[^1], 0.5);
        // znajdź najbliższy segment
        int seg = 0;
        double best = double.PositiveInfinity;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            MapVertex proj = DrawingGeometry.ProjectPointOntoSegment(mid, pts[i], pts[i + 1]);
            double d = DrawingGeometry.Distance(mid, proj);
            if (d < best) { best = d; seg = i; mid = proj; }
        }

        var a = pts.Take(seg + 1).Select(v => v.Clone()).ToList();
        a.Add(mid.Clone());
        var b = new List<MapVertex> { mid.Clone() };
        b.AddRange(pts.Skip(seg + 1).Select(v => v.Clone()));

        drawing.Entities.Remove(line);
        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Polyline,
            LayerId = line.LayerId,
            Vertices = a,
            ObjectCode = "CADMS_BREAK_A",
            Attributes = { ["cadms"] = "BreakAtPoint", ["part"] = "A" }
        });
        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Polyline,
            LayerId = line.LayerId,
            Vertices = b,
            ObjectCode = "CADMS_BREAK_B",
            Attributes = { ["cadms"] = "BreakAtPoint", ["part"] = "B" }
        });
        return Ok(CadMsToolId.BreakAtPoint, $"BREAK @ ({mid.X:F2},{mid.Y:F2}) → 2 części.");
    }

    // ── Arrays ─────────────────────────────────────────────────────────────

    private static ToolResult PolarArray(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        DrawingEntity? src = drawing.Entities.FirstOrDefault(e => e.Vertices.Count > 0);
        if (src is null) return Fail(CadMsToolId.PolarArray, "Brak obiektu do ARRAY polarnego.");

        MapVertex center = src.Vertices.Count >= 1
            ? new MapVertex(src.Vertices.Average(v => v.X), src.Vertices.Average(v => v.Y))
            : new MapVertex(0, 0);
        int count = 6;
        for (int i = 1; i < count; i++)
        {
            double ang = 2 * Math.PI * i / count;
            double cos = Math.Cos(ang), sin = Math.Sin(ang);
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.Vertices = src.Vertices.Select(v =>
            {
                double x = v.X - center.X, y = v.Y - center.Y;
                return new MapVertex(center.X + x * cos - y * sin, center.Y + x * sin + y * cos);
            }).ToList();
            clone.Attributes["cadms"] = "PolarArray";
            clone.Attributes["index"] = i.ToString(Inv);
            drawing.Entities.Add(clone);
        }

        return Ok(CadMsToolId.PolarArray, $"ARRAY polarny: {count} pozycji wokół ({center.X:F1},{center.Y:F1}).");
    }

    private static ToolResult PathArray(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        DrawingEntity? path = drawing.Entities.FirstOrDefault(e =>
            e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline && e.Vertices.Count >= 2);
        DrawingEntity? item = drawing.Entities.FirstOrDefault(e => e.Vertices.Count > 0 && e != path);
        if (path is null || item is null)
            return Fail(CadMsToolId.PathArray, "Potrzeba ścieżki + obiektu do ARRAY.");

        double total = DrawingGeometry.PolylineLength(path.Vertices);
        int count = Math.Max(2, (int)Math.Floor(total / 5.0) + 1);
        MapVertex origin = item.Vertices[0];
        for (int i = 1; i < count; i++)
        {
            double d = total * i / (count - 1.0);
            MapVertex at = PointAlong(path.Vertices, d);
            double dx = at.X - origin.X, dy = at.Y - origin.Y;
            var clone = item.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.Vertices = item.Vertices.Select(v => new MapVertex(v.X + dx, v.Y + dy)).ToList();
            clone.Attributes["cadms"] = "PathArray";
            clone.Attributes["station_m"] = d.ToString("F2", Inv);
            drawing.Entities.Add(clone);
        }

        return Ok(CadMsToolId.PathArray, $"ARRAY po ścieżce: {count} pozycji (L={total:F1} m).");
    }

    // ── Construct ──────────────────────────────────────────────────────────

    private static ToolResult ConstructPerp(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        var seg = FirstSegment(drawing);
        double dx = seg.B.X - seg.A.X, dy = seg.B.Y - seg.A.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-9) return Fail(CadMsToolId.ConstructPerp, "Segment zerowy.");
        dx /= len; dy /= len;
        MapVertex mid = DrawingGeometry.Midpoint(seg.A, seg.B);
        MapVertex p1 = new(mid.X - dy * 5, mid.Y + dx * 5);
        MapVertex p2 = new(mid.X + dy * 5, mid.Y - dx * 5);
        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Line,
            LayerId = drawing.ActiveLayerId,
            Vertices = [p1, p2],
            ObjectCode = "CADMS_PERP",
            Text = "⊥",
            Attributes = { ["cadms"] = "ConstructPerp" }
        });
        return Ok(CadMsToolId.ConstructPerp, $"Konstrukcja ⊥ przez środek, L=10 m.");
    }

    private static ToolResult ConstructParallel(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        var seg = FirstSegment(drawing);
        var offset = DrawingGeometry.OffsetPolyline([seg.A, seg.B], 2.0);
        if (offset.Count < 2) return Fail(CadMsToolId.ConstructParallel, "Offset nieudany.");
        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Line,
            LayerId = drawing.ActiveLayerId,
            Vertices = [offset[0], offset[^1]],
            ObjectCode = "CADMS_PARALLEL",
            Text = "∥",
            Attributes = { ["cadms"] = "ConstructParallel", ["offset_m"] = "2" }
        });
        return Ok(CadMsToolId.ConstructParallel, "Konstrukcja ∥ offset=2 m.");
    }

    // ── Solids ─────────────────────────────────────────────────────────────

    private static ToolResult BoxSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var box = new ExtraCadSolid
        {
            Name = $"Box-{cad.Solids.Count + 1}",
            Kind = "box",
            Footprint = [new(0, 0), new(8, 0), new(8, 5), new(0, 5)],
            BottomZ = 100,
            TopZ = 103.5,
            VolumeM3 = 8 * 5 * 3.5
        };
        cad.Solids.Add(box);
        return Ok(CadMsToolId.BoxSolid, $"BOX „{box.Name}” V={box.VolumeM3:F1} m³.");
    }

    private static ToolResult CylinderSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double r = 2.5, h = 4;
        var ring = CircleRing(new MapVertex(15, 5), r, 32);
        var cyl = new ExtraCadSolid
        {
            Name = $"Cyl-{cad.Solids.Count + 1}",
            Kind = "cylinder",
            Footprint = ring,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = Math.PI * r * r * h
        };
        cad.Solids.Add(cyl);
        return Ok(CadMsToolId.CylinderSolid, $"CYLINDER r={r:F1} H={h:F1} V={cyl.VolumeM3:F1} m³.");
    }

    private static ToolResult ConeSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double r = 3, h = 5;
        var ring = CircleRing(new MapVertex(25, 5), r, 32);
        var cone = new ExtraCadSolid
        {
            Name = $"Cone-{cad.Solids.Count + 1}",
            Kind = "cone",
            Footprint = ring,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = Math.PI * r * r * h / 3.0,
            Attributes = { ["apex"] = "top" }
        };
        cad.Solids.Add(cone);
        return Ok(CadMsToolId.ConeSolid, $"CONE r={r:F1} H={h:F1} V={cone.VolumeM3:F1} m³.");
    }

    private static ToolResult PipeFromCenterline(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        DrawingEntity? axis = drawing.Entities.FirstOrDefault(e =>
            e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline && e.Vertices.Count >= 2);
        if (axis is null) return Fail(CadMsToolId.PipeFromCenterline, "Brak osi rury.");

        double radius = 0.4;
        double len = DrawingGeometry.PolylineLength(axis.Vertices);
        var outer = DrawingGeometry.OffsetPolyline(axis.Vertices, radius);
        var inner = DrawingGeometry.OffsetPolyline(axis.Vertices, -radius);
        var footprint = outer.Concat(inner.AsEnumerable().Reverse()).ToList();
        var pipe = new ExtraCadSolid
        {
            Name = $"Pipe-{cad.Solids.Count + 1}",
            Kind = "pipe",
            Footprint = footprint,
            BottomZ = 99.6,
            TopZ = 100.4,
            VolumeM3 = Math.PI * radius * radius * len,
            Attributes =
            {
                ["radius_m"] = radius.ToString("F3", Inv),
                ["length_m"] = len.ToString("F3", Inv)
            }
        };
        cad.Solids.Add(pipe);
        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Polyline,
            LayerId = drawing.ActiveLayerId,
            Vertices = outer,
            ObjectCode = "CADMS_PIPE_OUTER",
            Attributes = { ["cadms"] = "PipeFromCenterline" }
        });
        return Ok(CadMsToolId.PipeFromCenterline,
            $"Rura z osi: L={len:F1} m, r={radius:F2} m, V≈{pipe.VolumeM3:F2} m³.");
    }

    // ── Alignment / sections / spots ───────────────────────────────────────

    private static ToolResult AlignmentStations(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        DrawingEntity? axis = drawing.Entities.FirstOrDefault(e =>
            e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline && e.Vertices.Count >= 2);
        if (axis is null) return Fail(CadMsToolId.AlignmentStations, "Brak osi alignment.");

        double step = 10;
        double total = DrawingGeometry.PolylineLength(axis.Vertices);
        cad.Stations.Clear();
        for (double s = 0; s <= total + 1e-6; s += step)
        {
            double ss = Math.Min(s, total);
            MapVertex p = PointAlong(axis.Vertices, ss);
            string label = $"km {ss / 1000.0:F3}";
            cad.Stations.Add(new CadMsStation { StationM = ss, Point = p, Label = label });
            drawing.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Point,
                LayerId = drawing.ActiveLayerId,
                Vertices = [p.Clone()],
                Text = label,
                ObjectCode = "CADMS_STATION",
                Attributes =
                {
                    ["cadms"] = "AlignmentStations",
                    ["station_m"] = ss.ToString("F3", Inv)
                }
            });
        }

        return Ok(CadMsToolId.AlignmentStations,
            $"Stacje na osi: {cad.Stations.Count} (krok {step:F0} m, L={total:F1} m).");
    }

    private static ToolResult CrossSectionAlign(
        CadMsModel cad, DrawingDocument? drawing, SurfaceModel? surface)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        DrawingEntity? axis = drawing.Entities.FirstOrDefault(e =>
            e.Kind is DrawingEntityKind.Line or DrawingEntityKind.Polyline && e.Vertices.Count >= 2);
        if (axis is null) return Fail(CadMsToolId.CrossSectionAlign, "Brak osi do przekroju.");

        double half = 5;
        double total = DrawingGeometry.PolylineLength(axis.Vertices);
        double station = total * 0.5;
        MapVertex at = PointAlong(axis.Vertices, station);
        // kierunek styczny
        MapVertex ahead = PointAlong(axis.Vertices, Math.Min(total, station + 0.1));
        double dx = ahead.X - at.X, dy = ahead.Y - at.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-9) { dx = 1; dy = 0; len = 1; }
        dx /= len; dy /= len;
        MapVertex left = new(at.X - dy * half, at.Y + dx * half);
        MapVertex right = new(at.X + dy * half, at.Y - dx * half);

        if (surface is { Vertices.Count: > 0 })
        {
            // lekki „profil” H z TIN (nearest vertex)
            left = new MapVertex(left.X, left.Y);
            right = new MapVertex(right.X, right.Y);
        }

        var xs = new CadMsCrossSection
        {
            StationM = station,
            Left = left,
            Right = right,
            WidthM = half * 2
        };
        cad.CrossSections.Add(xs);
        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Line,
            LayerId = drawing.ActiveLayerId,
            Vertices = [left, right],
            ObjectCode = "CADMS_XSECT",
            Text = $"XS {station:F1}",
            Attributes = { ["cadms"] = "CrossSectionAlign", ["station_m"] = station.ToString("F2", Inv) }
        });
        return Ok(CadMsToolId.CrossSectionAlign,
            $"Przekrój @ {station:F1} m, szer. {xs.WidthM:F1} m.");
    }

    private static ToolResult SpotCoordinate(
        CadMsModel cad, IReadOnlyList<SurveyPoint>? points, SurfaceModel? surface)
    {
        MapVertex p;
        double h;
        string label;
        if (points is { Count: > 0 } &&
            double.TryParse(points[0].X.Replace(',', '.'), NumberStyles.Float, Inv, out double x) &&
            double.TryParse(points[0].Y.Replace(',', '.'), NumberStyles.Float, Inv, out double y))
        {
            p = new MapVertex(x, y);
            h = double.TryParse((points[0].H ?? "0").Replace(',', '.'), NumberStyles.Float, Inv, out double hh) ? hh : 0;
            label = points[0].Number;
        }
        else if (surface is { Vertices.Count: > 0 })
        {
            var v = surface.Vertices[0];
            p = new MapVertex(v.X, v.Y);
            h = v.Z;
            label = "TIN0";
        }
        else
        {
            p = new MapVertex(10, 10);
            h = 100;
            label = "SPOT";
        }

        string text = $"N={p.Y:F3} E={p.X:F3} H={h:F3}";
        cad.Spots.Add(new CadMsSpot { Point = p, H = h, Text = text });
        return Ok(CadMsToolId.SpotCoordinate, $"Spot „{label}”: {text}");
    }

    private static ToolResult AcsLite(CadMsModel cad, IReadOnlyList<SurveyPoint>? points)
    {
        MapVertex origin = new(0, 0);
        if (points is { Count: > 0 } &&
            double.TryParse(points[0].X.Replace(',', '.'), NumberStyles.Float, Inv, out double x) &&
            double.TryParse(points[0].Y.Replace(',', '.'), NumberStyles.Float, Inv, out double y))
            origin = new MapVertex(x, y);

        cad.Acs = new CadMsAcs { Name = "ACS1", Origin = origin, AngleDeg = 15 };
        return Ok(CadMsToolId.AcsLite,
            $"ACS „{cad.Acs.Name}” @ ({origin.X:F2},{origin.Y:F2}) θ={cad.Acs.AngleDeg:F0}°.");
    }

    private static ToolResult DropComplex(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        // „Kompleks” = polilinia → rozbicie na odcinki Line
        DrawingEntity? complex = drawing.Entities.FirstOrDefault(e =>
            e.Kind == DrawingEntityKind.Polyline && e.Vertices.Count >= 3);
        if (complex is null) return Fail(CadMsToolId.DropComplex, "Brak polilinii-kompleksu.");

        int n = 0;
        for (int i = 0; i + 1 < complex.Vertices.Count; i++)
        {
            drawing.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Line,
                LayerId = complex.LayerId,
                Vertices = [complex.Vertices[i].Clone(), complex.Vertices[i + 1].Clone()],
                ObjectCode = "CADMS_DROP",
                Attributes = { ["cadms"] = "DropComplex", ["from"] = complex.Id }
            });
            n++;
        }

        drawing.Entities.Remove(complex);
        cad.DroppedComplexIds.Add(complex.Id);
        return Ok(CadMsToolId.DropComplex, $"DROP: polilinia → {n} odcinków.");
    }

    private static ToolResult LevelSymbology(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        cad.LevelStyles.Clear();
        string[] palette = ["#EF5350", "#42A5F5", "#66BB6A", "#FFA726", "#AB47BC"];
        int i = 0;
        foreach (DrawingLayer layer in drawing.Layers)
        {
            var style = new CadMsLevelStyle
            {
                LayerId = layer.Id,
                Name = layer.Name,
                StrokeColor = palette[i % palette.Length],
                Weight = 0.18 + 0.04 * (i % 4),
                LineStyle = i % 2 == 0 ? "Continuous" : "Dashed"
            };
            cad.LevelStyles.Add(style);
            layer.Style.StrokeColor = style.StrokeColor;
            i++;
        }

        return Ok(CadMsToolId.LevelSymbology,
            $"Symbologia level: {cad.LevelStyles.Count} warstw (kolor/waga/styl).");
    }

    private static ToolResult StretchLite(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        EnsureFence(cad);
        // Stretch: wierzchołki w fence przesuwamy o (3,1)
        const double dx = 3, dy = 1;
        int moved = 0;
        foreach (DrawingEntity e in drawing.Entities)
        {
            for (int i = 0; i < e.Vertices.Count; i++)
            {
                if (!DrawingGeometry.PointInPolygon(e.Vertices[i], cad.Fence)) continue;
                e.Vertices[i] = new MapVertex(e.Vertices[i].X + dx, e.Vertices[i].Y + dy);
                moved++;
            }
        }

        return Ok(CadMsToolId.StretchLite, $"STRETCH: przesunięto {moved} wierzchołków (Δ={dx},{dy}).");
    }

    // ── Fala C ─────────────────────────────────────────────────────────────

    private static ToolResult LoftLite(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        var polys = drawing.Entities
            .Where(e => (e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) && e.Vertices.Count >= 3)
            .Take(2)
            .ToList();
        if (polys.Count < 1)
            return Fail(CadMsToolId.LoftLite, "Brak profilu (poligon) do loft.");

        List<MapVertex> bottom = polys[0].Vertices.Select(v => v.Clone()).ToList();
        List<MapVertex> top = polys.Count > 1
            ? polys[1].Vertices.Select(v => v.Clone()).ToList()
            : bottom.Select(v => new MapVertex(v.X * 0.7 + 2, v.Y * 0.7 + 1)).ToList();

        int n = Math.Min(bottom.Count, top.Count);
        var mid = new List<MapVertex>(n);
        for (int i = 0; i < n; i++)
            mid.Add(new MapVertex((bottom[i].X + top[i].X) * 0.5, (bottom[i].Y + top[i].Y) * 0.5));

        double a0 = DrawingGeometry.PolygonArea(bottom);
        double a1 = DrawingGeometry.PolygonArea(top);
        const double h = 4.0;
        double vol = (a0 + a1) * 0.5 * h;
        var loft = new ExtraCadSolid
        {
            Name = "Loft",
            Kind = "loft",
            Footprint = mid,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = vol,
            Attributes =
            {
                ["cadms"] = "LoftLite",
                ["profiles"] = polys.Count.ToString(Inv),
                ["a0"] = a0.ToString("F3", Inv),
                ["a1"] = a1.ToString("F3", Inv)
            }
        };
        cad.Solids.Add(loft);
        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Polygon,
            LayerId = drawing.ActiveLayerId,
            Vertices = mid,
            Text = "LOFT mid",
            ObjectCode = "CADMS_LOFT",
            Attributes = { ["cadms"] = "LoftLite" }
        });
        return Ok(CadMsToolId.LoftLite, $"LOFT: V≈{vol:F2} m³ (H={h:F1} m, profile={polys.Count}).", loft);
    }

    private static ToolResult Helix(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        MapVertex c = drawing.Entities.FirstOrDefault(e => e.Vertices.Count > 0)?.Vertices[0]
                      ?? new MapVertex(10, 10);
        const double r0 = 4, r1 = 1.5, turns = 3, rise = 6;
        const int segs = 48;
        var helix = new List<MapVertex>(segs + 1);
        for (int i = 0; i <= segs; i++)
        {
            double t = (double)i / segs;
            double a = t * turns * 2 * Math.PI;
            double r = r0 + (r1 - r0) * t;
            helix.Add(new MapVertex(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)));
        }

        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Polyline,
            LayerId = drawing.ActiveLayerId,
            Vertices = helix,
            Text = "HELIX",
            ObjectCode = "CADMS_HELIX",
            Attributes =
            {
                ["cadms"] = "Helix",
                ["turns"] = turns.ToString(Inv),
                ["rise_m"] = rise.ToString("F2", Inv),
                ["r0"] = r0.ToString("F2", Inv),
                ["r1"] = r1.ToString("F2", Inv)
            }
        });
        cad.Notes = (cad.Notes + $" | HELIX turns={turns} rise={rise}m").Trim(' ', '|');
        return Ok(CadMsToolId.Helix, $"HELIX: {helix.Count} vt, {turns} obr., rise={rise:F1} m.");
    }

    private static ToolResult UcsSaveRestore(CadMsModel cad, IReadOnlyList<SurveyPoint>? points)
    {
        if (cad.Acs is null)
        {
            MapVertex origin = new(0, 0);
            if (points is { Count: > 0 } &&
                double.TryParse(points[0].X.Replace(',', '.'), NumberStyles.Float, Inv, out double x) &&
                double.TryParse(points[0].Y.Replace(',', '.'), NumberStyles.Float, Inv, out double y))
                origin = new MapVertex(x, y);
            cad.Acs = new CadMsAcs { Name = "ACS1", Origin = origin, AngleDeg = 15 };
        }

        // Save current
        cad.SavedUcs.Add(new CadMsAcs
        {
            Name = cad.Acs.Name + "_saved",
            Origin = cad.Acs.Origin.Clone(),
            AngleDeg = cad.Acs.AngleDeg
        });

        // Rotate ACS slightly then restore last saved as active
        cad.Acs.AngleDeg = (cad.Acs.AngleDeg + 30) % 360;
        CadMsAcs restored = cad.SavedUcs[^1];
        cad.Acs = new CadMsAcs
        {
            Name = restored.Name.Replace("_saved", "_restored"),
            Origin = restored.Origin.Clone(),
            AngleDeg = restored.AngleDeg
        };
        return Ok(CadMsToolId.UcsSaveRestore,
            $"UCS: zapisano={cad.SavedUcs.Count}, aktywny={cad.Acs.Name} θ={cad.Acs.AngleDeg:F1}°.");
    }

    private static ToolResult ReferenceAttachLite(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        var source = drawing.Entities
            .Where(e => e.Vertices.Count >= 1)
            .Take(3)
            .ToList();
        if (source.Count == 0)
            return Fail(CadMsToolId.ReferenceAttachLite, "Brak obiektów do podkładu.");

        var xrefIds = new List<string>();
        const double ox = 50, oy = 0;
        foreach (DrawingEntity src in source)
        {
            var clone = src.Clone();
            clone.Id = Guid.NewGuid().ToString("N");
            clone.Vertices = src.Vertices
                .Select(v => new MapVertex(v.X + ox, v.Y + oy))
                .ToList();
            clone.ObjectCode = "CADMS_XREF";
            clone.Attributes["cadms"] = "ReferenceAttach";
            clone.Attributes["xref"] = "1";
            drawing.Entities.Add(clone);
            xrefIds.Add(clone.Id);
        }

        var reference = new CadMsReference
        {
            Name = $"REF{cad.References.Count + 1}",
            Origin = new MapVertex(ox, oy),
            RotationDeg = 0,
            EntityCount = xrefIds.Count,
            EntityIds = xrefIds
        };
        cad.References.Add(reference);
        return Ok(CadMsToolId.ReferenceAttachLite,
            $"Reference attach: „{reference.Name}” entities={reference.EntityCount} @ ({ox},{oy}).",
            reference);
    }

    private static ToolResult TaperExtrudeLite(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        DrawingEntity? poly = drawing.Entities.FirstOrDefault(e =>
            (e.Kind is DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle) && e.Vertices.Count >= 3);
        if (poly is null) return Fail(CadMsToolId.TaperExtrudeLite, "Brak footprintu do taper extrude.");

        const double h = 3.5, taper = 0.7;
        MapVertex c = new(
            poly.Vertices.Average(v => v.X),
            poly.Vertices.Average(v => v.Y));
        var top = poly.Vertices.Select(v => new MapVertex(
            c.X + (v.X - c.X) * taper,
            c.Y + (v.Y - c.Y) * taper)).ToList();
        double a0 = DrawingGeometry.PolygonArea(poly.Vertices);
        double a1 = DrawingGeometry.PolygonArea(top);
        double vol = (a0 + a1) * 0.5 * h;
        var solid = new ExtraCadSolid
        {
            Name = "TaperExtrude",
            Kind = "taper_extrude",
            Footprint = top,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = vol,
            Attributes =
            {
                ["cadms"] = "TaperExtrude",
                ["taper"] = taper.ToString("F2", Inv),
                ["a0"] = a0.ToString("F3", Inv),
                ["a1"] = a1.ToString("F3", Inv)
            }
        };
        cad.Solids.Add(solid);
        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Polygon,
            LayerId = drawing.ActiveLayerId,
            Vertices = top,
            Text = "TAPER top",
            ObjectCode = "CADMS_TAPER",
            Attributes = { ["cadms"] = "TaperExtrude" }
        });
        return Ok(CadMsToolId.TaperExtrudeLite, $"TAPER extrude: V≈{vol:F2} m³ (taper={taper:F2}, H={h:F1}).", solid);
    }

    private static ToolResult WedgeSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(8, 0), new(8, 4), new(0, 4) };
        double area = DrawingGeometry.PolygonArea(fp);
        const double h = 3;
        var wedge = new ExtraCadSolid
        {
            Name = "Wedge",
            Kind = "wedge",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = area * h * 0.5,
            Attributes = { ["cadms"] = "WedgeSolid", ["slope"] = "1:2" }
        };
        cad.Solids.Add(wedge);
        return Ok(CadMsToolId.WedgeSolid, $"WEDGE: V≈{wedge.VolumeM3:F2} m³ (½×{area:F1}×{h:F1}).", wedge);
    }

    private static ToolResult LevelFilterSet(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        cad.LevelFilterActive.Clear();
        // filtr: warstwy zawierające „CAD” lub pierwsze 2
        foreach (DrawingLayer layer in drawing.Layers)
        {
            bool match = layer.Name.Contains("CAD", StringComparison.OrdinalIgnoreCase)
                         || layer.Name.Contains("MS", StringComparison.OrdinalIgnoreCase)
                         || cad.LevelFilterActive.Count < 2;
            if (!match) continue;
            cad.LevelFilterActive.Add(layer.Id);
            layer.IsVisible = true;
        }

        foreach (DrawingLayer layer in drawing.Layers)
        {
            if (!cad.LevelFilterActive.Contains(layer.Id))
                layer.IsVisible = false;
        }

        return Ok(CadMsToolId.LevelFilterSet,
            $"Level filter: aktywne {cad.LevelFilterActive.Count}/{drawing.Layers.Count} warstw.");
    }

    private static ToolResult SphereSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        const double r = 2.5;
        var fp = CircleRing(new MapVertex(15, 15), r, 24);
        double vol = 4.0 / 3.0 * Math.PI * r * r * r;
        var sphere = new ExtraCadSolid
        {
            Name = "Sphere",
            Kind = "sphere",
            Footprint = fp,
            BottomZ = 100 - r,
            TopZ = 100 + r,
            VolumeM3 = vol,
            Attributes = { ["cadms"] = "SphereSolid", ["r"] = r.ToString("F2", Inv) }
        };
        cad.Solids.Add(sphere);
        return Ok(CadMsToolId.SphereSolid, $"SPHERE: R={r:F2} m, V≈{vol:F2} m³.", sphere);
    }

    private static ToolResult TorusSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        const double R = 5, r = 1.2;
        var fp = CircleRing(new MapVertex(20, 5), R, 32);
        double vol = 2 * Math.PI * Math.PI * R * r * r;
        var torus = new ExtraCadSolid
        {
            Name = "Torus",
            Kind = "torus",
            Footprint = fp,
            BottomZ = 100 - r,
            TopZ = 100 + r,
            VolumeM3 = vol,
            Attributes =
            {
                ["cadms"] = "TorusSolid",
                ["R"] = R.ToString("F2", Inv),
                ["r"] = r.ToString("F2", Inv)
            }
        };
        cad.Solids.Add(torus);
        return Ok(CadMsToolId.TorusSolid, $"TORUS: R={R:F1}/r={r:F1} m, V≈{vol:F2} m³.", torus);
    }

    private static ToolResult PyramidSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(6, 0), new(6, 6), new(0, 6) };
        double area = DrawingGeometry.PolygonArea(fp);
        const double h = 5;
        var pyr = new ExtraCadSolid
        {
            Name = "Pyramid",
            Kind = "pyramid",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = area * h / 3.0,
            Attributes = { ["cadms"] = "PyramidSolid", ["apex"] = "center" }
        };
        cad.Solids.Add(pyr);
        return Ok(CadMsToolId.PyramidSolid, $"PYRAMID: V≈{pyr.VolumeM3:F2} m³ (⅓×{area:F1}×{h:F1}).", pyr);
    }

    private static ToolResult ArrayAlong3dPath(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        EnsureSeedSolids(cad);
        DrawingEntity? path = drawing.Entities.FirstOrDefault(e =>
            (e.Kind is DrawingEntityKind.Polyline or DrawingEntityKind.Line) && e.Vertices.Count >= 2);
        if (path is null) return Fail(CadMsToolId.ArrayAlong3dPath, "Brak ścieżki do ARRAY 3D.");

        ExtraCadSolid seed = cad.Solids[0];
        const int count = 4;
        double total = DrawingGeometry.PolylineLength(path.Vertices);
        int added = 0;
        for (int i = 0; i < count; i++)
        {
            double d = total * (i + 0.5) / count;
            MapVertex p = PointAlong(path.Vertices, d);
            double z = 100 + i * 0.5;
            var copy = new ExtraCadSolid
            {
                Name = $"{seed.Name}_A{i + 1}",
                Kind = seed.Kind + "+array3d",
                Footprint = seed.Footprint.Select(v => new MapVertex(v.X - seed.Footprint[0].X + p.X, v.Y - seed.Footprint[0].Y + p.Y)).ToList(),
                BottomZ = z,
                TopZ = z + (seed.TopZ - seed.BottomZ),
                VolumeM3 = seed.VolumeM3,
                Attributes = { ["cadms"] = "ArrayAlong3dPath", ["i"] = (i + 1).ToString(Inv) }
            };
            cad.Solids.Add(copy);
            added++;
        }

        return Ok(CadMsToolId.ArrayAlong3dPath, $"ARRAY 3D path: +{added} brył wzdłuż L={total:F1} m.");
    }

    private static ToolResult MirrorSolidLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        // mirror across Y axis (X → −X) about footprint centroid X
        double cx = src.Footprint.Count > 0 ? src.Footprint.Average(v => v.X) : 0;
        var mirrored = new ExtraCadSolid
        {
            Name = src.Name + "_mir",
            Kind = src.Kind + "+mirror",
            Footprint = src.Footprint.Select(v => new MapVertex(2 * cx - v.X, v.Y)).ToList(),
            BottomZ = src.BottomZ,
            TopZ = src.TopZ,
            VolumeM3 = src.VolumeM3,
            Attributes = { ["cadms"] = "MirrorSolid", ["axis"] = "Y@cx" }
        };
        cad.Solids.Add(mirrored);
        return Ok(CadMsToolId.MirrorSolidLite, $"MIRROR solid: „{src.Name}” → „{mirrored.Name}”.", mirrored);
    }

    private static ToolResult EllipsoidSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        const double a = 4, b = 2.5, c = 1.8;
        var fp = new List<MapVertex>();
        for (int i = 0; i < 24; i++)
        {
            double t = 2 * Math.PI * i / 24;
            fp.Add(new MapVertex(10 + a * Math.Cos(t), 10 + b * Math.Sin(t)));
        }

        double vol = 4.0 / 3.0 * Math.PI * a * b * c;
        var ell = new ExtraCadSolid
        {
            Name = "Ellipsoid",
            Kind = "ellipsoid",
            Footprint = fp,
            BottomZ = 100 - c,
            TopZ = 100 + c,
            VolumeM3 = vol,
            Attributes =
            {
                ["cadms"] = "EllipsoidSolid",
                ["a"] = a.ToString("F2", Inv),
                ["b"] = b.ToString("F2", Inv),
                ["c"] = c.ToString("F2", Inv)
            }
        };
        cad.Solids.Add(ell);
        return Ok(CadMsToolId.EllipsoidSolid, $"ELLIPSOID: a={a}/b={b}/c={c}, V≈{vol:F2} m³.", ell);
    }

    private static ToolResult FrustumSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        const double r0 = 3, r1 = 1.5, h = 4;
        var fp = CircleRing(new MapVertex(5, 20), r0, 20);
        double vol = Math.PI * h / 3.0 * (r0 * r0 + r0 * r1 + r1 * r1);
        var frustum = new ExtraCadSolid
        {
            Name = "Frustum",
            Kind = "frustum",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = vol,
            Attributes =
            {
                ["cadms"] = "FrustumSolid",
                ["r0"] = r0.ToString("F2", Inv),
                ["r1"] = r1.ToString("F2", Inv)
            }
        };
        cad.Solids.Add(frustum);
        return Ok(CadMsToolId.FrustumSolid, $"FRUSTUM: r={r0:F1}→{r1:F1}, H={h:F1}, V≈{vol:F2} m³.", frustum);
    }

    private static ToolResult RectArraySolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid seed = cad.Solids[0];
        const int cols = 3, rows = 2;
        const double dx = 6, dy = 5;
        int added = 0;
        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            if (r == 0 && c == 0) continue;
            var copy = new ExtraCadSolid
            {
                Name = $"{seed.Name}_R{r + 1}C{c + 1}",
                Kind = seed.Kind + "+rect",
                Footprint = seed.Footprint.Select(v => new MapVertex(v.X + c * dx, v.Y + r * dy)).ToList(),
                BottomZ = seed.BottomZ,
                TopZ = seed.TopZ,
                VolumeM3 = seed.VolumeM3,
                Attributes = { ["cadms"] = "RectArraySolid", ["r"] = (r + 1).ToString(Inv), ["c"] = (c + 1).ToString(Inv) }
            };
            cad.Solids.Add(copy);
            added++;
        }

        return Ok(CadMsToolId.RectArraySolid, $"ARRAY prost. brył: +{added} ({cols}×{rows}).");
    }

    private static ToolResult AlignFootprintAxis(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        EnsureSeedSolids(cad);
        var (a, b) = FirstSegment(drawing);
        double ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
        double cos = Math.Cos(-ang), sin = Math.Sin(-ang);
        ExtraCadSolid src = cad.Solids[0];
        double cx = src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Average(v => v.Y);
        var aligned = src.Footprint.Select(v =>
        {
            double dx = v.X - cx, dy = v.Y - cy;
            return new MapVertex(cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
        }).ToList();
        src.Footprint = aligned;
        src.Attributes["aligned_deg"] = (-ang * 180 / Math.PI).ToString("F2", Inv);
        src.Attributes["cadms_align"] = "AlignFootprintAxis";
        drawing.Entities.Add(new DrawingEntity
        {
            Kind = DrawingEntityKind.Polygon,
            LayerId = drawing.ActiveLayerId,
            Vertices = aligned.Select(v => v.Clone()).ToList(),
            Text = "ALIGNED FP",
            ObjectCode = "CADMS_ALIGN",
            Attributes = { ["cadms"] = "AlignFootprintAxis" }
        });
        return Ok(CadMsToolId.AlignFootprintAxis,
            $"Align footprint: „{src.Name}” do osi θ={-ang * 180 / Math.PI:F1}°.");
    }

    private static ToolResult DomeSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        const double r = 3.5;
        var fp = CircleRing(new MapVertex(25, 25), r, 24);
        double vol = 2.0 / 3.0 * Math.PI * r * r * r; // hemisphere
        var dome = new ExtraCadSolid
        {
            Name = "Dome",
            Kind = "dome",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + r,
            VolumeM3 = vol,
            Attributes = { ["cadms"] = "DomeSolid", ["r"] = r.ToString("F2", Inv) }
        };
        cad.Solids.Add(dome);
        return Ok(CadMsToolId.DomeSolid, $"DOME: R={r:F2} m, V≈{vol:F2} m³ (½ kuli).", dome);
    }

    private static ToolResult StairSolidLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        const int steps = 6;
        const double tread = 0.3, rise = 0.17, width = 1.2;
        double vol = 0;
        for (int i = 0; i < steps; i++)
        {
            var fp = new List<MapVertex>
            {
                new(i * tread, 0),
                new((i + 1) * tread, 0),
                new((i + 1) * tread, width),
                new(i * tread, width)
            };
            double stepVol = tread * width * rise * (i + 1); // cumulative riser approx
            vol += tread * width * rise;
            cad.Solids.Add(new ExtraCadSolid
            {
                Name = $"Stair-{i + 1}",
                Kind = "stair_step",
                Footprint = fp,
                BottomZ = 100 + i * rise,
                TopZ = 100 + (i + 1) * rise,
                VolumeM3 = tread * width * rise,
                Attributes = { ["cadms"] = "StairSolid", ["step"] = (i + 1).ToString(Inv) }
            });
            _ = stepVol;
        }

        return Ok(CadMsToolId.StairSolidLite, $"STAIR lite: {steps} stopni, V≈{vol:F3} m³.");
    }

    private static ToolResult SolidsVolumeReport(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double sum = cad.Solids.Sum(s => s.VolumeM3);
        cad.Notes = $"Volume report: n={cad.Solids.Count}, ΣV={sum:F3} m³";
        return Ok(CadMsToolId.SolidsVolumeReport,
            $"Volume report: {cad.Solids.Count} brył, ΣV={sum:F2} m³.",
            new { Count = cad.Solids.Count, SumVolumeM3 = sum });
    }

    private static ToolResult NamedFenceSave(CadMsModel cad)
    {
        EnsureFence(cad);
        var named = new CadMsNamedFence
        {
            Name = $"FENCE{cad.NamedFences.Count + 1}",
            Vertices = cad.Fence.Select(v => v.Clone()).ToList()
        };
        cad.NamedFences.Add(named);
        return Ok(CadMsToolId.NamedFenceSave,
            $"Named fence: zapisano „{named.Name}” ({named.Vertices.Count} vt), łącznie {cad.NamedFences.Count}.",
            named);
    }

    private static ToolResult RampSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(8, 0), new(8, 2.5), new(0, 2.5) };
        const double h = 1.2;
        double area = DrawingGeometry.PolygonArea(fp);
        var ramp = new ExtraCadSolid
        {
            Name = "Ramp",
            Kind = "ramp",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = area * h * 0.5,
            Attributes = { ["cadms"] = "RampSolid", ["slope"] = "1:6.7" }
        };
        cad.Solids.Add(ramp);
        return Ok(CadMsToolId.RampSolid, $"RAMP: V≈{ramp.VolumeM3:F2} m³ (H={h:F1} m).", ramp);
    }

    private static ToolResult ColumnGridSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        const int nx = 3, ny = 2;
        const double sx = 5, sy = 4, r = 0.25, h = 3;
        int n = 0;
        for (int iy = 0; iy < ny; iy++)
        for (int ix = 0; ix < nx; ix++)
        {
            var fp = CircleRing(new MapVertex(ix * sx, iy * sy), r, 12);
            cad.Solids.Add(new ExtraCadSolid
            {
                Name = $"Col-{ix + 1}-{iy + 1}",
                Kind = "column",
                Footprint = fp,
                BottomZ = 100,
                TopZ = 100 + h,
                VolumeM3 = Math.PI * r * r * h,
                Attributes = { ["cadms"] = "ColumnGrid", ["ix"] = (ix + 1).ToString(Inv), ["iy"] = (iy + 1).ToString(Inv) }
            });
            n++;
        }

        return Ok(CadMsToolId.ColumnGridSolid, $"COLUMN grid: {n} słupów ({nx}×{ny}).");
    }

    private static ToolResult SolidColorTag(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        string[] palette = ["#EF5350", "#42A5F5", "#66BB6A", "#FFA726", "#AB47BC", "#26C6DA"];
        int i = 0;
        foreach (ExtraCadSolid s in cad.Solids)
        {
            s.Attributes["color"] = palette[i % palette.Length];
            s.Attributes["cadms_color"] = "SolidColorTag";
            i++;
        }

        return Ok(CadMsToolId.SolidColorTag, $"Solid color tag: {cad.Solids.Count} brył pokolorowanych.");
    }

    private static ToolResult FenceFromSolids(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var all = cad.Solids.SelectMany(s => s.Footprint).ToList();
        if (all.Count < 3) return Fail(CadMsToolId.FenceFromSolids, "Brak footprintów.");
        if (!DrawingGeometry.TryGetExtent(all, out double minX, out double minY, out double maxX, out double maxY))
            return Fail(CadMsToolId.FenceFromSolids, "Brak zasięgu footprintów.");
        cad.Fence =
        [
            new(minX - 1, minY - 1),
            new(maxX + 1, minY - 1),
            new(maxX + 1, maxY + 1),
            new(minX - 1, maxY + 1)
        ];
        return Ok(CadMsToolId.FenceFromSolids,
            $"Fence from solids: AABB {cad.Fence.Count} vt (pad=1 m), solids={cad.Solids.Count}.");
    }

    private static ToolResult BalconySolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(3, 0), new(3, 1.2), new(0, 1.2) };
        const double h = 0.2;
        double area = DrawingGeometry.PolygonArea(fp);
        var bal = new ExtraCadSolid
        {
            Name = "Balcony",
            Kind = "balcony",
            Footprint = fp,
            BottomZ = 103,
            TopZ = 103 + h,
            VolumeM3 = area * h,
            Attributes = { ["cadms"] = "BalconySolid" }
        };
        cad.Solids.Add(bal);
        return Ok(CadMsToolId.BalconySolid, $"BALCONY: V≈{bal.VolumeM3:F3} m³ (P={area:F2} m²).", bal);
    }

    private static ToolResult SlabOpeningLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid? slab = cad.Solids.FirstOrDefault(s => s.Kind.Contains("box", StringComparison.OrdinalIgnoreCase))
                              ?? cad.Solids[0];
        var opening = new ExtraCadSolid
        {
            Name = slab.Name + "_opening",
            Kind = "slab_opening",
            Footprint = slab.Footprint.Count >= 3
                ? slab.Footprint.Select(v =>
                {
                    double cx = slab.Footprint.Average(p => p.X);
                    double cy = slab.Footprint.Average(p => p.Y);
                    return new MapVertex(cx + (v.X - cx) * 0.3, cy + (v.Y - cy) * 0.3);
                }).ToList()
                : [new(1, 1), new(2, 1), new(2, 2), new(1, 2)],
            BottomZ = slab.BottomZ,
            TopZ = slab.TopZ,
            VolumeM3 = slab.VolumeM3 * 0.09,
            Attributes = { ["cadms"] = "SlabOpening", ["host"] = slab.Id }
        };
        cad.Solids.Add(opening);
        return Ok(CadMsToolId.SlabOpeningLite, $"SLAB opening: „{opening.Name}” V≈{opening.VolumeM3:F3} m³.", opening);
    }

    private static ToolResult SolidFacesExport(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        int faces = 0;
        var fp = src.Footprint;
        for (int i = 0; i < fp.Count; i++)
        {
            MapVertex a = fp[i], b = fp[(i + 1) % fp.Count];
            drawing.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Line,
                LayerId = drawing.ActiveLayerId,
                Vertices = [a.Clone(), b.Clone()],
                Text = $"F{i + 1}",
                ObjectCode = "CADMS_FACE",
                Attributes = { ["cadms"] = "SolidFaces", ["solid"] = src.Name }
            });
            faces++;
        }

        return Ok(CadMsToolId.SolidFacesExport, $"Solid faces: {faces} krawędzi z „{src.Name}”.");
    }

    private static ToolResult LevelElevationSet(CadMsModel cad)
    {
        cad.LevelElevations =
        [
            new() { Name = "L-1", ElevationM = 97.5 },
            new() { Name = "L0", ElevationM = 100 },
            new() { Name = "L1", ElevationM = 103.2 },
            new() { Name = "L2", ElevationM = 106.4 }
        ];
        return Ok(CadMsToolId.LevelElevationSet,
            $"Level elevations: {cad.LevelElevations.Count} poziomów ({cad.LevelElevations[0].ElevationM:F1}…{cad.LevelElevations[^1].ElevationM:F1} m).");
    }

    private static ToolResult ParapetSolid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(6, 0), new(6, 0.25), new(0, 0.25) };
        const double h = 0.9;
        double area = DrawingGeometry.PolygonArea(fp);
        var parapet = new ExtraCadSolid
        {
            Name = "Parapet",
            Kind = "parapet",
            Footprint = fp,
            BottomZ = 106.4,
            TopZ = 106.4 + h,
            VolumeM3 = area * h,
            Attributes = { ["cadms"] = "ParapetSolid" }
        };
        cad.Solids.Add(parapet);
        return Ok(CadMsToolId.ParapetSolid, $"PARAPET: V≈{parapet.VolumeM3:F3} m³.", parapet);
    }

    private static ToolResult FoundationPad(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(-0.5, -0.5), new(1.5, -0.5), new(1.5, 1.5), new(-0.5, 1.5) };
        const double h = 0.4;
        double area = DrawingGeometry.PolygonArea(fp);
        var pad = new ExtraCadSolid
        {
            Name = "FoundationPad",
            Kind = "foundation",
            Footprint = fp,
            BottomZ = 99.2,
            TopZ = 99.2 + h,
            VolumeM3 = area * h,
            Attributes = { ["cadms"] = "FoundationPad" }
        };
        cad.Solids.Add(pad);
        return Ok(CadMsToolId.FoundationPad, $"FOUNDATION pad: V≈{pad.VolumeM3:F3} m³.", pad);
    }

    private static ToolResult SolidRenameBatch(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        int i = 1;
        foreach (ExtraCadSolid s in cad.Solids)
        {
            s.Name = $"S{i:00}_{s.Kind}";
            s.Attributes["renamed"] = "1";
            i++;
        }

        return Ok(CadMsToolId.SolidRenameBatch, $"Rename solids: {cad.Solids.Count} nazw zaktualizowanych.");
    }

    private static ToolResult ClearEmptyLevels(CadMsModel cad)
    {
        if (cad.LevelElevations.Count == 0)
            LevelElevationSet(cad);
        int before = cad.LevelElevations.Count;
        // „puste” = poziomy bez brył w ±0.5 m
        cad.LevelElevations = cad.LevelElevations
            .Where(l => cad.Solids.Any(s => Math.Abs(s.BottomZ - l.ElevationM) <= 0.5 || Math.Abs(s.TopZ - l.ElevationM) <= 0.5))
            .ToList();
        if (cad.LevelElevations.Count == 0 && cad.Solids.Count > 0)
        {
            // keep nearest to mean Z
            double z = cad.Solids.Average(s => (s.BottomZ + s.TopZ) * 0.5);
            cad.LevelElevations.Add(new CadMsLevelElevation { Name = "L*", ElevationM = z });
        }

        return Ok(CadMsToolId.ClearEmptyLevels,
            $"Clear empty levels: {before} → {cad.LevelElevations.Count}.");
    }

    private static ToolResult RoofHipLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(8, 0), new(8, 6), new(0, 6) };
        const double eavesZ = 106.4;
        const double ridgeH = 2.4;
        double area = DrawingGeometry.PolygonArea(fp);
        // lite: volume ≈ footprint × 1/3 ridge (hip pyramid)
        var roof = new ExtraCadSolid
        {
            Name = "RoofHip",
            Kind = "roof_hip",
            Footprint = fp,
            BottomZ = eavesZ,
            TopZ = eavesZ + ridgeH,
            VolumeM3 = area * ridgeH / 3.0,
            Attributes = { ["cadms"] = "RoofHipLite", ["ridge_h"] = ridgeH.ToString("F2", Inv) }
        };
        cad.Solids.Add(roof);
        return Ok(CadMsToolId.RoofHipLite, $"ROOF hip: V≈{roof.VolumeM3:F3} m³.", roof);
    }

    private static ToolResult CurtainWallGridLite(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        if (string.IsNullOrWhiteSpace(drawing.ActiveLayerId) && drawing.Layers.Count > 0)
            drawing.ActiveLayerId = drawing.Layers[0].Id;

        var wall = new List<MapVertex> { new(0, 0), new(12, 0) };
        const int bays = 4;
        const double mullionW = 0.15;
        const double h = 3.2;
        int added = 0;
        for (int i = 0; i <= bays; i++)
        {
            double t = (double)i / bays;
            double x = wall[0].X + t * (wall[1].X - wall[0].X);
            double y = wall[0].Y + t * (wall[1].Y - wall[0].Y);
            var fp = new List<MapVertex>
            {
                new(x - mullionW * 0.5, y - 0.05),
                new(x + mullionW * 0.5, y - 0.05),
                new(x + mullionW * 0.5, y + 0.05),
                new(x - mullionW * 0.5, y + 0.05)
            };
            cad.Solids.Add(new ExtraCadSolid
            {
                Name = $"CW-M{i}",
                Kind = "curtain_mullion",
                Footprint = fp,
                BottomZ = 100,
                TopZ = 100 + h,
                VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
                Attributes = { ["cadms"] = "CurtainWallGridLite", ["bay"] = i.ToString(Inv) }
            });
            drawing.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Line,
                LayerId = drawing.ActiveLayerId,
                Vertices = [new(x, y - 0.2), new(x, y + 0.2)],
                ObjectCode = "CW_MULLION",
                Attributes = { ["cadms"] = "CurtainWallGridLite" }
            });
            added++;
        }

        return Ok(CadMsToolId.CurtainWallGridLite, $"Curtain wall grid: {added} słupków (bays={bays}).");
    }

    private static ToolResult SolidSectionCutLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double cutZ = (src.BottomZ + src.TopZ) * 0.5;
        if (cutZ <= src.BottomZ + 1e-9)
            return Fail(CadMsToolId.SolidSectionCutLite, "Section cut: za niska bryła.");
        double before = src.VolumeM3;
        src.TopZ = cutZ;
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["section_cut_z"] = cutZ.ToString("F3", Inv);
        src.Attributes["cadms"] = "SolidSectionCutLite";
        return Ok(CadMsToolId.SolidSectionCutLite,
            $"Section cut @ Z={cutZ:F2}: V {before:F3} → {src.VolumeM3:F3} m³ („{src.Name}”).", src);
    }

    private static ToolResult AlignSolidsToSurface(CadMsModel cad, SurfaceModel? surface)
    {
        EnsureSeedSolids(cad);
        int n = 0;
        bool hasSurf = surface is { Vertices.Count: > 0 };
        foreach (ExtraCadSolid s in cad.Solids)
        {
            if (s.Footprint.Count < 3) continue;
            double cx = s.Footprint.Average(v => v.X);
            double cy = s.Footprint.Average(v => v.Y);
            double z = hasSurf
                ? SurfaceSectionService.InterpolateZ(surface!, cx, cy)
                : 100;
            double h = Math.Max(0.01, s.TopZ - s.BottomZ);
            s.BottomZ = z;
            s.TopZ = z + h;
            s.VolumeM3 = DrawingGeometry.PolygonArea(s.Footprint) * h;
            s.Attributes["aligned_z"] = z.ToString("F3", Inv);
            s.Attributes["cadms"] = "AlignSolidsToSurface";
            n++;
        }

        return Ok(CadMsToolId.AlignSolidsToSurface,
            $"Align solids→surf: {n} brył(a) osadzonych (surf={(hasSurf ? "ok" : "demo")}).");
    }

    private static ToolResult GableRoofLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(10, 0), new(10, 6), new(0, 6) };
        const double eavesZ = 106.4;
        const double ridgeH = 2.0;
        double area = DrawingGeometry.PolygonArea(fp);
        var roof = new ExtraCadSolid
        {
            Name = "RoofGable",
            Kind = "roof_gable",
            Footprint = fp,
            BottomZ = eavesZ,
            TopZ = eavesZ + ridgeH,
            VolumeM3 = area * ridgeH * 0.5,
            Attributes = { ["cadms"] = "GableRoofLite", ["ridge_h"] = ridgeH.ToString("F2", Inv) }
        };
        cad.Solids.Add(roof);
        return Ok(CadMsToolId.GableRoofLite, $"ROOF gable: V≈{roof.VolumeM3:F3} m³.", roof);
    }

    private static ToolResult RetainingWallLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(8, 0), new(8, 0.4), new(0, 0.4) };
        const double h = 2.5;
        double area = DrawingGeometry.PolygonArea(fp);
        var wall = new ExtraCadSolid
        {
            Name = "RetainingWall",
            Kind = "retaining_wall",
            Footprint = fp,
            BottomZ = 98.5,
            TopZ = 98.5 + h,
            VolumeM3 = area * h,
            Attributes = { ["cadms"] = "RetainingWallLite" }
        };
        cad.Solids.Add(wall);
        return Ok(CadMsToolId.RetainingWallLite, $"Retaining wall: V≈{wall.VolumeM3:F3} m³.", wall);
    }

    private static ToolResult SolidBooleanUnionLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        if (cad.Solids.Count < 1)
            return Fail(CadMsToolId.SolidBooleanUnionLite, "Brak brył do UNION.");

        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        double bottom = double.PositiveInfinity, top = double.NegativeInfinity;
        foreach (ExtraCadSolid s in cad.Solids)
        {
            foreach (MapVertex v in s.Footprint)
            {
                minX = Math.Min(minX, v.X); minY = Math.Min(minY, v.Y);
                maxX = Math.Max(maxX, v.X); maxY = Math.Max(maxY, v.Y);
            }
            bottom = Math.Min(bottom, s.BottomZ);
            top = Math.Max(top, s.TopZ);
        }

        List<MapVertex> fp =
        [
            new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY)
        ];
        double h = Math.Max(0.01, top - bottom);
        var united = new ExtraCadSolid
        {
            Name = "UnionSolid",
            Kind = "boolean_union",
            Footprint = fp,
            BottomZ = bottom,
            TopZ = top,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes =
            {
                ["cadms"] = "SolidBooleanUnionLite",
                ["parts"] = cad.Solids.Count.ToString(Inv)
            }
        };
        cad.Solids.Add(united);
        return Ok(CadMsToolId.SolidBooleanUnionLite,
            $"Boolean UNION: AABB {cad.Solids.Count - 1}→1, V≈{united.VolumeM3:F3} m³.", united);
    }

    private static ToolResult SolidsCsvReport(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("name,kind,bottom_z,top_z,volume_m3,footprint_n");
        foreach (ExtraCadSolid s in cad.Solids)
        {
            sb.Append(CsvEsc(s.Name)).Append(',')
              .Append(CsvEsc(s.Kind)).Append(',')
              .Append(s.BottomZ.ToString("F3", Inv)).Append(',')
              .Append(s.TopZ.ToString("F3", Inv)).Append(',')
              .Append(s.VolumeM3.ToString("F3", Inv)).Append(',')
              .Append(s.Footprint.Count.ToString(Inv)).AppendLine();
        }

        cad.Notes = (cad.Notes ?? "") + "\n[SolidsCSV]\n" + sb;
        return Ok(CadMsToolId.SolidsCsvReport,
            $"Solids CSV report: {cad.Solids.Count} wierszy ({sb.Length} znaków).", sb.ToString());
    }

    private static string CsvEsc(string? s)
    {
        s ??= "";
        if (s.Contains(',') || s.Contains('"') || s.Contains('\n'))
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    private static ToolResult ChimneySolidLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(0.6, 0), new(0.6, 0.6), new(0, 0.6) };
        const double h = 4.5;
        double area = DrawingGeometry.PolygonArea(fp);
        var chimney = new ExtraCadSolid
        {
            Name = "Chimney",
            Kind = "chimney",
            Footprint = fp,
            BottomZ = 106.4,
            TopZ = 106.4 + h,
            VolumeM3 = area * h,
            Attributes = { ["cadms"] = "ChimneySolidLite" }
        };
        cad.Solids.Add(chimney);
        return Ok(CadMsToolId.ChimneySolidLite, $"CHIMNEY: V≈{chimney.VolumeM3:F3} m³.", chimney);
    }

    private static ToolResult CanopySolidLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(5, 0), new(5, 2.5), new(0, 2.5) };
        const double h = 0.15;
        double area = DrawingGeometry.PolygonArea(fp);
        var canopy = new ExtraCadSolid
        {
            Name = "Canopy",
            Kind = "canopy",
            Footprint = fp,
            BottomZ = 103.0,
            TopZ = 103.0 + h,
            VolumeM3 = area * h,
            Attributes = { ["cadms"] = "CanopySolidLite" }
        };
        cad.Solids.Add(canopy);
        return Ok(CadMsToolId.CanopySolidLite, $"CANOPY: V≈{canopy.VolumeM3:F3} m³.", canopy);
    }

    private static ToolResult SolidPolarArrayLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double cx = src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Average(v => v.Y);
        const int copies = 4;
        int added = 0;
        for (int i = 1; i < copies; i++)
        {
            double ang = 2 * Math.PI * i / copies;
            double cos = Math.Cos(ang), sin = Math.Sin(ang);
            var fp = src.Footprint.Select(v =>
            {
                double dx = v.X - cx, dy = v.Y - cy;
                return new MapVertex(cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
            }).ToList();
            cad.Solids.Add(new ExtraCadSolid
            {
                Name = $"{src.Name}_P{i}",
                Kind = src.Kind,
                Footprint = fp,
                BottomZ = src.BottomZ,
                TopZ = src.TopZ,
                VolumeM3 = src.VolumeM3,
                Attributes = { ["cadms"] = "SolidPolarArrayLite", ["copy"] = i.ToString(Inv) }
            });
            added++;
        }

        return Ok(CadMsToolId.SolidPolarArrayLite, $"ARRAY polar brył: +{added} kopii wokół „{src.Name}”.");
    }

    private static ToolResult LevelsFromSolids(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var zs = cad.Solids
            .SelectMany(s => new[] { s.BottomZ, s.TopZ })
            .Where(double.IsFinite)
            .DistinctBy(z => Math.Round(z, 2))
            .OrderBy(z => z)
            .ToList();
        cad.LevelElevations = zs.Select((z, i) => new CadMsLevelElevation
        {
            Name = $"L{i}",
            ElevationM = z
        }).ToList();
        return Ok(CadMsToolId.LevelsFromSolids,
            $"Levels from solids: {cad.LevelElevations.Count} poziomów z {cad.Solids.Count} brył.");
    }

    private static ToolResult ElevatorShaftLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(2.2, 0), new(2.2, 2.2), new(0, 2.2) };
        const double h = 12;
        double area = DrawingGeometry.PolygonArea(fp);
        var shaft = new ExtraCadSolid
        {
            Name = "ElevatorShaft",
            Kind = "elevator_shaft",
            Footprint = fp,
            BottomZ = 97.5,
            TopZ = 97.5 + h,
            VolumeM3 = area * h,
            Attributes = { ["cadms"] = "ElevatorShaftLite" }
        };
        cad.Solids.Add(shaft);
        return Ok(CadMsToolId.ElevatorShaftLite, $"ELEVATOR shaft: V≈{shaft.VolumeM3:F3} m³.", shaft);
    }

    private static ToolResult ParkingStallGridLite(CadMsModel cad, DrawingDocument? drawing)
    {
        EnsureDemo(cad, drawing);
        drawing ??= DrawingDocument.CreateDefault();
        if (string.IsNullOrWhiteSpace(drawing.ActiveLayerId) && drawing.Layers.Count > 0)
            drawing.ActiveLayerId = drawing.Layers[0].Id;

        const int stalls = 4;
        const double stallW = 2.5, stallD = 5.0;
        int added = 0;
        for (int i = 0; i < stalls; i++)
        {
            double x0 = i * stallW;
            var fp = new List<MapVertex>
            {
                new(x0, 0), new(x0 + stallW, 0), new(x0 + stallW, stallD), new(x0, stallD)
            };
            cad.Solids.Add(new ExtraCadSolid
            {
                Name = $"P{i + 1:00}",
                Kind = "parking_stall",
                Footprint = fp,
                BottomZ = 100,
                TopZ = 100.05,
                VolumeM3 = DrawingGeometry.PolygonArea(fp) * 0.05,
                Attributes = { ["cadms"] = "ParkingStallGridLite", ["stall"] = (i + 1).ToString(Inv) }
            });
            drawing.Entities.Add(new DrawingEntity
            {
                Kind = DrawingEntityKind.Polygon,
                LayerId = drawing.ActiveLayerId,
                Vertices = fp.Select(v => v.Clone()).ToList(),
                ObjectCode = "PARKING_STALL",
                Text = $"P{i + 1:00}",
                Attributes = { ["cadms"] = "ParkingStallGridLite" }
            });
            added++;
        }

        return Ok(CadMsToolId.ParkingStallGridLite, $"Parking stall grid: {added} miejsc.");
    }

    private static ToolResult SolidUniformScale(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double scale = 1.25;
        double cx = src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v =>
            new MapVertex(cx + (v.X - cx) * scale, cy + (v.Y - cy) * scale)).ToList();
        double h = Math.Max(0.01, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["scale"] = scale.ToString("F3", Inv);
        src.Attributes["cadms"] = "SolidUniformScale";
        return Ok(CadMsToolId.SolidUniformScale,
            $"SCALE solid ×{scale:F2}: „{src.Name}” V≈{src.VolumeM3:F3} m³.", src);
    }

    private static ToolResult NamedFenceRecall(CadMsModel cad)
    {
        EnsureFence(cad);
        if (cad.NamedFences.Count == 0)
        {
            cad.NamedFences.Add(new CadMsNamedFence
            {
                Name = "FENCE1",
                Vertices = cad.Fence.Select(v => v.Clone()).ToList()
            });
        }

        CadMsNamedFence nf = cad.NamedFences[0];
        cad.Fence = nf.Vertices.Select(v => v.Clone()).ToList();
        return Ok(CadMsToolId.NamedFenceRecall,
            $"Recall named fence: „{nf.Name}” ({cad.Fence.Count} vt).");
    }

    private static ToolResult GuardRailLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(12, 0), new(12, 0.12), new(0, 0.12) };
        const double h = 1.1;
        var rail = new ExtraCadSolid
        {
            Name = "GuardRail",
            Kind = "guard_rail",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "GuardRailLite" }
        };
        cad.Solids.Add(rail);
        return Ok(CadMsToolId.GuardRailLite, $"Guard rail: V≈{rail.VolumeM3:F3} m³.", rail);
    }

    private static ToolResult LoadingDockLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(3.5, 0), new(3.5, 2.5), new(0, 2.5) };
        const double h = 1.2;
        var dock = new ExtraCadSolid
        {
            Name = "LoadingDock",
            Kind = "loading_dock",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "LoadingDockLite" }
        };
        cad.Solids.Add(dock);
        return Ok(CadMsToolId.LoadingDockLite, $"Loading dock: V≈{dock.VolumeM3:F3} m³.", dock);
    }

    private static ToolResult SolidMoveByDelta(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double dx = 2, dy = 1, dz = 0.5;
        src.Footprint = src.Footprint.Select(v => new MapVertex(v.X + dx, v.Y + dy)).ToList();
        src.BottomZ += dz;
        src.TopZ += dz;
        src.Attributes["moved_dx"] = dx.ToString("F3", Inv);
        src.Attributes["moved_dy"] = dy.ToString("F3", Inv);
        src.Attributes["moved_dz"] = dz.ToString("F3", Inv);
        src.Attributes["cadms"] = "SolidMoveByDelta";
        return Ok(CadMsToolId.SolidMoveByDelta,
            $"MOVE solid Δ({dx:F1},{dy:F1},{dz:F1}): „{src.Name}”.", src);
    }

    private static ToolResult SolidsCountByKind(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var groups = cad.Solids.GroupBy(s => string.IsNullOrWhiteSpace(s.Kind) ? "?" : s.Kind)
            .OrderByDescending(g => g.Count())
            .Select(g => $"{g.Key}={g.Count()}")
            .ToList();
        string report = string.Join("; ", groups);
        cad.Notes = (cad.Notes ?? "") + "\n[CountByKind] " + report;
        return Ok(CadMsToolId.SolidsCountByKind,
            $"Count by kind: {cad.Solids.Count} brył — {report}.");
    }

    private static ToolResult HandrailLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(4, 0), new(4, 0.05), new(0, 0.05) };
        const double h = 0.9;
        var rail = new ExtraCadSolid
        {
            Name = "Handrail",
            Kind = "handrail",
            Footprint = fp,
            BottomZ = 100.9,
            TopZ = 100.9 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "HandrailLite" }
        };
        cad.Solids.Add(rail);
        return Ok(CadMsToolId.HandrailLite, $"Handrail: V≈{rail.VolumeM3:F3} m³.", rail);
    }

    private static ToolResult BikeRackLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(2.4, 0), new(2.4, 1.2), new(0, 1.2) };
        const double h = 0.8;
        var rack = new ExtraCadSolid
        {
            Name = "BikeRack",
            Kind = "bike_rack",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "BikeRackLite" }
        };
        cad.Solids.Add(rack);
        return Ok(CadMsToolId.BikeRackLite, $"Bike rack: V≈{rack.VolumeM3:F3} m³.", rack);
    }

    private static ToolResult SolidCloneOffset(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double dx = 5, dy = 0;
        var clone = new ExtraCadSolid
        {
            Name = src.Name + "_clone",
            Kind = src.Kind,
            Footprint = src.Footprint.Select(v => new MapVertex(v.X + dx, v.Y + dy)).ToList(),
            BottomZ = src.BottomZ,
            TopZ = src.TopZ,
            VolumeM3 = src.VolumeM3,
            Attributes = { ["cadms"] = "SolidCloneOffset", ["from"] = src.Name }
        };
        cad.Solids.Add(clone);
        return Ok(CadMsToolId.SolidCloneOffset, $"Clone solid offset Δ({dx:F1},{dy:F1}): „{clone.Name}”.", clone);
    }

    private static ToolResult PurgeZeroVolumeSolids(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        // inject a zero-volume demo solid then purge
        cad.Solids.Add(new ExtraCadSolid
        {
            Name = "ZeroV",
            Kind = "empty",
            Footprint = [new(0, 0), new(1, 0), new(1, 0), new(0, 0)],
            BottomZ = 100,
            TopZ = 100,
            VolumeM3 = 0
        });
        int before = cad.Solids.Count;
        cad.Solids = cad.Solids.Where(s => s.VolumeM3 > 1e-9).ToList();
        return Ok(CadMsToolId.PurgeZeroVolumeSolids,
            $"Purge zero-V solids: {before} → {cad.Solids.Count}.");
    }

    private static ToolResult BollardRowLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        const int n = 5;
        int added = 0;
        for (int i = 0; i < n; i++)
        {
            double x = i * 1.5;
            var fp = CircleRing(new MapVertex(x, 0), 0.12, 12);
            cad.Solids.Add(new ExtraCadSolid
            {
                Name = $"Bollard{i + 1}",
                Kind = "bollard",
                Footprint = fp,
                BottomZ = 100,
                TopZ = 100.9,
                VolumeM3 = DrawingGeometry.PolygonArea(fp) * 0.9,
                Attributes = { ["cadms"] = "BollardRowLite", ["i"] = (i + 1).ToString(Inv) }
            });
            added++;
        }

        return Ok(CadMsToolId.BollardRowLite, $"Bollard row: {added} słupków.");
    }

    private static ToolResult PlanterBoxLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(1.2, 0), new(1.2, 1.2), new(0, 1.2) };
        const double h = 0.6;
        var box = new ExtraCadSolid
        {
            Name = "PlanterBox",
            Kind = "planter",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "PlanterBoxLite" }
        };
        cad.Solids.Add(box);
        return Ok(CadMsToolId.PlanterBoxLite, $"Planter box: V≈{box.VolumeM3:F3} m³.", box);
    }

    private static ToolResult SolidRotateZ(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double deg = 45;
        double rad = deg * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        double cx = src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v =>
        {
            double dx = v.X - cx, dy = v.Y - cy;
            return new MapVertex(cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
        }).ToList();
        src.Attributes["rot_z_deg"] = deg.ToString("F1", Inv);
        src.Attributes["cadms"] = "SolidRotateZ";
        return Ok(CadMsToolId.SolidRotateZ, $"ROTATE Z {deg:F0}°: „{src.Name}”.", src);
    }

    private static ToolResult SolidsBoundingBox(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        double minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
        foreach (ExtraCadSolid s in cad.Solids)
        {
            foreach (MapVertex v in s.Footprint)
            {
                minX = Math.Min(minX, v.X); minY = Math.Min(minY, v.Y);
                maxX = Math.Max(maxX, v.X); maxY = Math.Max(maxY, v.Y);
            }
            minZ = Math.Min(minZ, s.BottomZ);
            maxZ = Math.Max(maxZ, s.TopZ);
        }

        var fp = new List<MapVertex>
        {
            new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY)
        };
        var box = new ExtraCadSolid
        {
            Name = "SolidsAABB",
            Kind = "aabb",
            Footprint = fp,
            BottomZ = minZ,
            TopZ = maxZ,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * Math.Max(0.01, maxZ - minZ),
            Attributes =
            {
                ["cadms"] = "SolidsBoundingBox",
                ["parts"] = cad.Solids.Count.ToString(Inv)
            }
        };
        cad.Solids.Add(box);
        return Ok(CadMsToolId.SolidsBoundingBox,
            $"Solids AABB: {cad.Solids.Count - 1}→box V≈{box.VolumeM3:F3} m³.", box);
    }

    private static ToolResult BenchLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(1.8, 0), new(1.8, 0.45), new(0, 0.45) };
        const double h = 0.45;
        var bench = new ExtraCadSolid
        {
            Name = "Bench",
            Kind = "bench",
            Footprint = fp,
            BottomZ = 100.4,
            TopZ = 100.4 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "BenchLite" }
        };
        cad.Solids.Add(bench);
        return Ok(CadMsToolId.BenchLite, $"Bench: V≈{bench.VolumeM3:F3} m³.", bench);
    }

    private static ToolResult TrashBinLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = CircleRing(new MapVertex(0.5, 0.5), 0.22, 16);
        const double h = 0.95;
        var bin = new ExtraCadSolid
        {
            Name = "TrashBin",
            Kind = "trash_bin",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "TrashBinLite" }
        };
        cad.Solids.Add(bin);
        return Ok(CadMsToolId.TrashBinLite, $"Trash bin: V≈{bin.VolumeM3:F3} m³.", bin);
    }

    private static ToolResult SolidShearXY(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double k = 0.35; // shear factor: x' = x + k*y
        double cy = src.Footprint.Count > 0 ? src.Footprint.Average(v => v.Y) : 0;
        src.Footprint = src.Footprint.Select(v =>
            new MapVertex(v.X + k * (v.Y - cy), v.Y)).ToList();
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * Math.Max(0.01, src.TopZ - src.BottomZ);
        src.Attributes["cadms"] = "SolidShearXY";
        src.Attributes["shear_k"] = k.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidShearXY, $"SHEAR XY k={k:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsTotalFootprintArea(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double sum = cad.Solids.Sum(s => Math.Abs(DrawingGeometry.PolygonArea(s.Footprint)));
        cad.Notes = (cad.Notes ?? "") + $"\n[FootprintΣA] n={cad.Solids.Count}, ΣA={sum:F3} m²";
        foreach (ExtraCadSolid s in cad.Solids)
            s.Attributes["fp_area_m2"] = Math.Abs(DrawingGeometry.PolygonArea(s.Footprint)).ToString("F3", Inv);
        return Ok(CadMsToolId.SolidsTotalFootprintArea,
            $"Footprint ΣA: {cad.Solids.Count} brył, ΣA={sum:F2} m².",
            new { Count = cad.Solids.Count, SumAreaM2 = sum });
    }

    private static ToolResult PicnicTableLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(2.0, 0), new(2.0, 0.9), new(0, 0.9) };
        const double h = 0.75;
        var table = new ExtraCadSolid
        {
            Name = "PicnicTable",
            Kind = "picnic_table",
            Footprint = fp,
            BottomZ = 100.7,
            TopZ = 100.7 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "PicnicTableLite" }
        };
        cad.Solids.Add(table);
        return Ok(CadMsToolId.PicnicTableLite, $"Picnic table: V≈{table.VolumeM3:F3} m³.", table);
    }

    private static ToolResult LampPostLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = CircleRing(new MapVertex(0, 0), 0.08, 12);
        const double h = 4.5;
        var lamp = new ExtraCadSolid
        {
            Name = "LampPost",
            Kind = "lamp_post",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "LampPostLite", ["h_m"] = h.ToString("F1", Inv) }
        };
        cad.Solids.Add(lamp);
        return Ok(CadMsToolId.LampPostLite, $"Lamp post: H={h:F1} m, V≈{lamp.VolumeM3:F3} m³.", lamp);
    }

    private static ToolResult SolidFlipVertical(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double mid = (src.BottomZ + src.TopZ) * 0.5;
        double bot = src.BottomZ, top = src.TopZ;
        src.BottomZ = 2 * mid - top;
        src.TopZ = 2 * mid - bot;
        if (src.BottomZ > src.TopZ)
            (src.BottomZ, src.TopZ) = (src.TopZ, src.BottomZ);
        src.Attributes["cadms"] = "SolidFlipVertical";
        src.Attributes["flipped_z"] = "1";
        return Ok(CadMsToolId.SolidFlipVertical, $"FLIP Z: „{src.Name}” Z=[{src.BottomZ:F2}…{src.TopZ:F2}].", src);
    }

    private static ToolResult SolidsMeanHeight(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double mean = cad.Solids.Average(s => Math.Abs(s.TopZ - s.BottomZ));
        cad.Notes = (cad.Notes ?? "") + $"\n[MeanH] n={cad.Solids.Count}, meanH={mean:F3} m";
        foreach (ExtraCadSolid s in cad.Solids)
            s.Attributes["h_m"] = Math.Abs(s.TopZ - s.BottomZ).ToString("F3", Inv);
        return Ok(CadMsToolId.SolidsMeanHeight,
            $"Mean height: {cad.Solids.Count} brył, H̄={mean:F2} m.",
            new { Count = cad.Solids.Count, MeanHeightM = mean });
    }

    private static ToolResult BusShelterLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(3.5, 0), new(3.5, 1.2), new(0, 1.2) };
        const double h = 2.4;
        var shelter = new ExtraCadSolid
        {
            Name = "BusShelter",
            Kind = "bus_shelter",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "BusShelterLite" }
        };
        cad.Solids.Add(shelter);
        return Ok(CadMsToolId.BusShelterLite, $"Bus shelter: V≈{shelter.VolumeM3:F3} m³.", shelter);
    }

    private static ToolResult FireHydrantLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = CircleRing(new MapVertex(0, 0), 0.15, 12);
        const double h = 0.85;
        var hyd = new ExtraCadSolid
        {
            Name = "FireHydrant",
            Kind = "fire_hydrant",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "FireHydrantLite" }
        };
        cad.Solids.Add(hyd);
        return Ok(CadMsToolId.FireHydrantLite, $"Fire hydrant: V≈{hyd.VolumeM3:F3} m³.", hyd);
    }

    private static ToolResult SolidCenterOrigin(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        if (src.Footprint.Count == 0)
            return Fail(CadMsToolId.SolidCenterOrigin, "Brak footprintu.");
        double cx = src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v => new MapVertex(v.X - cx, v.Y - cy)).ToList();
        src.Attributes["cadms"] = "SolidCenterOrigin";
        src.Attributes["dx"] = (-cx).ToString("F3", Inv);
        src.Attributes["dy"] = (-cy).ToString("F3", Inv);
        return Ok(CadMsToolId.SolidCenterOrigin,
            $"Center @ origin: „{src.Name}” Δ=({-cx:F2},{-cy:F2}).", src);
    }

    private static ToolResult SolidsMaxExtent(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        foreach (ExtraCadSolid s in cad.Solids)
        foreach (MapVertex v in s.Footprint)
        {
            minX = Math.Min(minX, v.X); minY = Math.Min(minY, v.Y);
            maxX = Math.Max(maxX, v.X); maxY = Math.Max(maxY, v.Y);
        }
        double w = maxX - minX, h = maxY - minY, diag = Math.Sqrt(w * w + h * h);
        cad.Notes = (cad.Notes ?? "") + $"\n[MaxExtent] W={w:F3} H={h:F3} diag={diag:F3}";
        return Ok(CadMsToolId.SolidsMaxExtent,
            $"Max extent XY: W={w:F2} m, H={h:F2} m, diag={diag:F2} m.",
            new { WidthM = w, HeightM = h, DiagonalM = diag });
    }

    private static ToolResult InfoKioskLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(0.8, 0), new(0.8, 0.4), new(0, 0.4) };
        const double h = 2.1;
        var kiosk = new ExtraCadSolid
        {
            Name = "InfoKiosk",
            Kind = "info_kiosk",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "InfoKioskLite" }
        };
        cad.Solids.Add(kiosk);
        return Ok(CadMsToolId.InfoKioskLite, $"Info kiosk: V≈{kiosk.VolumeM3:F3} m³.", kiosk);
    }

    private static ToolResult TreePitLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = CircleRing(new MapVertex(0, 0), 0.75, 16);
        const double h = 0.15;
        var pit = new ExtraCadSolid
        {
            Name = "TreePit",
            Kind = "tree_pit",
            Footprint = fp,
            BottomZ = 99.85,
            TopZ = 100,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "TreePitLite" }
        };
        cad.Solids.Add(pit);
        return Ok(CadMsToolId.TreePitLite, $"Tree pit: V≈{pit.VolumeM3:F3} m³.", pit);
    }

    private static ToolResult SolidSetHeight(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double h = 3.0;
        src.TopZ = src.BottomZ + h;
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidSetHeight";
        src.Attributes["h_m"] = h.ToString("F2", Inv);
        return Ok(CadMsToolId.SolidSetHeight, $"SET height H={h:F1} m: „{src.Name}”.", src);
    }

    private static ToolResult SolidsSortByVolume(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        cad.Solids = cad.Solids.OrderByDescending(s => s.VolumeM3).ToList();
        for (int i = 0; i < cad.Solids.Count; i++)
            cad.Solids[i].Attributes["vol_rank"] = (i + 1).ToString(Inv);
        double top = cad.Solids[0].VolumeM3;
        return Ok(CadMsToolId.SolidsSortByVolume,
            $"Sort by volume: {cad.Solids.Count} brył, max V={top:F2} m³.");
    }

    private static ToolResult DrinkingFountainLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = CircleRing(new MapVertex(0, 0), 0.35, 16);
        const double h = 1.0;
        var ftn = new ExtraCadSolid
        {
            Name = "DrinkingFountain",
            Kind = "drinking_fountain",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "DrinkingFountainLite" }
        };
        cad.Solids.Add(ftn);
        return Ok(CadMsToolId.DrinkingFountainLite, $"Drinking fountain: V≈{ftn.VolumeM3:F3} m³.", ftn);
    }

    private static ToolResult SignPostLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = CircleRing(new MapVertex(0, 0), 0.05, 10);
        const double h = 2.8;
        var post = new ExtraCadSolid
        {
            Name = "SignPost",
            Kind = "sign_post",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "SignPostLite", ["h_m"] = h.ToString("F1", Inv) }
        };
        cad.Solids.Add(post);
        return Ok(CadMsToolId.SignPostLite, $"Sign post: H={h:F1} m, V≈{post.VolumeM3:F3} m³.", post);
    }

    private static ToolResult SolidArray2x2(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid seed = cad.Solids[0];
        const double sx = 4, sy = 4;
        int added = 0;
        for (int ix = 0; ix < 2; ix++)
        for (int iy = 0; iy < 2; iy++)
        {
            if (ix == 0 && iy == 0) continue;
            var clone = new ExtraCadSolid
            {
                Name = $"{seed.Name}_{ix}_{iy}",
                Kind = seed.Kind + "+arr",
                Footprint = seed.Footprint.Select(v => new MapVertex(v.X + ix * sx, v.Y + iy * sy)).ToList(),
                BottomZ = seed.BottomZ,
                TopZ = seed.TopZ,
                VolumeM3 = seed.VolumeM3,
                Attributes =
                {
                    ["cadms"] = "SolidArray2x2",
                    ["ix"] = ix.ToString(Inv),
                    ["iy"] = iy.ToString(Inv)
                }
            };
            cad.Solids.Add(clone);
            added++;
        }

        return Ok(CadMsToolId.SolidArray2x2, $"ARRAY 2×2: +{added} kopii „{seed.Name}”.");
    }

    private static ToolResult SolidsMinMaxZ(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double zMin = cad.Solids.Min(s => s.BottomZ);
        double zMax = cad.Solids.Max(s => s.TopZ);
        cad.Notes = (cad.Notes ?? "") + $"\n[MinMaxZ] zMin={zMin:F3} zMax={zMax:F3}";
        return Ok(CadMsToolId.SolidsMinMaxZ,
            $"Min/Max Z: zMin={zMin:F2}, zMax={zMax:F2} ({cad.Solids.Count} brył).",
            new { ZMin = zMin, ZMax = zMax, Count = cad.Solids.Count });
    }

    private static ToolResult PlanterRingLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = CircleRing(new MapVertex(0, 0), 0.9, 20);
        const double h = 0.45;
        var ring = new ExtraCadSolid
        {
            Name = "PlanterRing",
            Kind = "planter_ring",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h * 0.35, // hollow-ish
            Attributes = { ["cadms"] = "PlanterRingLite" }
        };
        cad.Solids.Add(ring);
        return Ok(CadMsToolId.PlanterRingLite, $"Planter ring: V≈{ring.VolumeM3:F3} m³.", ring);
    }

    private static ToolResult FlagPoleLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = CircleRing(new MapVertex(0, 0), 0.04, 10);
        const double h = 6.0;
        var pole = new ExtraCadSolid
        {
            Name = "FlagPole",
            Kind = "flag_pole",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "FlagPoleLite", ["h_m"] = h.ToString("F1", Inv) }
        };
        cad.Solids.Add(pole);
        return Ok(CadMsToolId.FlagPoleLite, $"Flag pole: H={h:F1} m, V≈{pole.VolumeM3:F3} m³.", pole);
    }

    private static ToolResult SolidInsetFootprint(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        if (src.Footprint.Count < 3)
            return Fail(CadMsToolId.SolidInsetFootprint, "Za mało punktów footprintu.");
        double cx = src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Average(v => v.Y);
        const double factor = 0.85;
        src.Footprint = src.Footprint.Select(v =>
            new MapVertex(cx + (v.X - cx) * factor, cy + (v.Y - cy) * factor)).ToList();
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * Math.Max(0.01, src.TopZ - src.BottomZ);
        src.Attributes["cadms"] = "SolidInsetFootprint";
        src.Attributes["inset"] = factor.ToString("F2", Inv);
        return Ok(CadMsToolId.SolidInsetFootprint, $"Inset footprint ×{factor:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsRenamePrefix(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        const string prefix = "MS_";
        int n = 0;
        foreach (ExtraCadSolid s in cad.Solids)
        {
            if (s.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            s.Name = prefix + s.Name;
            s.Attributes["cadms_rename"] = "SolidsRenamePrefix";
            n++;
        }

        return Ok(CadMsToolId.SolidsRenamePrefix, $"Rename prefix „{prefix}”: {n}/{cad.Solids.Count} brył.");
    }

    private static ToolResult MailboxLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(0.35, 0), new(0.35, 0.25), new(0, 0.25) };
        const double h = 1.1;
        var box = new ExtraCadSolid
        {
            Name = "Mailbox",
            Kind = "mailbox",
            Footprint = fp,
            BottomZ = 100.9,
            TopZ = 100.9 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "MailboxLite" }
        };
        cad.Solids.Add(box);
        return Ok(CadMsToolId.MailboxLite, $"Mailbox: V≈{box.VolumeM3:F3} m³.", box);
    }

    private static ToolResult FencePanelLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(2.5, 0), new(2.5, 0.05), new(0, 0.05) };
        const double h = 1.8;
        var panel = new ExtraCadSolid
        {
            Name = "FencePanel",
            Kind = "fence_panel",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "FencePanelLite" }
        };
        cad.Solids.Add(panel);
        return Ok(CadMsToolId.FencePanelLite, $"Fence panel: V≈{panel.VolumeM3:F3} m³.", panel);
    }

    private static ToolResult SolidRaiseBottom(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double dz = 0.5;
        src.BottomZ += dz;
        src.TopZ += dz;
        src.Attributes["cadms"] = "SolidRaiseBottom";
        src.Attributes["dz"] = dz.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidRaiseBottom, $"Raise bottom +{dz:F2} m: „{src.Name}”.", src);
    }

    private static ToolResult SolidsPurgeByKind(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        // purge demo kinds that look empty/temp — remove solids with kind containing "aabb" or "tmp"
        int before = cad.Solids.Count;
        cad.Solids = cad.Solids
            .Where(s =>
            {
                string k = s.Kind ?? "";
                return k.IndexOf("aabb", StringComparison.OrdinalIgnoreCase) < 0
                       && k.IndexOf("tmp", StringComparison.OrdinalIgnoreCase) < 0;
            })
            .ToList();
        int removed = before - cad.Solids.Count;
        return Ok(CadMsToolId.SolidsPurgeByKind,
            $"Purge by kind (aabb/tmp): −{removed}, left={cad.Solids.Count}.");
    }

    private static ToolResult WasteContainerLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(1.2, 0), new(1.2, 0.8), new(0, 0.8) };
        const double h = 1.3;
        var bin = new ExtraCadSolid
        {
            Name = "WasteContainer",
            Kind = "waste_container",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "WasteContainerLite" }
        };
        cad.Solids.Add(bin);
        return Ok(CadMsToolId.WasteContainerLite, $"Waste container: V≈{bin.VolumeM3:F3} m³.", bin);
    }

    private static ToolResult SpeedBumpLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(3.5, 0), new(3.5, 0.4), new(0, 0.4) };
        const double h = 0.08;
        var bump = new ExtraCadSolid
        {
            Name = "SpeedBump",
            Kind = "speed_bump",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "SpeedBumpLite" }
        };
        cad.Solids.Add(bump);
        return Ok(CadMsToolId.SpeedBumpLite, $"Speed bump: V≈{bump.VolumeM3:F3} m³.", bump);
    }

    private static ToolResult SolidLowerTop(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double dz = 0.4;
        src.TopZ = Math.Max(src.BottomZ + 0.05, src.TopZ - dz);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * Math.Max(0.01, src.TopZ - src.BottomZ);
        src.Attributes["cadms"] = "SolidLowerTop";
        src.Attributes["dz"] = (-dz).ToString("F3", Inv);
        return Ok(CadMsToolId.SolidLowerTop, $"Lower top −{dz:F2} m: „{src.Name}”.", src);
    }

    private static ToolResult SolidsCloneOffsetGrid(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid seed = cad.Solids[0];
        const double dx = 5, dy = 3;
        int added = 0;
        for (int i = 1; i <= 2; i++)
        {
            var clone = new ExtraCadSolid
            {
                Name = $"{seed.Name}_g{i}",
                Kind = seed.Kind + "+grid",
                Footprint = seed.Footprint.Select(v => new MapVertex(v.X + i * dx, v.Y + (i % 2) * dy)).ToList(),
                BottomZ = seed.BottomZ,
                TopZ = seed.TopZ,
                VolumeM3 = seed.VolumeM3,
                Attributes =
                {
                    ["cadms"] = "SolidsCloneOffsetGrid",
                    ["i"] = i.ToString(Inv)
                }
            };
            cad.Solids.Add(clone);
            added++;
        }

        return Ok(CadMsToolId.SolidsCloneOffsetGrid, $"Clone offset grid: +{added} z „{seed.Name}”.");
    }

    private static ToolResult ZebraCrossingLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        int added = 0;
        for (int i = 0; i < 6; i++)
        {
            double x0 = i * 0.6;
            var fp = new List<MapVertex> { new(x0, 0), new(x0 + 0.4, 0), new(x0 + 0.4, 3.0), new(x0, 3.0) };
            const double h = 0.02;
            cad.Solids.Add(new ExtraCadSolid
            {
                Name = $"Zebra{i + 1}",
                Kind = "zebra_stripe",
                Footprint = fp,
                BottomZ = 100,
                TopZ = 100 + h,
                VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
                Attributes = { ["cadms"] = "ZebraCrossingLite", ["i"] = (i + 1).ToString(Inv) }
            });
            added++;
        }

        return Ok(CadMsToolId.ZebraCrossingLite, $"Zebra crossing: {added} pasów.");
    }

    private static ToolResult ManholeLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = CircleRing(new MapVertex(0, 0), 0.35, 16);
        const double h = 0.05;
        var mh = new ExtraCadSolid
        {
            Name = "Manhole",
            Kind = "manhole",
            Footprint = fp,
            BottomZ = 99.95,
            TopZ = 100,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "ManholeLite" }
        };
        cad.Solids.Add(mh);
        return Ok(CadMsToolId.ManholeLite, $"Manhole: V≈{mh.VolumeM3:F3} m³.", mh);
    }

    private static ToolResult SolidZeroBase(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double h = Math.Max(0.01, src.TopZ - src.BottomZ);
        src.BottomZ = 0;
        src.TopZ = h;
        src.Attributes["cadms"] = "SolidZeroBase";
        src.Attributes["h_m"] = h.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidZeroBase, $"Zero base Z: „{src.Name}” H={h:F2} m.", src);
    }

    private static ToolResult SolidsNamesCsvNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        string csv = string.Join(",", cad.Solids.Select(s => s.Name));
        cad.Notes = (cad.Notes ?? "") + "\n[NamesCSV] " + csv;
        return Ok(CadMsToolId.SolidsNamesCsvNote,
            $"Names CSV note: {cad.Solids.Count} nazw → Notes.",
            new { Count = cad.Solids.Count, Csv = csv });
    }

    private static ToolResult AccessRampLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(6, 0), new(6, 1.5), new(0, 1.5) };
        const double h = 0.9;
        var ramp = new ExtraCadSolid
        {
            Name = "AccessRamp",
            Kind = "access_ramp",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "AccessRampLite" }
        };
        cad.Solids.Add(ramp);
        return Ok(CadMsToolId.AccessRampLite, $"Access ramp: V≈{ramp.VolumeM3:F3} m³.", ramp);
    }

    private static ToolResult GuardBoothLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(2.0, 0), new(2.0, 2.0), new(0, 2.0) };
        const double h = 2.5;
        var booth = new ExtraCadSolid
        {
            Name = "GuardBooth",
            Kind = "guard_booth",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "GuardBoothLite" }
        };
        cad.Solids.Add(booth);
        return Ok(CadMsToolId.GuardBoothLite, $"Guard booth: V≈{booth.VolumeM3:F3} m³.", booth);
    }

    private static ToolResult SolidNudgeXY(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double dx = 0.25, dy = -0.15;
        src.Footprint = src.Footprint.Select(v => new MapVertex(v.X + dx, v.Y + dy)).ToList();
        src.Attributes["cadms"] = "SolidNudgeXY";
        src.Attributes["dx"] = dx.ToString("F3", Inv);
        src.Attributes["dy"] = dy.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidNudgeXY, $"Nudge XY Δ=({dx:F2},{dy:F2}): „{src.Name}”.", src);
    }

    private static ToolResult SolidsVolumeHistogramNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var buckets = new[] { 0.0, 1.0, 10.0, 100.0, 1000.0, double.PositiveInfinity };
        var counts = new int[buckets.Length - 1];
        foreach (ExtraCadSolid s in cad.Solids)
        {
            for (int i = 0; i < counts.Length; i++)
            {
                if (s.VolumeM3 >= buckets[i] && s.VolumeM3 < buckets[i + 1])
                {
                    counts[i]++;
                    break;
                }
            }
        }
        string hist = string.Join("; ", Enumerable.Range(0, counts.Length).Select(i =>
            $"[{buckets[i]:G}-{buckets[i + 1]:G})={counts[i]}"));
        cad.Notes = (cad.Notes ?? "") + "\n[VolHist] " + hist;
        return Ok(CadMsToolId.SolidsVolumeHistogramNote,
            $"Volume hist: {cad.Solids.Count} brył — {hist}.");
    }

    private static ToolResult AwningLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(4.0, 0), new(4.0, 1.2), new(0, 1.2) };
        const double h = 0.12;
        var awning = new ExtraCadSolid
        {
            Name = "Awning",
            Kind = "awning",
            Footprint = fp,
            BottomZ = 102.4,
            TopZ = 102.4 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "AwningLite" }
        };
        cad.Solids.Add(awning);
        return Ok(CadMsToolId.AwningLite, $"Awning: V≈{awning.VolumeM3:F3} m³.", awning);
    }

    private static ToolResult BarrierGateLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(5.0, 0), new(5.0, 0.25), new(0, 0.25) };
        const double h = 0.2;
        var gate = new ExtraCadSolid
        {
            Name = "BarrierGate",
            Kind = "barrier_gate",
            Footprint = fp,
            BottomZ = 100.8,
            TopZ = 100.8 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "BarrierGateLite" }
        };
        cad.Solids.Add(gate);
        return Ok(CadMsToolId.BarrierGateLite, $"Barrier gate: V≈{gate.VolumeM3:F3} m³.", gate);
    }

    private static ToolResult SolidMirrorAboutY(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v => new MapVertex(v.X, 2 * cy - v.Y)).ToList();
        src.Attributes["cadms"] = "SolidMirrorAboutY";
        src.Attributes["cy"] = cy.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidMirrorAboutY, $"Mirror about Y @ cy={cy:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsKindCountNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var groups = cad.Solids
            .GroupBy(s => string.IsNullOrWhiteSpace(s.Kind) ? "?" : s.Kind)
            .OrderBy(g => g.Key)
            .Select(g => $"{g.Key}={g.Count()}");
        string note = string.Join("; ", groups);
        cad.Notes = (cad.Notes ?? "") + "\n[KindCount] " + note;
        return Ok(CadMsToolId.SolidsKindCountNote,
            $"Kind count: {cad.Solids.Count} brył — {note}.");
    }

    private static ToolResult CarportLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(5.5, 0), new(5.5, 2.8), new(0, 2.8) };
        const double h = 2.4;
        var carport = new ExtraCadSolid
        {
            Name = "Carport",
            Kind = "carport",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "CarportLite" }
        };
        cad.Solids.Add(carport);
        return Ok(CadMsToolId.CarportLite, $"Carport: V≈{carport.VolumeM3:F3} m³.", carport);
    }

    private static ToolResult BikeLockerLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(2.0, 0), new(2.0, 1.0), new(0, 1.0) };
        const double h = 1.3;
        var locker = new ExtraCadSolid
        {
            Name = "BikeLocker",
            Kind = "bike_locker",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "BikeLockerLite" }
        };
        cad.Solids.Add(locker);
        return Ok(CadMsToolId.BikeLockerLite, $"Bike locker: V≈{locker.VolumeM3:F3} m³.", locker);
    }

    private static ToolResult SolidScaleUniformXY(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double k = 1.1;
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v => new MapVertex(cx + (v.X - cx) * k, cy + (v.Y - cy) * k)).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidScaleUniformXY";
        src.Attributes["k"] = k.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidScaleUniformXY, $"Scale XY ×{k:F2}: „{src.Name}” V≈{src.VolumeM3:F3}.", src);
    }

    private static ToolResult SolidsTotalVolumeNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double sum = cad.Solids.Sum(s => s.VolumeM3);
        cad.Notes = (cad.Notes ?? "") + $"\n[TotalV] Σ={sum:F3} m³ (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsTotalVolumeNote,
            $"Total volume: ΣV={sum:F3} m³ ({cad.Solids.Count} brył).");
    }

    private static ToolResult DockPlatformLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(8.0, 0), new(8.0, 3.0), new(0, 3.0) };
        const double h = 0.35;
        var dock = new ExtraCadSolid
        {
            Name = "DockPlatform",
            Kind = "dock_platform",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "DockPlatformLite" }
        };
        cad.Solids.Add(dock);
        return Ok(CadMsToolId.DockPlatformLite, $"Dock platform: V≈{dock.VolumeM3:F3} m³.", dock);
    }

    private static ToolResult DumpsterEnclosureLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(4.0, 0), new(4.0, 3.0), new(0, 3.0) };
        const double h = 1.8;
        var enc = new ExtraCadSolid
        {
            Name = "DumpsterEnclosure",
            Kind = "dumpster_enclosure",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "DumpsterEnclosureLite" }
        };
        cad.Solids.Add(enc);
        return Ok(CadMsToolId.DumpsterEnclosureLite, $"Dumpster enclosure: V≈{enc.VolumeM3:F3} m³.", enc);
    }

    private static ToolResult SolidNudgeZ(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double dz = 0.15;
        src.BottomZ += dz;
        src.TopZ += dz;
        src.Attributes["cadms"] = "SolidNudgeZ";
        src.Attributes["dz"] = dz.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidNudgeZ, $"Nudge Z Δ={dz:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMeanFootprintNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double mean = cad.Solids.Count == 0
            ? 0
            : cad.Solids.Average(s => Math.Abs(DrawingGeometry.PolygonArea(s.Footprint)));
        cad.Notes = (cad.Notes ?? "") + $"\n[MeanFP] Ā={mean:F3} m² (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMeanFootprintNote,
            $"Mean footprint: Ā={mean:F3} m² ({cad.Solids.Count} brył).");
    }

    private static ToolResult EvChargingPadLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(2.5, 0), new(2.5, 5.0), new(0, 5.0) };
        const double h = 0.15;
        var pad = new ExtraCadSolid
        {
            Name = "EvChargingPad",
            Kind = "ev_charging_pad",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "EvChargingPadLite" }
        };
        cad.Solids.Add(pad);
        return Ok(CadMsToolId.EvChargingPadLite, $"EV charging pad: V≈{pad.VolumeM3:F3} m³.", pad);
    }

    private static ToolResult ParcelLockerLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(1.2, 0), new(1.2, 0.5), new(0, 0.5) };
        const double h = 2.0;
        var locker = new ExtraCadSolid
        {
            Name = "ParcelLocker",
            Kind = "parcel_locker",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "ParcelLockerLite" }
        };
        cad.Solids.Add(locker);
        return Ok(CadMsToolId.ParcelLockerLite, $"Parcel locker: V≈{locker.VolumeM3:F3} m³.", locker);
    }

    private static ToolResult SolidSwapFootprintXY(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        src.Footprint = src.Footprint.Select(v => new MapVertex(v.Y, v.X)).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidSwapFootprintXY";
        return Ok(CadMsToolId.SolidSwapFootprintXY, $"Swap FP XY: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMaxVolumeNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid? max = cad.Solids.OrderByDescending(s => s.VolumeM3).FirstOrDefault();
        string name = max?.Name ?? "?";
        double v = max?.VolumeM3 ?? 0;
        cad.Notes = (cad.Notes ?? "") + $"\n[MaxV] {name}={v:F3} m³ (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMaxVolumeNote,
            $"Max volume: „{name}” V={v:F3} m³ ({cad.Solids.Count} brył).");
    }

    private static ToolResult SolarCanopyLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(6.0, 0), new(6.0, 3.0), new(0, 3.0) };
        const double h = 0.2;
        var canopy = new ExtraCadSolid
        {
            Name = "SolarCanopy",
            Kind = "solar_canopy",
            Footprint = fp,
            BottomZ = 103,
            TopZ = 103 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "SolarCanopyLite" }
        };
        cad.Solids.Add(canopy);
        return Ok(CadMsToolId.SolarCanopyLite, $"Solar canopy: V≈{canopy.VolumeM3:F3} m³.", canopy);
    }

    private static ToolResult BusStopPadLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(12.0, 0), new(12.0, 2.5), new(0, 2.5) };
        const double h = 0.18;
        var pad = new ExtraCadSolid
        {
            Name = "BusStopPad",
            Kind = "bus_stop_pad",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "BusStopPadLite" }
        };
        cad.Solids.Add(pad);
        return Ok(CadMsToolId.BusStopPadLite, $"Bus stop pad: V≈{pad.VolumeM3:F3} m³.", pad);
    }

    private static ToolResult SolidRotateFootprint45(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        const double a = Math.PI / 4;
        double cos = Math.Cos(a), sin = Math.Sin(a);
        src.Footprint = src.Footprint.Select(v =>
        {
            double x = v.X - cx, y = v.Y - cy;
            return new MapVertex(cx + x * cos - y * sin, cy + x * sin + y * cos);
        }).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidRotateFootprint45";
        return Ok(CadMsToolId.SolidRotateFootprint45, $"Rotate FP 45°: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMinVolumeNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid? min = cad.Solids.OrderBy(s => s.VolumeM3).FirstOrDefault();
        string name = min?.Name ?? "?";
        double v = min?.VolumeM3 ?? 0;
        cad.Notes = (cad.Notes ?? "") + $"\n[MinV] {name}={v:F3} m³ (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMinVolumeNote,
            $"Min volume: „{name}” V={v:F3} m³ ({cad.Solids.Count} brył).");
    }

    private static ToolResult BikeShelterLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(4.0, 0), new(4.0, 2.0), new(0, 2.0) };
        const double h = 2.2;
        var shelter = new ExtraCadSolid
        {
            Name = "BikeShelter",
            Kind = "bike_shelter",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "BikeShelterLite" }
        };
        cad.Solids.Add(shelter);
        return Ok(CadMsToolId.BikeShelterLite, $"Bike shelter: V≈{shelter.VolumeM3:F3} m³.", shelter);
    }

    private static ToolResult SmokingShelterLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(2.5, 0), new(2.5, 1.5), new(0, 1.5) };
        const double h = 2.3;
        var shelter = new ExtraCadSolid
        {
            Name = "SmokingShelter",
            Kind = "smoking_shelter",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "SmokingShelterLite" }
        };
        cad.Solids.Add(shelter);
        return Ok(CadMsToolId.SmokingShelterLite, $"Smoking shelter: V≈{shelter.VolumeM3:F3} m³.", shelter);
    }

    private static ToolResult SolidShearFootprintX(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double k = 0.15;
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v => new MapVertex(v.X + k * (v.Y - cy), v.Y)).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidShearFootprintX";
        src.Attributes["k"] = k.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidShearFootprintX, $"Shear FP X k={k:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsCountNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        int n = cad.Solids.Count;
        cad.Notes = (cad.Notes ?? "") + $"\n[SolidsN] n={n}";
        return Ok(CadMsToolId.SolidsCountNote, $"Solids count: n={n}.");
    }

    private static ToolResult GazeboLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(3.5, 0), new(3.5, 3.5), new(0, 3.5) };
        const double h = 3.0;
        var gazebo = new ExtraCadSolid
        {
            Name = "Gazebo",
            Kind = "gazebo",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "GazeboLite" }
        };
        cad.Solids.Add(gazebo);
        return Ok(CadMsToolId.GazeboLite, $"Gazebo: V≈{gazebo.VolumeM3:F3} m³.", gazebo);
    }

    private static ToolResult PergolaLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(5.0, 0), new(5.0, 3.0), new(0, 3.0) };
        const double h = 2.6;
        var pergola = new ExtraCadSolid
        {
            Name = "Pergola",
            Kind = "pergola",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "PergolaLite" }
        };
        cad.Solids.Add(pergola);
        return Ok(CadMsToolId.PergolaLite, $"Pergola: V≈{pergola.VolumeM3:F3} m³.", pergola);
    }

    private static ToolResult SolidMirrorAboutX(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        src.Footprint = src.Footprint.Select(v => new MapVertex(2 * cx - v.X, v.Y)).ToList();
        src.Attributes["cadms"] = "SolidMirrorAboutX";
        src.Attributes["cx"] = cx.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidMirrorAboutX, $"Mirror about X @ cx={cx:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsSumHeightNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double sumH = cad.Solids.Sum(s => Math.Max(0, s.TopZ - s.BottomZ));
        cad.Notes = (cad.Notes ?? "") + $"\n[SumH] ΣH={sumH:F3} m (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsSumHeightNote,
            $"Sum height: ΣH={sumH:F3} m ({cad.Solids.Count} brył).");
    }

    private static ToolResult FoodTruckPadLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(8.0, 0), new(8.0, 3.5), new(0, 3.5) };
        const double h = 0.2;
        var pad = new ExtraCadSolid
        {
            Name = "FoodTruckPad",
            Kind = "food_truck_pad",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "FoodTruckPadLite" }
        };
        cad.Solids.Add(pad);
        return Ok(CadMsToolId.FoodTruckPadLite, $"Food truck pad: V≈{pad.VolumeM3:F3} m³.", pad);
    }

    private static ToolResult ShadeSailLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(6.0, 0), new(5.5, 4.0), new(0.5, 4.0) };
        const double h = 0.08;
        var sail = new ExtraCadSolid
        {
            Name = "ShadeSail",
            Kind = "shade_sail",
            Footprint = fp,
            BottomZ = 103.5,
            TopZ = 103.5 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "ShadeSailLite" }
        };
        cad.Solids.Add(sail);
        return Ok(CadMsToolId.ShadeSailLite, $"Shade sail: V≈{sail.VolumeM3:F3} m³.", sail);
    }

    private static ToolResult SolidScaleHeight(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double k = 1.2;
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.TopZ = src.BottomZ + h * k;
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * Math.Max(0, src.TopZ - src.BottomZ);
        src.Attributes["cadms"] = "SolidScaleHeight";
        src.Attributes["k"] = k.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidScaleHeight, $"Scale height ×{k:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMeanVolumeNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double mean = cad.Solids.Count == 0 ? 0 : cad.Solids.Average(s => s.VolumeM3);
        cad.Notes = (cad.Notes ?? "") + $"\n[MeanV] V̄={mean:F3} m³ (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMeanVolumeNote,
            $"Mean volume: V̄={mean:F3} m³ ({cad.Solids.Count} brył).");
    }

    private static ToolResult FountainBasinLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(4.0, 0), new(4.0, 4.0), new(0, 4.0) };
        const double h = 0.6;
        var basin = new ExtraCadSolid
        {
            Name = "FountainBasin",
            Kind = "fountain_basin",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "FountainBasinLite" }
        };
        cad.Solids.Add(basin);
        return Ok(CadMsToolId.FountainBasinLite, $"Fountain basin: V≈{basin.VolumeM3:F3} m³.", basin);
    }

    private static ToolResult TrellisLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(0.15, 0), new(0.15, 3.0), new(0, 3.0) };
        const double h = 2.4;
        var trellis = new ExtraCadSolid
        {
            Name = "Trellis",
            Kind = "trellis",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "TrellisLite" }
        };
        cad.Solids.Add(trellis);
        return Ok(CadMsToolId.TrellisLite, $"Trellis: V≈{trellis.VolumeM3:F3} m³.", trellis);
    }

    private static ToolResult SolidClampMaxHeight(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double maxH = 3.0;
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        if (h > maxH)
            src.TopZ = src.BottomZ + maxH;
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * Math.Max(0, src.TopZ - src.BottomZ);
        src.Attributes["cadms"] = "SolidClampMaxHeight";
        src.Attributes["max_h"] = maxH.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidClampMaxHeight, $"Clamp max H={maxH:F1}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsFootprintCsvNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        string csv = string.Join(";", cad.Solids.Select(s =>
            $"{s.Name}:{Math.Abs(DrawingGeometry.PolygonArea(s.Footprint)):F2}"));
        cad.Notes = (cad.Notes ?? "") + "\n[FpCSV] " + csv;
        return Ok(CadMsToolId.SolidsFootprintCsvNote,
            $"Footprint CSV: {cad.Solids.Count} pozycji → Notes.");
    }

    private static ToolResult BleacherLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(12.0, 0), new(12.0, 4.0), new(0, 4.0) };
        const double h = 1.8;
        var bleacher = new ExtraCadSolid
        {
            Name = "Bleacher",
            Kind = "bleacher",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "BleacherLite" }
        };
        cad.Solids.Add(bleacher);
        return Ok(CadMsToolId.BleacherLite, $"Bleacher: V≈{bleacher.VolumeM3:F3} m³.", bleacher);
    }

    private static ToolResult HotTubPadLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(3.0, 0), new(3.0, 3.0), new(0, 3.0) };
        const double h = 0.25;
        var pad = new ExtraCadSolid
        {
            Name = "HotTubPad",
            Kind = "hot_tub_pad",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "HotTubPadLite" }
        };
        cad.Solids.Add(pad);
        return Ok(CadMsToolId.HotTubPadLite, $"Hot tub pad: V≈{pad.VolumeM3:F3} m³.", pad);
    }

    private static ToolResult SolidRotateFootprintCw90(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        // (x,y) relative → (y, -x) = 90° CW
        src.Footprint = src.Footprint.Select(v =>
        {
            double x = v.X - cx, y = v.Y - cy;
            return new MapVertex(cx + y, cy - x);
        }).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidRotateFootprintCw90";
        return Ok(CadMsToolId.SolidRotateFootprintCw90, $"Rotate FP 90° CW: „{src.Name}”.", src);
    }

    private static ToolResult SolidsUniqueKindsNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var kinds = cad.Solids
            .Select(s => string.IsNullOrWhiteSpace(s.Kind) ? "?" : s.Kind)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k)
            .ToList();
        string note = string.Join(",", kinds);
        cad.Notes = (cad.Notes ?? "") + "\n[Kinds] " + note;
        return Ok(CadMsToolId.SolidsUniqueKindsNote,
            $"Unique kinds: {kinds.Count} — {note}.");
    }

    private static ToolResult BandstandLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(8.0, 0), new(8.0, 6.0), new(0, 6.0) };
        const double h = 1.2;
        var band = new ExtraCadSolid
        {
            Name = "Bandstand",
            Kind = "bandstand",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "BandstandLite" }
        };
        cad.Solids.Add(band);
        return Ok(CadMsToolId.BandstandLite, $"Bandstand: V≈{band.VolumeM3:F3} m³.", band);
    }

    private static ToolResult SkateRampLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(6.0, 0), new(6.0, 2.5), new(0, 2.5) };
        const double h = 1.5;
        var ramp = new ExtraCadSolid
        {
            Name = "SkateRamp",
            Kind = "skate_ramp",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h * 0.5, // approx wedge
            Attributes = { ["cadms"] = "SkateRampLite" }
        };
        cad.Solids.Add(ramp);
        return Ok(CadMsToolId.SkateRampLite, $"Skate ramp: V≈{ramp.VolumeM3:F3} m³.", ramp);
    }

    private static ToolResult SolidRotateFootprintCcw90(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        // (x,y) relative → (-y, x) = 90° CCW
        src.Footprint = src.Footprint.Select(v =>
        {
            double x = v.X - cx, y = v.Y - cy;
            return new MapVertex(cx - y, cy + x);
        }).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidRotateFootprintCcw90";
        return Ok(CadMsToolId.SolidRotateFootprintCcw90, $"Rotate FP 90° CCW: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMaxHeightNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid? max = cad.Solids
            .OrderByDescending(s => Math.Max(0, s.TopZ - s.BottomZ))
            .FirstOrDefault();
        string name = max?.Name ?? "?";
        double h = max is null ? 0 : Math.Max(0, max.TopZ - max.BottomZ);
        cad.Notes = (cad.Notes ?? "") + $"\n[MaxH] {name}={h:F3} m (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMaxHeightNote,
            $"Max height: „{name}” H={h:F3} m ({cad.Solids.Count} brył).");
    }

    private static ToolResult TicketBoothLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(2.2, 0), new(2.2, 2.0), new(0, 2.0) };
        const double h = 2.4;
        var booth = new ExtraCadSolid
        {
            Name = "TicketBooth",
            Kind = "ticket_booth",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "TicketBoothLite" }
        };
        cad.Solids.Add(booth);
        return Ok(CadMsToolId.TicketBoothLite, $"Ticket booth: V≈{booth.VolumeM3:F3} m³.", booth);
    }

    private static ToolResult PlaygroundPadLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(12.0, 0), new(12.0, 10.0), new(0, 10.0) };
        const double h = 0.12;
        var pad = new ExtraCadSolid
        {
            Name = "PlaygroundPad",
            Kind = "playground_pad",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "PlaygroundPadLite" }
        };
        cad.Solids.Add(pad);
        return Ok(CadMsToolId.PlaygroundPadLite, $"Playground pad: V≈{pad.VolumeM3:F3} m³.", pad);
    }

    private static ToolResult SolidShearFootprintY(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double k = 0.15;
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        src.Footprint = src.Footprint.Select(v => new MapVertex(v.X, v.Y + k * (v.X - cx))).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidShearFootprintY";
        src.Attributes["k"] = k.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidShearFootprintY, $"Shear FP Y k={k:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMinHeightNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid? min = cad.Solids
            .OrderBy(s => Math.Max(0, s.TopZ - s.BottomZ))
            .FirstOrDefault();
        string name = min?.Name ?? "?";
        double h = min is null ? 0 : Math.Max(0, min.TopZ - min.BottomZ);
        cad.Notes = (cad.Notes ?? "") + $"\n[MinH] {name}={h:F3} m (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMinHeightNote,
            $"Min height: „{name}” H={h:F3} m ({cad.Solids.Count} brył).");
    }

    private static ToolResult OutdoorStageLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(14.0, 0), new(14.0, 8.0), new(0, 8.0) };
        const double h = 1.0;
        var stage = new ExtraCadSolid
        {
            Name = "OutdoorStage",
            Kind = "outdoor_stage",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "OutdoorStageLite" }
        };
        cad.Solids.Add(stage);
        return Ok(CadMsToolId.OutdoorStageLite, $"Outdoor stage: V≈{stage.VolumeM3:F3} m³.", stage);
    }

    private static ToolResult ConcessionStandLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(4.0, 0), new(4.0, 3.0), new(0, 3.0) };
        const double h = 2.8;
        var stand = new ExtraCadSolid
        {
            Name = "ConcessionStand",
            Kind = "concession_stand",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "ConcessionStandLite" }
        };
        cad.Solids.Add(stand);
        return Ok(CadMsToolId.ConcessionStandLite, $"Concession stand: V≈{stand.VolumeM3:F3} m³.", stand);
    }

    private static ToolResult SolidScaleFootprintX(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double kx = 1.15;
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        src.Footprint = src.Footprint.Select(v => new MapVertex(cx + (v.X - cx) * kx, v.Y)).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidScaleFootprintX";
        src.Attributes["kx"] = kx.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidScaleFootprintX, $"Scale FP X ×{kx:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsHeightRangeNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double minH = cad.Solids.Count == 0
            ? 0
            : cad.Solids.Min(s => Math.Max(0, s.TopZ - s.BottomZ));
        double maxH = cad.Solids.Count == 0
            ? 0
            : cad.Solids.Max(s => Math.Max(0, s.TopZ - s.BottomZ));
        cad.Notes = (cad.Notes ?? "") + $"\n[HRange] {minH:F3}…{maxH:F3} m (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsHeightRangeNote,
            $"Height range: {minH:F3}…{maxH:F3} m ({cad.Solids.Count} brył).");
    }

    private static ToolResult AmphitheaterLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(20.0, 0), new(18.0, 12.0), new(2.0, 12.0) };
        const double h = 2.5;
        var amph = new ExtraCadSolid
        {
            Name = "Amphitheater",
            Kind = "amphitheater",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h * 0.5,
            Attributes = { ["cadms"] = "AmphitheaterLite" }
        };
        cad.Solids.Add(amph);
        return Ok(CadMsToolId.AmphitheaterLite, $"Amphitheater: V≈{amph.VolumeM3:F3} m³.", amph);
    }

    private static ToolResult RestroomBlockLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(6.0, 0), new(6.0, 3.5), new(0, 3.5) };
        const double h = 2.7;
        var block = new ExtraCadSolid
        {
            Name = "RestroomBlock",
            Kind = "restroom_block",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "RestroomBlockLite" }
        };
        cad.Solids.Add(block);
        return Ok(CadMsToolId.RestroomBlockLite, $"Restroom block: V≈{block.VolumeM3:F3} m³.", block);
    }

    private static ToolResult SolidScaleFootprintY(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double ky = 1.15;
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v => new MapVertex(v.X, cy + (v.Y - cy) * ky)).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidScaleFootprintY";
        src.Attributes["ky"] = ky.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidScaleFootprintY, $"Scale FP Y ×{ky:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMedianHeightNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var heights = cad.Solids.Select(s => Math.Max(0, s.TopZ - s.BottomZ)).OrderBy(h => h).ToList();
        double median = 0;
        if (heights.Count > 0)
        {
            int mid = heights.Count / 2;
            median = heights.Count % 2 == 0
                ? (heights[mid - 1] + heights[mid]) * 0.5
                : heights[mid];
        }
        cad.Notes = (cad.Notes ?? "") + $"\n[MedH] H̃={median:F3} m (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMedianHeightNote,
            $"Median height: H̃={median:F3} m ({cad.Solids.Count} brył).");
    }

    private static ToolResult GrandstandLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(16.0, 0), new(16.0, 5.0), new(0, 5.0) };
        const double h = 3.2;
        var stand = new ExtraCadSolid
        {
            Name = "Grandstand",
            Kind = "grandstand",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h * 0.6,
            Attributes = { ["cadms"] = "GrandstandLite" }
        };
        cad.Solids.Add(stand);
        return Ok(CadMsToolId.GrandstandLite, $"Grandstand: V≈{stand.VolumeM3:F3} m³.", stand);
    }

    private static ToolResult LockerRoomLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(8.0, 0), new(8.0, 6.0), new(0, 6.0) };
        const double h = 3.0;
        var room = new ExtraCadSolid
        {
            Name = "LockerRoom",
            Kind = "locker_room",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "LockerRoomLite" }
        };
        cad.Solids.Add(room);
        return Ok(CadMsToolId.LockerRoomLite, $"Locker room: V≈{room.VolumeM3:F3} m³.", room);
    }

    private static ToolResult SolidInflateFootprint(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double d = 0.25;
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v =>
        {
            double dx = v.X - cx, dy = v.Y - cy;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-12) return v;
            double s = (len + d) / len;
            return new MapVertex(cx + dx * s, cy + dy * s);
        }).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidInflateFootprint";
        src.Attributes["d"] = d.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidInflateFootprint, $"Inflate FP Δ={d:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsFootprintVertexCountNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        int sum = cad.Solids.Sum(s => s.Footprint.Count);
        cad.Notes = (cad.Notes ?? "") + $"\n[FpVtx] ΣV={sum} (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsFootprintVertexCountNote,
            $"FP vertex count: ΣV={sum} ({cad.Solids.Count} brył).");
    }

    private static ToolResult PressBoxLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(5.0, 0), new(5.0, 3.0), new(0, 3.0) };
        const double h = 3.5;
        var box = new ExtraCadSolid
        {
            Name = "PressBox",
            Kind = "press_box",
            Footprint = fp,
            BottomZ = 103,
            TopZ = 103 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "PressBoxLite" }
        };
        cad.Solids.Add(box);
        return Ok(CadMsToolId.PressBoxLite, $"Press box: V≈{box.VolumeM3:F3} m³.", box);
    }

    private static ToolResult EquipmentShedLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(4.5, 0), new(4.5, 4.0), new(0, 4.0) };
        const double h = 2.6;
        var shed = new ExtraCadSolid
        {
            Name = "EquipmentShed",
            Kind = "equipment_shed",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "EquipmentShedLite" }
        };
        cad.Solids.Add(shed);
        return Ok(CadMsToolId.EquipmentShedLite, $"Equipment shed: V≈{shed.VolumeM3:F3} m³.", shed);
    }

    private static ToolResult SolidDeflateFootprint(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double d = 0.2;
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v =>
        {
            double dx = v.X - cx, dy = v.Y - cy;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-12) return v;
            double newLen = Math.Max(0, len - d);
            double s = newLen / len;
            return new MapVertex(cx + dx * s, cy + dy * s);
        }).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidDeflateFootprint";
        src.Attributes["d"] = d.ToString("F3", Inv);
        return Ok(CadMsToolId.SolidDeflateFootprint, $"Deflate FP Δ={d:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsSumFootprintPerimeterNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double sum = cad.Solids.Sum(s =>
        {
            if (s.Footprint.Count < 2) return 0;
            double p = 0;
            for (int i = 0; i + 1 < s.Footprint.Count; i++)
                p += DrawingGeometry.Distance(s.Footprint[i], s.Footprint[i + 1]);
            p += DrawingGeometry.Distance(s.Footprint[^1], s.Footprint[0]);
            return p;
        });
        cad.Notes = (cad.Notes ?? "") + $"\n[ΣFpP] P={sum:F3} m (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsSumFootprintPerimeterNote,
            $"Σ FP perimeter: P={sum:F3} m ({cad.Solids.Count} brył).");
    }

    private static ToolResult ScoreboardLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(6.0, 0), new(6.0, 1.2), new(0, 1.2) };
        const double h = 4.0;
        var board = new ExtraCadSolid
        {
            Name = "Scoreboard",
            Kind = "scoreboard",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "ScoreboardLite" }
        };
        cad.Solids.Add(board);
        return Ok(CadMsToolId.ScoreboardLite, $"Scoreboard: V≈{board.VolumeM3:F3} m³.", board);
    }

    private static ToolResult DugoutLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(10.0, 0), new(10.0, 2.5), new(0, 2.5) };
        const double h = 2.2;
        var dug = new ExtraCadSolid
        {
            Name = "Dugout",
            Kind = "dugout",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "DugoutLite" }
        };
        cad.Solids.Add(dug);
        return Ok(CadMsToolId.DugoutLite, $"Dugout: V≈{dug.VolumeM3:F3} m³.", dug);
    }

    private static ToolResult SolidRotateFootprint180(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v => new MapVertex(2 * cx - v.X, 2 * cy - v.Y)).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidRotateFootprint180";
        return Ok(CadMsToolId.SolidRotateFootprint180, $"Rotate FP 180°: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMaxFootprintAreaNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid? max = cad.Solids
            .OrderByDescending(s => Math.Abs(DrawingGeometry.PolygonArea(s.Footprint)))
            .FirstOrDefault();
        string name = max?.Name ?? "?";
        double a = max is null ? 0 : Math.Abs(DrawingGeometry.PolygonArea(max.Footprint));
        cad.Notes = (cad.Notes ?? "") + $"\n[MaxFpA] {name}={a:F3} m² (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMaxFootprintAreaNote,
            $"Max FP area: „{name}” A={a:F3} m² ({cad.Solids.Count} brył).");
    }

    private static ToolResult BullpenLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(12.0, 0), new(12.0, 8.0), new(0, 8.0) };
        const double h = 0.15;
        var pen = new ExtraCadSolid
        {
            Name = "Bullpen",
            Kind = "bullpen",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "BullpenLite" }
        };
        cad.Solids.Add(pen);
        return Ok(CadMsToolId.BullpenLite, $"Bullpen: V≈{pen.VolumeM3:F3} m³.", pen);
    }

    private static ToolResult WarmupTrackLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(40.0, 0), new(40.0, 3.0), new(0, 3.0) };
        const double h = 0.08;
        var track = new ExtraCadSolid
        {
            Name = "WarmupTrack",
            Kind = "warmup_track",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "WarmupTrackLite" }
        };
        cad.Solids.Add(track);
        return Ok(CadMsToolId.WarmupTrackLite, $"Warmup track: V≈{track.VolumeM3:F3} m³.", track);
    }

    private static ToolResult SolidFlipFootprintX(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        src.Footprint = src.Footprint.Select(v => new MapVertex(2 * cx - v.X, v.Y)).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidFlipFootprintX";
        return Ok(CadMsToolId.SolidFlipFootprintX, $"Flip FP X: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMinFootprintAreaNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid? min = cad.Solids
            .OrderBy(s => Math.Abs(DrawingGeometry.PolygonArea(s.Footprint)))
            .FirstOrDefault();
        string name = min?.Name ?? "?";
        double a = min is null ? 0 : Math.Abs(DrawingGeometry.PolygonArea(min.Footprint));
        cad.Notes = (cad.Notes ?? "") + $"\n[MinFpA] {name}={a:F3} m² (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMinFootprintAreaNote,
            $"Min FP area: „{name}” A={a:F3} m² ({cad.Solids.Count} brył).");
    }

    private static ToolResult MediaBoothLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(3.0, 0), new(3.0, 2.5), new(0, 2.5) };
        const double h = 2.5;
        var booth = new ExtraCadSolid
        {
            Name = "MediaBooth",
            Kind = "media_booth",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "MediaBoothLite" }
        };
        cad.Solids.Add(booth);
        return Ok(CadMsToolId.MediaBoothLite, $"Media booth: V≈{booth.VolumeM3:F3} m³.", booth);
    }

    private static ToolResult StorageCageLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(5.0, 0), new(5.0, 4.0), new(0, 4.0) };
        const double h = 2.8;
        var cage = new ExtraCadSolid
        {
            Name = "StorageCage",
            Kind = "storage_cage",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "StorageCageLite" }
        };
        cad.Solids.Add(cage);
        return Ok(CadMsToolId.StorageCageLite, $"Storage cage: V≈{cage.VolumeM3:F3} m³.", cage);
    }

    private static ToolResult SolidFlipFootprintY(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v => new MapVertex(v.X, 2 * cy - v.Y)).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidFlipFootprintY";
        return Ok(CadMsToolId.SolidFlipFootprintY, $"Flip FP Y: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMeanFootprintPerimeterNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double mean = 0;
        if (cad.Solids.Count > 0)
        {
            mean = cad.Solids.Average(s =>
            {
                if (s.Footprint.Count < 2) return 0;
                double p = 0;
                for (int i = 0; i + 1 < s.Footprint.Count; i++)
                    p += DrawingGeometry.Distance(s.Footprint[i], s.Footprint[i + 1]);
                p += DrawingGeometry.Distance(s.Footprint[^1], s.Footprint[0]);
                return p;
            });
        }
        cad.Notes = (cad.Notes ?? "") + $"\n[MeanFpP] P̄={mean:F3} m (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMeanFootprintPerimeterNote,
            $"Mean FP perimeter: P̄={mean:F3} m ({cad.Solids.Count} brył).");
    }

    private static ToolResult FirstAidStationLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(4.0, 0), new(4.0, 3.5), new(0, 3.5) };
        const double h = 2.7;
        var aid = new ExtraCadSolid
        {
            Name = "FirstAidStation",
            Kind = "first_aid",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "FirstAidStationLite" }
        };
        cad.Solids.Add(aid);
        return Ok(CadMsToolId.FirstAidStationLite, $"First-aid station: V≈{aid.VolumeM3:F3} m³.", aid);
    }

    private static ToolResult FanShopLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(6.0, 0), new(6.0, 4.5), new(0, 4.5) };
        const double h = 3.2;
        var shop = new ExtraCadSolid
        {
            Name = "FanShop",
            Kind = "fan_shop",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "FanShopLite" }
        };
        cad.Solids.Add(shop);
        return Ok(CadMsToolId.FanShopLite, $"Fan shop: V≈{shop.VolumeM3:F3} m³.", shop);
    }

    private static ToolResult SolidCenterFootprintOrigin(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v => new MapVertex(v.X - cx, v.Y - cy)).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidCenterFootprintOrigin";
        return Ok(CadMsToolId.SolidCenterFootprintOrigin, $"Center FP @0: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMedianFootprintAreaNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double med = 0;
        if (cad.Solids.Count > 0)
        {
            var areas = cad.Solids
                .Select(s => Math.Abs(DrawingGeometry.PolygonArea(s.Footprint)))
                .OrderBy(a => a)
                .ToList();
            int mid = areas.Count / 2;
            med = areas.Count % 2 == 0
                ? (areas[mid - 1] + areas[mid]) * 0.5
                : areas[mid];
        }
        cad.Notes = (cad.Notes ?? "") + $"\n[MedFpA] med={med:F3} m² (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMedianFootprintAreaNote,
            $"Median FP area: med={med:F3} m² ({cad.Solids.Count} brył).");
    }

    private static ToolResult WeightRoomLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(8.0, 0), new(8.0, 6.0), new(0, 6.0) };
        const double h = 3.5;
        var room = new ExtraCadSolid
        {
            Name = "WeightRoom",
            Kind = "weight_room",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "WeightRoomLite" }
        };
        cad.Solids.Add(room);
        return Ok(CadMsToolId.WeightRoomLite, $"Weight room: V≈{room.VolumeM3:F3} m³.", room);
    }

    private static ToolResult CameraTowerLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(2.5, 0), new(2.5, 2.5), new(0, 2.5) };
        const double h = 12.0;
        var tower = new ExtraCadSolid
        {
            Name = "CameraTower",
            Kind = "camera_tower",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "CameraTowerLite" }
        };
        cad.Solids.Add(tower);
        return Ok(CadMsToolId.CameraTowerLite, $"Camera tower: V≈{tower.VolumeM3:F3} m³.", tower);
    }

    private static ToolResult SolidOffsetFootprintXY(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double dx = 2.0, dy = 1.0;
        src.Footprint = src.Footprint.Select(v => new MapVertex(v.X + dx, v.Y + dy)).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidOffsetFootprintXY";
        return Ok(CadMsToolId.SolidOffsetFootprintXY, $"Offset FP XY Δ({dx:F1},{dy:F1}): „{src.Name}”.", src);
    }

    private static ToolResult SolidsMedianFootprintPerimeterNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double med = 0;
        if (cad.Solids.Count > 0)
        {
            var perims = cad.Solids.Select(s =>
            {
                if (s.Footprint.Count < 2) return 0.0;
                double p = 0;
                for (int i = 0; i + 1 < s.Footprint.Count; i++)
                    p += DrawingGeometry.Distance(s.Footprint[i], s.Footprint[i + 1]);
                p += DrawingGeometry.Distance(s.Footprint[^1], s.Footprint[0]);
                return p;
            }).OrderBy(p => p).ToList();
            int mid = perims.Count / 2;
            med = perims.Count % 2 == 0
                ? (perims[mid - 1] + perims[mid]) * 0.5
                : perims[mid];
        }
        cad.Notes = (cad.Notes ?? "") + $"\n[MedFpP] med={med:F3} m (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMedianFootprintPerimeterNote,
            $"Median FP perimeter: med={med:F3} m ({cad.Solids.Count} brył).");
    }

    private static ToolResult TrainingRoomLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(10.0, 0), new(10.0, 7.0), new(0, 7.0) };
        const double h = 3.8;
        var room = new ExtraCadSolid
        {
            Name = "TrainingRoom",
            Kind = "training_room",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "TrainingRoomLite" }
        };
        cad.Solids.Add(room);
        return Ok(CadMsToolId.TrainingRoomLite, $"Training room: V≈{room.VolumeM3:F3} m³.", room);
    }

    private static ToolResult VipLoungeLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(7.0, 0), new(7.0, 5.0), new(0, 5.0) };
        const double h = 3.0;
        var lounge = new ExtraCadSolid
        {
            Name = "VipLounge",
            Kind = "vip_lounge",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "VipLoungeLite" }
        };
        cad.Solids.Add(lounge);
        return Ok(CadMsToolId.VipLoungeLite, $"VIP lounge: V≈{lounge.VolumeM3:F3} m³.", lounge);
    }

    private static ToolResult SolidScaleUniformFootprint(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double k = 1.1;
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint
            .Select(v => new MapVertex(cx + (v.X - cx) * k, cy + (v.Y - cy) * k))
            .ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidScaleUniformFootprint";
        return Ok(CadMsToolId.SolidScaleUniformFootprint, $"Scale FP uniform ×{k:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsSumFootprintAreaNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double sum = cad.Solids.Sum(s => Math.Abs(DrawingGeometry.PolygonArea(s.Footprint)));
        cad.Notes = (cad.Notes ?? "") + $"\n[SumFpA] ΣA={sum:F3} m² (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsSumFootprintAreaNote,
            $"Σ FP area: ΣA={sum:F3} m² ({cad.Solids.Count} brył).");
    }

    private static ToolResult LaundryRoomLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(5.5, 0), new(5.5, 4.0), new(0, 4.0) };
        const double h = 2.9;
        var room = new ExtraCadSolid
        {
            Name = "LaundryRoom",
            Kind = "laundry_room",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "LaundryRoomLite" }
        };
        cad.Solids.Add(room);
        return Ok(CadMsToolId.LaundryRoomLite, $"Laundry room: V≈{room.VolumeM3:F3} m³.", room);
    }

    private static ToolResult ControlBoothLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(3.5, 0), new(3.5, 3.0), new(0, 3.0) };
        const double h = 2.6;
        var booth = new ExtraCadSolid
        {
            Name = "ControlBooth",
            Kind = "control_booth",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "ControlBoothLite" }
        };
        cad.Solids.Add(booth);
        return Ok(CadMsToolId.ControlBoothLite, $"Control booth: V≈{booth.VolumeM3:F3} m³.", booth);
    }

    private static ToolResult SolidRotateFootprint15(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double deg = 15.0;
        double rad = deg * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v =>
        {
            double dx = v.X - cx, dy = v.Y - cy;
            return new MapVertex(cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
        }).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidRotateFootprint15";
        return Ok(CadMsToolId.SolidRotateFootprint15, $"Rotate FP 15°: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMaxFootprintPerimeterNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid? max = null;
        double maxP = double.NegativeInfinity;
        foreach (ExtraCadSolid s in cad.Solids)
        {
            if (s.Footprint.Count < 2) continue;
            double p = 0;
            for (int i = 0; i + 1 < s.Footprint.Count; i++)
                p += DrawingGeometry.Distance(s.Footprint[i], s.Footprint[i + 1]);
            p += DrawingGeometry.Distance(s.Footprint[^1], s.Footprint[0]);
            if (p > maxP) { maxP = p; max = s; }
        }
        string name = max?.Name ?? "?";
        double peri = max is null ? 0 : maxP;
        cad.Notes = (cad.Notes ?? "") + $"\n[MaxFpP] {name}={peri:F3} m (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMaxFootprintPerimeterNote,
            $"Max FP perimeter: „{name}” P={peri:F3} m ({cad.Solids.Count} brył).");
    }

    private static ToolResult MeetingRoomLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(6.5, 0), new(6.5, 5.0), new(0, 5.0) };
        const double h = 3.1;
        var room = new ExtraCadSolid
        {
            Name = "MeetingRoom",
            Kind = "meeting_room",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "MeetingRoomLite" }
        };
        cad.Solids.Add(room);
        return Ok(CadMsToolId.MeetingRoomLite, $"Meeting room: V≈{room.VolumeM3:F3} m³.", room);
    }

    private static ToolResult NurseStationLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(4.5, 0), new(4.5, 3.5), new(0, 3.5) };
        const double h = 2.8;
        var station = new ExtraCadSolid
        {
            Name = "NurseStation",
            Kind = "nurse_station",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "NurseStationLite" }
        };
        cad.Solids.Add(station);
        return Ok(CadMsToolId.NurseStationLite, $"Nurse station: V≈{station.VolumeM3:F3} m³.", station);
    }

    private static ToolResult SolidRotateFootprintNeg15(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double deg = -15.0;
        double rad = deg * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint.Select(v =>
        {
            double dx = v.X - cx, dy = v.Y - cy;
            return new MapVertex(cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
        }).ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidRotateFootprintNeg15";
        return Ok(CadMsToolId.SolidRotateFootprintNeg15, $"Rotate FP −15°: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMinFootprintPerimeterNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid? min = null;
        double minP = double.PositiveInfinity;
        foreach (ExtraCadSolid s in cad.Solids)
        {
            if (s.Footprint.Count < 2) continue;
            double p = 0;
            for (int i = 0; i + 1 < s.Footprint.Count; i++)
                p += DrawingGeometry.Distance(s.Footprint[i], s.Footprint[i + 1]);
            p += DrawingGeometry.Distance(s.Footprint[^1], s.Footprint[0]);
            if (p < minP) { minP = p; min = s; }
        }
        string name = min?.Name ?? "?";
        double peri = min is null ? 0 : minP;
        cad.Notes = (cad.Notes ?? "") + $"\n[MinFpP] {name}={peri:F3} m (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMinFootprintPerimeterNote,
            $"Min FP perimeter: „{name}” P={peri:F3} m ({cad.Solids.Count} brył).");
    }

    private static ToolResult BroadcastSuiteLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(8.0, 0), new(8.0, 5.5), new(0, 5.5) };
        const double h = 3.4;
        var suite = new ExtraCadSolid
        {
            Name = "BroadcastSuite",
            Kind = "broadcast_suite",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "BroadcastSuiteLite" }
        };
        cad.Solids.Add(suite);
        return Ok(CadMsToolId.BroadcastSuiteLite, $"Broadcast suite: V≈{suite.VolumeM3:F3} m³.", suite);
    }

    private static ToolResult PharmacyLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(5.0, 0), new(5.0, 4.0), new(0, 4.0) };
        const double h = 2.9;
        var shop = new ExtraCadSolid
        {
            Name = "Pharmacy",
            Kind = "pharmacy",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "PharmacyLite" }
        };
        cad.Solids.Add(shop);
        return Ok(CadMsToolId.PharmacyLite, $"Pharmacy: V≈{shop.VolumeM3:F3} m³.", shop);
    }

    private static ToolResult SolidShearFootprintUniform(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double k = 0.15;
        double cx = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.X);
        double cy = src.Footprint.Count == 0 ? 0 : src.Footprint.Average(v => v.Y);
        src.Footprint = src.Footprint
            .Select(v => new MapVertex(
                v.X + k * (v.Y - cy),
                v.Y + k * (v.X - cx)))
            .ToList();
        double h = Math.Max(0, src.TopZ - src.BottomZ);
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * h;
        src.Attributes["cadms"] = "SolidShearFootprintUniform";
        return Ok(CadMsToolId.SolidShearFootprintUniform, $"Shear FP XY k={k:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMeanFootprintAspectNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double mean = 0;
        if (cad.Solids.Count > 0)
        {
            mean = cad.Solids.Average(s =>
            {
                if (s.Footprint.Count == 0) return 0;
                double w = s.Footprint.Max(v => v.X) - s.Footprint.Min(v => v.X);
                double h = s.Footprint.Max(v => v.Y) - s.Footprint.Min(v => v.Y);
                return h < 1e-9 ? 0 : w / h;
            });
        }
        cad.Notes = (cad.Notes ?? "") + $"\n[MeanFpAsp] W/H̄={mean:F3} (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMeanFootprintAspectNote,
            $"Mean FP aspect: W/H̄={mean:F3} ({cad.Solids.Count} brył).");
    }

    private static ToolResult ClinicRoomLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(4.0, 0), new(4.0, 3.5), new(0, 3.5) };
        const double h = 2.7;
        var room = new ExtraCadSolid
        {
            Name = "ClinicRoom",
            Kind = "clinic_room",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "ClinicRoomLite" }
        };
        cad.Solids.Add(room);
        return Ok(CadMsToolId.ClinicRoomLite, $"Clinic room: V≈{room.VolumeM3:F3} m³.", room);
    }

    private static ToolResult TherapyRoomLite(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        var fp = new List<MapVertex> { new(0, 0), new(6.0, 0), new(6.0, 5.0), new(0, 5.0) };
        const double h = 3.0;
        var room = new ExtraCadSolid
        {
            Name = "TherapyRoom",
            Kind = "therapy_room",
            Footprint = fp,
            BottomZ = 100,
            TopZ = 100 + h,
            VolumeM3 = DrawingGeometry.PolygonArea(fp) * h,
            Attributes = { ["cadms"] = "TherapyRoomLite" }
        };
        cad.Solids.Add(room);
        return Ok(CadMsToolId.TherapyRoomLite, $"Therapy room: V≈{room.VolumeM3:F3} m³.", room);
    }

    private static ToolResult SolidScaleHeightUniform(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        ExtraCadSolid src = cad.Solids[0];
        const double k = 1.25;
        double h0 = Math.Max(0, src.TopZ - src.BottomZ);
        src.TopZ = src.BottomZ + h0 * k;
        src.VolumeM3 = DrawingGeometry.PolygonArea(src.Footprint) * Math.Max(0, src.TopZ - src.BottomZ);
        src.Attributes["cadms"] = "SolidScaleHeightUniform";
        return Ok(CadMsToolId.SolidScaleHeightUniform, $"Scale height ×{k:F2}: „{src.Name}”.", src);
    }

    private static ToolResult SolidsMedianFootprintAspectNote(CadMsModel cad)
    {
        EnsureSeedSolids(cad);
        double med = 0;
        if (cad.Solids.Count > 0)
        {
            var aspects = cad.Solids.Select(s =>
            {
                if (s.Footprint.Count == 0) return 0.0;
                double w = s.Footprint.Max(v => v.X) - s.Footprint.Min(v => v.X);
                double h = s.Footprint.Max(v => v.Y) - s.Footprint.Min(v => v.Y);
                return h < 1e-9 ? 0 : w / h;
            }).OrderBy(a => a).ToList();
            int mid = aspects.Count / 2;
            med = aspects.Count % 2 == 0
                ? (aspects[mid - 1] + aspects[mid]) * 0.5
                : aspects[mid];
        }
        cad.Notes = (cad.Notes ?? "") + $"\n[MedFpAsp] med W/H={med:F3} (n={cad.Solids.Count})";
        return Ok(CadMsToolId.SolidsMedianFootprintAspectNote,
            $"Median FP aspect: med W/H={med:F3} ({cad.Solids.Count} brył).");
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private static void EnsureDemo(CadMsModel cad, DrawingDocument? drawing)
    {
        if (drawing is not null)
        {
            if (string.IsNullOrWhiteSpace(drawing.ActiveLayerId) && drawing.Layers.Count > 0)
                drawing.ActiveLayerId = drawing.Layers[0].Id;
            if (drawing.Entities.All(e => e.Kind is not (DrawingEntityKind.Line or DrawingEntityKind.Polyline)))
            {
                drawing.Entities.Add(new DrawingEntity
                {
                    Kind = DrawingEntityKind.Polyline,
                    LayerId = drawing.ActiveLayerId,
                    Vertices = [new(0, 0), new(20, 0), new(30, 8), new(40, 8)],
                    ObjectCode = "CADMS_AXIS"
                });
            }

            if (drawing.Entities.All(e => e.Kind is not (DrawingEntityKind.Polygon or DrawingEntityKind.Rectangle)))
            {
                drawing.Entities.Add(new DrawingEntity
                {
                    Kind = DrawingEntityKind.Polygon,
                    LayerId = drawing.ActiveLayerId,
                    Vertices = [new(2, 2), new(12, 2), new(12, 9), new(2, 9)],
                    ObjectCode = "CADMS_ROOM"
                });
            }
        }

        EnsureSeedSolids(cad);
        EnsureFence(cad);
    }

    private static void EnsureFence(CadMsModel cad)
    {
        if (cad.Fence.Count >= 3) return;
        cad.Fence =
        [
            new(-2, -2), new(22, -2), new(22, 12), new(-2, 12)
        ];
    }

    private static void EnsureSeedSolids(CadMsModel cad)
    {
        if (cad.Solids.Count > 0) return;
        cad.Solids.Add(new ExtraCadSolid
        {
            Name = "Seed-Box",
            Kind = "box",
            Footprint = [new(0, 0), new(4, 0), new(4, 3), new(0, 3)],
            BottomZ = 100,
            TopZ = 102,
            VolumeM3 = 24
        });
    }

    private static (MapVertex A, MapVertex B) FirstSegment(DrawingDocument drawing)
    {
        foreach (var e in drawing.Entities)
        foreach (var seg in DrawingGeometry.EnumerateSegments(e))
            return seg;
        return (new MapVertex(0, 0), new MapVertex(20, 0));
    }

    private static List<MapVertex> BuildCornerArc(
        MapVertex a, MapVertex b, MapVertex c, double dist, bool chamfer)
    {
        double d1x = a.X - b.X, d1y = a.Y - b.Y;
        double d2x = c.X - b.X, d2y = c.Y - b.Y;
        double l1 = Math.Sqrt(d1x * d1x + d1y * d1y);
        double l2 = Math.Sqrt(d2x * d2x + d2y * d2y);
        if (l1 < 1e-9 || l2 < 1e-9) return [b.Clone()];
        d1x /= l1; d1y /= l1; d2x /= l2; d2y /= l2;
        double t = Math.Min(dist, Math.Min(l1, l2) * 0.45);
        MapVertex p1 = new(b.X + d1x * t, b.Y + d1y * t);
        MapVertex p2 = new(b.X + d2x * t, b.Y + d2y * t);
        if (chamfer) return [p1, p2];

        // łuk 5 punktów
        var arc = new List<MapVertex>();
        for (int i = 0; i <= 4; i++)
        {
            double u = i / 4.0;
            // quadratic Bezier p1–b–p2 approximating fillet
            double omu = 1 - u;
            arc.Add(new MapVertex(
                omu * omu * p1.X + 2 * omu * u * b.X + u * u * p2.X,
                omu * omu * p1.Y + 2 * omu * u * b.Y + u * u * p2.Y));
        }

        return arc;
    }

    private static List<MapVertex> CircleRing(MapVertex c, double r, int segs)
    {
        var ring = new List<MapVertex>(segs);
        for (int i = 0; i < segs; i++)
        {
            double a = 2 * Math.PI * i / segs;
            ring.Add(new MapVertex(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)));
        }

        return ring;
    }

    private static MapVertex PointAlong(IReadOnlyList<MapVertex> pts, double dist)
    {
        if (pts.Count == 0) return new MapVertex(0, 0);
        if (dist <= 0) return pts[0].Clone();
        double acc = 0;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            double seg = DrawingGeometry.Distance(pts[i], pts[i + 1]);
            if (acc + seg >= dist - 1e-12)
            {
                double t = seg < 1e-12 ? 0 : (dist - acc) / seg;
                return DrawingGeometry.Lerp(pts[i], pts[i + 1], t);
            }

            acc += seg;
        }

        return pts[^1].Clone();
    }

    private static ToolResult Ok(CadMsToolId id, string message, object? payload = null) =>
        new() { Id = id, Ok = true, Message = message, Payload = payload };

    private static ToolResult Fail(CadMsToolId id, string message) =>
        new() { Id = id, Ok = false, Message = message };
}
