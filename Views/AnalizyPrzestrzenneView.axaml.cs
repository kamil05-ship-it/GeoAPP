using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GeoAPP.Models.Analysis;
using GeoAPP.ViewModels;

namespace GeoAPP.Views;

public partial class AnalizyPrzestrzenneView : UserControl
{
    public AnalizyPrzestrzenneView()
    {
        InitializeComponent();
    }

    private AnalizyPrzestrzenneViewModel? Vm => DataContext as AnalizyPrzestrzenneViewModel;

    private void ToolPan_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.ToolMode = AnalysisToolMode.Pan;
    }

    private void Fit_Click(object? sender, RoutedEventArgs e) => Vm?.FitToContent();

    private void Reload_Click(object? sender, RoutedEventArgs e) => Vm?.ReloadFromProject();

    private void Map2D_Click(object? sender, RoutedEventArgs e) => Vm?.ShowMap2D();
    private void Map3D_Click(object? sender, RoutedEventArgs e) => Vm?.ShowMap3D();
    private void HistDem_Click(object? sender, RoutedEventArgs e) => Vm?.ShowDemHistogram();
    private void HistVec_Click(object? sender, RoutedEventArgs e) => Vm?.ShowVectorHistogram();
    private void CatRend_Click(object? sender, RoutedEventArgs e) => Vm?.ApplyCategorizedRenderer();
    private void GradRend_Click(object? sender, RoutedEventArgs e) => Vm?.ApplyGraduatedRenderer();
    private void SingleRend_Click(object? sender, RoutedEventArgs e) => Vm?.ApplySingleRenderer();
    private void Labels_Click(object? sender, RoutedEventArgs e) => Vm?.ToggleLayerLabels();
    private void Opacity_Click(object? sender, RoutedEventArgs e) => Vm?.ApplyLayerOpacity();
    private void SlopeRas_Click(object? sender, RoutedEventArgs e) => Vm?.RunSlopeRaster();
    private void FillSink_Click(object? sender, RoutedEventArgs e) => Vm?.RunFillSinks();
    private void Viewshed_Click(object? sender, RoutedEventArgs e) => Vm?.RunViewshed();
    private void Proximity_Click(object? sender, RoutedEventArgs e) => Vm?.RunProximity();
    private void LineDens_Click(object? sender, RoutedEventArgs e) => Vm?.RunLineDensity();
    private void Dbscan_Click(object? sender, RoutedEventArgs e) => Vm?.RunDbscan();
    private void PixPoly_Click(object? sender, RoutedEventArgs e) => Vm?.RunPixelsToPolygons();
    private void ZonalHist_Click(object? sender, RoutedEventArgs e) => Vm?.RunZonalHistogram();
    private void TopoCol_Click(object? sender, RoutedEventArgs e) => Vm?.RunTopologicalColoring();
    private void Unique_Click(object? sender, RoutedEventArgs e) => Vm?.RunUniqueValues();
    private void Nni_Click(object? sender, RoutedEventArgs e) => Vm?.RunNearestNeighbour();
    private void ShortLn_Click(object? sender, RoutedEventArgs e) => Vm?.RunShortestLine();
    private void PtSurf_Click(object? sender, RoutedEventArgs e) => Vm?.RunPointOnSurface();
    private void InterpLn_Click(object? sender, RoutedEventArgs e) => Vm?.RunInterpolatePoint();
    private void Substr_Click(object? sender, RoutedEventArgs e) => Vm?.RunLineSubstring();
    private void Rhr_Click(object? sender, RoutedEventArgs e) => Vm?.RunRightHandRule();
    private void Rescale_Click(object? sender, RoutedEventArgs e) => Vm?.RunRescaleRaster();
    private void RoundRas_Click(object? sender, RoutedEventArgs e) => Vm?.RunRoundRaster();
    private void AnalysisLayerVisibility_Click(object? sender, RoutedEventArgs e) => Vm?.RequestMapInvalidatePublic();

    private void MeasurePick_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.ToolMode = AnalysisToolMode.MeasurePick;
    }

    private void MeasureLengths_Click(object? sender, RoutedEventArgs e) => Vm?.RunMeasureLengths();

    private void MeasureAreas_Click(object? sender, RoutedEventArgs e) => Vm?.RunMeasureAreas();

    private void ParcelReport_Click(object? sender, RoutedEventArgs e) => Vm?.RunParcelReport();

    private void MeasureAll_Click(object? sender, RoutedEventArgs e) => Vm?.RunMeasureAll();

    private void Nearest_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.ToolMode = AnalysisToolMode.NearestPoint;
    }

    private void SelectInPolygon_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.ToolMode = AnalysisToolMode.SelectInPolygon;
    }

    private void SelectRange_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        Vm.ToolMode = AnalysisToolMode.SelectWithinRange;
    }



    private void LayerStats_Click(object? sender, RoutedEventArgs e) => Vm?.RunLayerStatistics();
    private void AllLayerStats_Click(object? sender, RoutedEventArgs e) => Vm?.RunAllLayerStatistics();
    private void Contours_Click(object? sender, RoutedEventArgs e) => Vm?.RunContours();
    private void Dem_Click(object? sender, RoutedEventArgs e) => Vm?.RunBuildDem();
    private void Zonal_Click(object? sender, RoutedEventArgs e) => Vm?.RunZonalStatistics();
    private void Volume_Click(object? sender, RoutedEventArgs e) => Vm?.RunSurfaceVolume();
    private void Profile_Click(object? sender, RoutedEventArgs e) => Vm?.RunElevationProfile();
    private void Hillshade_Click(object? sender, RoutedEventArgs e) => Vm?.RunHillshade();
    private void Tin_Click(object? sender, RoutedEventArgs e) => Vm?.RunTinDem();
    private void NaturalNeighbor_Click(object? sender, RoutedEventArgs e) => Vm?.RunNaturalNeighborDem();
    private void IsolinesDem_Click(object? sender, RoutedEventArgs e) => Vm?.RunContoursFromDem();
    private void ContourPoly_Click(object? sender, RoutedEventArgs e) => Vm?.RunContourPolygons();
    private void SmoothContours_Click(object? sender, RoutedEventArgs e) => Vm?.RunSmoothContours();

    private async void ExportDem_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        TopLevel? top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null) return;

        IStorageFile? file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Eksport DEM",
            SuggestedFileName = "dem.tif",
            DefaultExtension = "tif",
            FileTypeChoices =
            [
                new FilePickerFileType("GeoTIFF") { Patterns = ["*.tif", "*.tiff"] },
                new FilePickerFileType("ESRI ASCII") { Patterns = ["*.asc"] },
                new FilePickerFileType("XYZ") { Patterns = ["*.xyz", "*.txt"] }
            ]
        });
        if (file is null) return;
        string? path = file.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        Vm.ExportDemRaster(path);
    }

    private async void ImportDem_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        TopLevel? top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null) return;

        IReadOnlyList<IStorageFile> files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import DEM / raster H",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Raster H") { Patterns = ["*.tif", "*.tiff", "*.asc", "*.xyz", "*.txt", "*.csv"] }
            ]
        });
        if (files.Count == 0) return;
        string? path = files[0].TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        Vm.ImportDemRaster(path);
    }

    private void Buffer_Click(object? sender, RoutedEventArgs e) => Vm?.RunBuffer();
    private void Intersect_Click(object? sender, RoutedEventArgs e) => Vm?.RunIntersection();
    private void Clip_Click(object? sender, RoutedEventArgs e) => Vm?.RunClip();
    private void Union_Click(object? sender, RoutedEventArgs e) => Vm?.RunUnion();
    private void Difference_Click(object? sender, RoutedEventArgs e) => Vm?.RunDifference();
    private void Dissolve_Click(object? sender, RoutedEventArgs e) => Vm?.RunDissolve();
    private void BufferDissolve_Click(object? sender, RoutedEventArgs e) => Vm?.RunBufferDissolved();
    private void Centroids_Click(object? sender, RoutedEventArgs e) => Vm?.RunCentroids();
    private void Poles_Click(object? sender, RoutedEventArgs e) => Vm?.RunPolesOfInaccessibility();
    private void Voronoi_Click(object? sender, RoutedEventArgs e) => Vm?.RunVoronoi();
    private void Delaunay_Click(object? sender, RoutedEventArgs e) => Vm?.RunDelaunay();
    private void Densify_Click(object? sender, RoutedEventArgs e) => Vm?.RunDensify();
    private void SimplifyLayer_Click(object? sender, RoutedEventArgs e) => Vm?.RunSimplifyLayer();
    private void MultiToSingle_Click(object? sender, RoutedEventArgs e) => Vm?.RunMultipartToSingle();
    private void SingleToMulti_Click(object? sender, RoutedEventArgs e) => Vm?.RunSingleToMultipart();
    private void SelectIntersect_Click(object? sender, RoutedEventArgs e) => Vm?.RunSelectIntersect();
    private void SelectWithin_Click(object? sender, RoutedEventArgs e) => Vm?.RunSelectWithin();
    private void SelectTouches_Click(object? sender, RoutedEventArgs e) => Vm?.RunSelectTouches();
    private void SelectDistance_Click(object? sender, RoutedEventArgs e) => Vm?.RunSelectWithinDistance();
    private void MultiRing_Click(object? sender, RoutedEventArgs e) => Vm?.RunMultiRingBuffer();
    private void SymDiff_Click(object? sender, RoutedEventArgs e) => Vm?.RunSymDifference();
    private void ExtractVert_Click(object? sender, RoutedEventArgs e) => Vm?.RunExtractVertices();
    private void PointsAlong_Click(object? sender, RoutedEventArgs e) => Vm?.RunPointsAlong();
    private void CreateGrid_Click(object? sender, RoutedEventArgs e) => Vm?.RunCreateGrid();
    private void DistMatrix_Click(object? sender, RoutedEventArgs e) => Vm?.RunDistanceMatrix();
    private void JoinNear_Click(object? sender, RoutedEventArgs e) => Vm?.RunJoinNearest();
    private void Heatmap_Click(object? sender, RoutedEventArgs e) => Vm?.RunHeatmap();
    private void Tpi_Click(object? sender, RoutedEventArgs e) => Vm?.RunTpiRoughness();

    private void FieldCalc_Click(object? sender, RoutedEventArgs e) => Vm?.RunFieldCalculator();
    private void Expression_Click(object? sender, RoutedEventArgs e) => Vm?.RunSelectByExpression();
    private void JoinLoc_Click(object? sender, RoutedEventArgs e) => Vm?.RunJoinByLocation();
    private void Merge_Click(object? sender, RoutedEventArgs e) => Vm?.RunMergeLayers();
    private void FixGeom_Click(object? sender, RoutedEventArgs e) => Vm?.RunFixGeometries();
    private void JoinField_Click(object? sender, RoutedEventArgs e) => Vm?.RunJoinByField();
    private void CountPts_Click(object? sender, RoutedEventArgs e) => Vm?.RunCountPointsInPolygon();
    private void Reproject_Click(object? sender, RoutedEventArgs e) => Vm?.RunReprojectLayer();
    private void Aspect_Click(object? sender, RoutedEventArgs e) => Vm?.RunAspect();
    private void Warp_Click(object? sender, RoutedEventArgs e) => Vm?.RunWarpRaster();
    private void Rasterize_Click(object? sender, RoutedEventArgs e) => Vm?.RunRasterize();
    private void Polygonize_Click(object? sender, RoutedEventArgs e) => Vm?.RunPolygonize();
    private void HoleFill_Click(object? sender, RoutedEventArgs e) => Vm?.RunFillDemHoles();
    private void ZonalAdv_Click(object? sender, RoutedEventArgs e) => Vm?.RunZonalAdvanced();
    private void RasterCalc_Click(object? sender, RoutedEventArgs e) => Vm?.RunRasterCalc();
    private void Reclass_Click(object? sender, RoutedEventArgs e) => Vm?.RunReclassify();
    private void ClipRaster_Click(object? sender, RoutedEventArgs e) => Vm?.RunClipRasterToMask();
    private void DemQa_Click(object? sender, RoutedEventArgs e) => Vm?.RunDemQa();

    private void Topology_Click(object? sender, RoutedEventArgs e) => Vm?.RunTopologyCheck();
    private void Shortest_Click(object? sender, RoutedEventArgs e) => Vm?.RunShortestPath();
    private void ServiceArea_Click(object? sender, RoutedEventArgs e) => Vm?.RunServiceArea();
    private void BufAttr_Click(object? sender, RoutedEventArgs e) => Vm?.RunBufferByAttribute();
    private void SplitField_Click(object? sender, RoutedEventArgs e) => Vm?.RunSplitByField();
    private void SnapBatch_Click(object? sender, RoutedEventArgs e) => Vm?.RunSnapBatch();
    private void StatsCat_Click(object? sender, RoutedEventArgs e) => Vm?.RunStatsByCategories();
    private void Aggregate_Click(object? sender, RoutedEventArgs e) => Vm?.RunAggregateByField();
    private void Offset_Click(object? sender, RoutedEventArgs e) => Vm?.RunOffsetLines();
    private void Eliminate_Click(object? sender, RoutedEventArgs e) => Vm?.RunEliminate();
    private void MeanXy_Click(object? sender, RoutedEventArgs e) => Vm?.RunMeanCoordinates();
    private void RegularPts_Click(object? sender, RoutedEventArgs e) => Vm?.RunRegularPoints();
    private void RandomPts_Click(object? sender, RoutedEventArgs e) => Vm?.RunRandomPoints();
    private void Ombb_Click(object? sender, RoutedEventArgs e) => Vm?.RunOrientedBBox();
    private void Concave_Click(object? sender, RoutedEventArgs e) => Vm?.RunConcaveHull();
    private void Extend_Click(object? sender, RoutedEventArgs e) => Vm?.RunExtendShorten();
    private void Explode_Click(object? sender, RoutedEventArgs e) => Vm?.RunExplodeLines();
    private void Collect_Click(object? sender, RoutedEventArgs e) => Vm?.RunCollectLines();
    private void MergeR_Click(object? sender, RoutedEventArgs e) => Vm?.RunMergeRasters();
    private void ClipExt_Click(object? sender, RoutedEventArgs e) => Vm?.RunClipRasterExtent();
    private void PixPts_Click(object? sender, RoutedEventArgs e) => Vm?.RunRasterPixelsToPoints();
    private void RDeep_Click(object? sender, RoutedEventArgs e) => Vm?.RunRasterDeepCalc();
    private void Ctr2Dem_Click(object? sender, RoutedEventArgs e) => Vm?.RunContoursToDem();
    private void Dem2Ctr_Click(object? sender, RoutedEventArgs e) => Vm?.RunLabeledContoursFromDem();
    private void Stockpile_Click(object? sender, RoutedEventArgs e) => Vm?.RunStockpileWizard();
    private void Pad_Click(object? sender, RoutedEventArgs e) => Vm?.RunBuildingPad();
    private void DsmCtr_Click(object? sender, RoutedEventArgs e) => Vm?.RunContoursFromDsmOneClick();
    private void Atlas_Click(object? sender, RoutedEventArgs e) => Vm?.RunMapAtlas();

    private void HexGrid_Click(object? sender, RoutedEventArgs e) => Vm?.RunHexGrid();
    private void Tri_Click(object? sender, RoutedEventArgs e) => Vm?.RunTri();
    private void HubLines_Click(object? sender, RoutedEventArgs e) => Vm?.RunHubLines();
    private void SplitLines_Click(object? sender, RoutedEventArgs e) => Vm?.RunSplitWithLines();
    private void Affine_Click(object? sender, RoutedEventArgs e) => Vm?.RunAffine();
    private void Convex_Click(object? sender, RoutedEventArgs e) => Vm?.RunConvexHull();
    private void MinCircle_Click(object? sender, RoutedEventArgs e) => Vm?.RunMinCircle();
    private void Poly2Lines_Click(object? sender, RoutedEventArgs e) => Vm?.RunPolygonToLines();
    private void Lines2Poly_Click(object? sender, RoutedEventArgs e) => Vm?.RunLinesToPolygons();
    private void LineX_Click(object? sender, RoutedEventArgs e) => Vm?.RunLineIntersections();
    private void Boundary_Click(object? sender, RoutedEventArgs e) => Vm?.RunBoundary();
    private void ReverseL_Click(object? sender, RoutedEventArgs e) => Vm?.RunReverseLines();
    private void DensifyN_Click(object? sender, RoutedEventArgs e) => Vm?.RunDensifyByCount();
    private void Rectangularize_Click(object? sender, RoutedEventArgs e) => Vm?.RunRectangularize();
    private void DeleteHoles_Click(object? sender, RoutedEventArgs e) => Vm?.RunDeleteHoles();
    private void KeepN_Click(object? sender, RoutedEventArgs e) => Vm?.RunKeepNLargest();
    private void SampleRaster_Click(object? sender, RoutedEventArgs e) => Vm?.RunSampleRasterBatch();
    private void Orthogonalize_Click(object? sender, RoutedEventArgs e) => Vm?.RunOrthogonalize();
    private void Smooth_Click(object? sender, RoutedEventArgs e) => Vm?.RunSmoothChaikin();
    private void ExtendL_Click(object? sender, RoutedEventArgs e) => Vm?.RunExtendLines();
    private void PointsPath_Click(object? sender, RoutedEventArgs e) => Vm?.RunPointsToPath();
    private void Drape_Click(object? sender, RoutedEventArgs e) => Vm?.RunDrapeOnDem();
    private void ShortenL_Click(object? sender, RoutedEventArgs e) => Vm?.RunShortenLines();
    private void RotateC_Click(object? sender, RoutedEventArgs e) => Vm?.RunRotateAroundCentroid();
    private void MergeAdj_Click(object? sender, RoutedEventArgs e) => Vm?.RunMergeAdjacentLines();
    private void ScaleC_Click(object? sender, RoutedEventArgs e) => Vm?.RunScaleAroundCentroid();
    private void TranslBear_Click(object? sender, RoutedEventArgs e) => Vm?.RunTranslateByBearing();
    private void FilterArea_Click(object? sender, RoutedEventArgs e) => Vm?.RunFilterByMinArea();
    private void SegAngles_Click(object? sender, RoutedEventArgs e) => Vm?.RunSegmentAngles();
    private void MirrorH_Click(object? sender, RoutedEventArgs e) => Vm?.RunMirrorHorizontal();
    private void MirrorV_Click(object? sender, RoutedEventArgs e) => Vm?.RunMirrorVertical();
    private void NoCollinear_Click(object? sender, RoutedEventArgs e) => Vm?.RunRemoveCollinear();
    private void Overlaps_Click(object? sender, RoutedEventArgs e) => Vm?.RunOverlapCentroids();
    private void ClipExtOn_Click(object? sender, RoutedEventArgs e) => Vm?.RunClipToExtent();
    private void GeomAttr_Click(object? sender, RoutedEventArgs e) => Vm?.RunAddGeometryAttributes();
    private void SortArea_Click(object? sender, RoutedEventArgs e) => Vm?.RunSortByArea();
    private void FixBuf_Click(object? sender, RoutedEventArgs e) => Vm?.RunFixedWidthBuffer();
    private void Midpoints_Click(object? sender, RoutedEventArgs e) => Vm?.RunExtractMidpoints();
    private void Endpoints_Click(object? sender, RoutedEventArgs e) => Vm?.RunExtractEndpoints();
    private void DupOff_Click(object? sender, RoutedEventArgs e) => Vm?.RunDuplicateWithOffset();
    private void VtxCount_Click(object? sender, RoutedEventArgs e) => Vm?.RunCountVertices();
    private void RandSub_Click(object? sender, RoutedEventArgs e) => Vm?.RunRandomSubset();
    private void JoinCnt_Click(object? sender, RoutedEventArgs e) => Vm?.RunSpatialJoinCount();
    private void BearStat_Click(object? sender, RoutedEventArgs e) => Vm?.RunLineBearingStats();
    private void CloseRing_Click(object? sender, RoutedEventArgs e) => Vm?.RunCloseRings();
    private void PolyCent_Click(object? sender, RoutedEventArgs e) => Vm?.RunPolygonsToCentroids();
    private void LineAng_Click(object? sender, RoutedEventArgs e) => Vm?.RunAngleBetweenLines();
    private void Obb_Click(object? sender, RoutedEventArgs e) => Vm?.RunOrientedBoundingBoxes();
    private void PolyBbox_Click(object? sender, RoutedEventArgs e) => Vm?.RunPolylineToBbox();
    private void ExplodeSeg_Click(object? sender, RoutedEventArgs e) => Vm?.RunExplodeToSegments();
    private void SnapVtx_Click(object? sender, RoutedEventArgs e) => Vm?.RunSnapVertices();
    private void MinLen_Click(object? sender, RoutedEventArgs e) => Vm?.RunFilterByMinLength();
    private void PtsAlong_Click(object? sender, RoutedEventArgs e) => Vm?.RunPointsAlongLines();
    private void OffsetL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightOffsetLines();
    private void NoDup_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightDeleteDuplicates();
    private void SeqId_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSequentialIds();
    private void Simpl_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSimplifyVertices();
    private void SplitMax_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSplitMaxLength();
    private void MeanXY_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightMeanCoordinates();
    private void RectGridOn_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightRectGrid();
    private void AspRatio_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterAspect();
    private void SortLen_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSortByLength();
    private void NnConn_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightNearestNeighbor();
    private void RndPoly_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightRandomPointsInPolygons();
    private void CentHull_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightCentroidsHull();
    private void VtxFilt_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterVertexCount();
    private void SegLen_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSegmentLengthStats();
    private void ConcBuf_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightConcentricBuffers();
    private void CentExt_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightExtractCentroidExtent();
    private void NoEmpty_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterEmpty();
    private void EdgeLen_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightEdgeLengthLabels();
    private void ShiftAlong_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightTranslateVerticesAlong();
    private void PairDist_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightPairwiseDistances();
    private void StarSp_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightStarSpokes();
    private void ByKind_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterByKind();
    private void UniqVtx_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightUniqueVertices();
    private void RevVtx_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightReverseVertices();
    private void SegMid_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSegmentMidpoints();
    private void BboxDiag_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterBboxDiag();
    private void OnClose_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightCloseRings();
    private void OnBearing_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBearingLabels();
    private void OnChord_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightChordLines();
    private void OnPeri_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMinPerimeter();
    private void OnNth_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightKeepEveryNth();
    private void OnVtxIdx_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightVertexIndexLabels();
    private void OnAabb_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightAxisAlignedBboxes();
    private void OnMaxP_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMaxPerimeter();
    private void OnNoDeg_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightDropDegenerate();
    private void OnCentP_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightCentroidPath();
    private void OnSqBuf_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSquareBuffers();
    private void OnSwapXY_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSwapXY();
    private void OnLyrExt_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightLayerExtent();
    private void OnFeatN_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFeatureCountLabel();
    private void OnCircBuf_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightCircleBuffers();
    private void OnClamp_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightClampCoords();
    private void OnBDiagL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxDiagonals();
    private void OnExKind_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightExcludeByKind();
    private void OnTri_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightTriangleMarkers();
    private void OnTxtHas_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterTextContains();
    private void OnSc0_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightScaleFromOrigin();
    private void OnSegN_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSegmentCountLabels();
    private void OnXMark_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightCrossMarkers();
    private void OnMaxVt_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMaxVertices();
    private void OnShear_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightShearXY();
    private void OnAreaL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightAreaLabels();
    private void OnZigZag_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightZigZag();
    private void OnNonZero_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterNonZeroLength();
    private void OnUnitBox_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightNormalizeUnitBox();
    private void OnPeriL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightPerimeterLabels();
    private void OnArrow_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightArrowHeads();
    private void OnObjC_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterObjectCode();
    private void OnFlipY_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFlipY();
    private void OnBCirc_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBoundingCircles();
    private void OnBisect_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBisectorRays();
    private void OnMaxA_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMaxArea();
    private void OnFlipX_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFlipX();
    private void OnAspect_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightAspectRatioLabels();
    private void OnAngL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightInteriorAngleLabels();
    private void OnMinBb_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMinBboxArea();
    private void OnRot90_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightRotate90Cw();
    private void OnDiagL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightDiagonalLabels();
    private void OnTick_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSegmentTicks();
    private void OnMaxBb_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMaxBboxArea();
    private void OnR90Ccw_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightRotate90Ccw();
    private void OnWidL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightExtentWidthLabels();
    private void OnVDot_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightVertexDots();
    private void OnClosed_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterClosedRings();
    private void OnTo0_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightTranslateToOrigin();
    private void OnHeiL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightExtentHeightLabels();
    private void OnMidArr_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightMidSegmentArrows();
    private void OnOddVt_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterOddVertices();
    private void OnSc0u_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightScaleAboutOrigin();
    private void OnCDist_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightCentroidDistanceLabels();
    private void OnFilC_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilletChords();
    private void OnEvenV_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterEvenVertices();
    private void OnYeqX_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightReflectYeqX();
    private void OnBbA_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxAreaLabels();
    private void OnDual_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightDualOffsets();
    private void OnOpen_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterOpenRings();
    private void OnNDiag_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightNormalizeDiagonal();
    private void OnMeanC_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightLayerMeanCentroid();
    private void OnHash_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightHashMarks();
    private void OnMinSeg_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMinSegments();
    private void OnInv0_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightInvertOrigin();
    private void OnIdxL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFeatureIndexLabels();
    private void OnSESq_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightStartEndSquares();
    private void OnExactV_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterExactVertices();
    private void OnTrD_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightTranslateDelta();
    private void OnBbP_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxPerimeterLabels();
    private void OnSpoke0_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSpokesFromFirst();
    private void OnMaxSeg_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMaxSegments();
    private void OnScOwn_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightScaleOwnCentroid();
    private void OnBrg0_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBearingFromOrigin();
    private void OnSpokeN_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightSpokesToLast();
    private void OnExactS_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterExactSegments();
    private void OnShOwn_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightShearOwnCentroid();
    private void OnD0_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightDistanceFromOrigin();
    private void OnFLC_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFirstLastChord();
    private void OnMaxW_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMaxExtentWidth();
    private void OnRotOwn_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightRotateOwnCentroid();
    private void OnVtxN_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightVertexCountLabels();
    private void OnBbCrn_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxCorners();
    private void OnMaxH_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMaxExtentHeight();
    private void OnMirV_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightMirrorOwnCentroidV();
    private void OnMeanS_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightMeanSegmentLabels();
    private void OnCross_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightCentroidCrosshair();
    private void OnMinW_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMinExtentWidth();
    private void OnMirH_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightMirrorOwnCentroidH();
    private void OnExtA_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightExtentAreaLabels();
    private void OnBbX_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxDiagonalCross();
    private void OnMinH_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMinExtentHeight();
    private void OnInfl_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightInflateOwnCentroid();
    private void OnExtP_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightExtentPerimeterLabels();
    private void OnVtxI_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightVertexIndexMarkers();
    private void OnMaxSL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMaxSegmentLength();
    private void OnDefl_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightDeflateOwnCentroid();
    private void OnCxy_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightCentroidXyLabels();
    private void OnVtx0_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFirstVertexMarkers();
    private void OnMinSL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMinSegmentLength();
    private void OnR180_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightRotate180OwnCentroid();
    private void OnCodeL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightObjectCodeLabels();
    private void OnVtxN2_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightLastVertexMarkers();
    private void OnHasTxt_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterNonEmptyText();
    private void OnScY_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightScaleYOwnCentroid();
    private void OnTxtLen_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightTextLengthLabels();
    private void OnBbEdg_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxEdges();
    private void OnMaxT_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMaxTextLength();
    private void OnScX_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightScaleXOwnCentroid();
    private void OnKindL_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightEntityKindLabels();
    private void OnBbCtr_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxCenter();
    private void OnMinT_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterMinTextLength();
    private void OnR90_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightRotate90CwOwnCentroid();
    private void OnBbDiag_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxDiagonalLabels();
    private void OnBbMid_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxMidEdges();
    private void OnExactT_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterExactTextLength();
    private void OnR90CcwOwn_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightRotate90CcwOwnCentroid();
    private void OnIdShort_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightEntityIdShortLabels();
    private void OnBbWH_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxWhCross();
    private void OnOddT_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterOddTextLength();
    private void OnShY_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightShearYOwnCentroid();
    private void OnKindT_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightKindAndTextLabels();
    private void OnBbMin_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxMinCorner();
    private void OnEvenT_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterEvenTextLength();
    private void OnTrExt_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightTranslateExtentFraction();
    private void OnCodeK_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightObjectCodeOrKindLabels();
    private void OnBbMax_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxMaxCorner();
    private void OnStartsT_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterTextStartsWith();
    private void OnScXY_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightScaleXyOwnCentroid();
    private void OnAttrN_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightAttributeKeyCountLabels();
    private void OnBbDiagM_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxDiagMids();
    private void OnEndsT_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterTextEndsWith();
    private void OnExpMin_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightExpandFromMinCorner();
    private void OnFChar_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFirstCharLabels();
    private void OnBbIns_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightBboxInsetRing();
    private void OnEqT_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightFilterTextEquals();
    private void OnCtrMax_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightContractToMaxCorner();
    private void OnLChar_Click(object? sender, RoutedEventArgs e) => Vm?.RunOvernightLastCharLabels();

    private async void QaPack_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        TopLevel? top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null) return;
        IReadOnlyList<IStorageFolder> folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Folder pakietu DEM QA",
            AllowMultiple = false
        });
        if (folders.Count == 0) return;
        string? path = folders[0].TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        Vm.ExportDemQaPack(path);
    }

    private void ClearResults_Click(object? sender, RoutedEventArgs e) => Vm?.ClearResults();

    private void SaveLayer_Click(object? sender, RoutedEventArgs e) => Vm?.SaveGeoprocessingLayerToDrawing();

    private async void ExportCsv_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await ExportAsync("csv", "CSV", "analizy.csv", Vm.ExportResultsCsv);
    }

    private async void ExportXlsx_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm is null) return;
        await ExportAsync("xlsx", "XLSX", "analizy.xlsx", Vm.ExportResultsXlsx);
    }

    private async Task ExportAsync(string ext, string label, string suggested, Action<string> export)
    {
        if (Vm is null) return;
        if (Vm.Results.Count == 0)
        {
            Vm.StatusMessage = "Brak wyników do eksportu — uruchom analizę.";
            return;
        }

        TopLevel? top = TopLevel.GetTopLevel(this);
        if (top?.StorageProvider is null) return;

        IStorageFile? file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = $"Eksport {label}",
            SuggestedFileName = suggested,
            DefaultExtension = ext,
            FileTypeChoices =
            [
                new FilePickerFileType(label) { Patterns = [$"*.{ext}"] }
            ]
        });

        if (file is null) return;
        string? path = file.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path)) return;
        export(path);
    }
}
