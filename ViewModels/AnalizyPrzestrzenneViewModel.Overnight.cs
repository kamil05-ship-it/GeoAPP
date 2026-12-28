using System;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using GeoAPP.Services.Analysis;
using GeoAPP.Services.Drawing;

namespace GeoAPP.ViewModels;

public partial class AnalizyPrzestrzenneViewModel
{
    private double _overnightHexSizeMeters = 5;
    public double OvernightHexSizeMeters
    {
        get => _overnightHexSizeMeters;
        set => SetProperty(ref _overnightHexSizeMeters, Math.Max(0.1, value));
    }

    private double _affineDx;
    public double AffineDx
    {
        get => _affineDx;
        set => SetProperty(ref _affineDx, value);
    }

    private double _affineDy;
    public double AffineDy
    {
        get => _affineDy;
        set => SetProperty(ref _affineDy, value);
    }

    private double _affineAngleDeg;
    public double AffineAngleDeg
    {
        get => _affineAngleDeg;
        set => SetProperty(ref _affineAngleDeg, value);
    }

    private double _affineScale = 1;
    public double AffineScale
    {
        get => _affineScale;
        set => SetProperty(ref _affineScale, Math.Max(1e-6, value));
    }

    private int _densifyByCountN = 2;
    public int DensifyByCountN
    {
        get => _densifyByCountN;
        set => SetProperty(ref _densifyByCountN, Math.Max(1, value));
    }

    private int _keepNLargest = 3;
    public int KeepNLargest
    {
        get => _keepNLargest;
        set => SetProperty(ref _keepNLargest, Math.Max(1, value));
    }

    private int _smoothIterations = 2;
    public int SmoothIterations
    {
        get => _smoothIterations;
        set => SetProperty(ref _smoothIterations, Math.Max(1, value));
    }

    private double _extendMeters = 2;
    public double ExtendMeters
    {
        get => _extendMeters;
        set => SetProperty(ref _extendMeters, Math.Max(0.01, value));
    }

    private double _rotateCentroidDeg = 45;
    public double RotateCentroidDeg
    {
        get => _rotateCentroidDeg;
        set => SetProperty(ref _rotateCentroidDeg, value);
    }

    private double _scaleCentroid = 1.2;
    public double ScaleCentroid
    {
        get => _scaleCentroid;
        set => SetProperty(ref _scaleCentroid, Math.Max(1e-6, value));
    }

    private double _translateBearingDeg = 45;
    public double TranslateBearingDeg
    {
        get => _translateBearingDeg;
        set => SetProperty(ref _translateBearingDeg, value);
    }

    private double _translateDistanceMeters = 5;
    public double TranslateDistanceMeters
    {
        get => _translateDistanceMeters;
        set => SetProperty(ref _translateDistanceMeters, Math.Max(0, value));
    }

    private double _filterMinAreaM2 = 10;
    public double FilterMinAreaM2
    {
        get => _filterMinAreaM2;
        set => SetProperty(ref _filterMinAreaM2, Math.Max(0, value));
    }

    private double _collinearTolDeg = 5;
    public double CollinearTolDeg
    {
        get => _collinearTolDeg;
        set => SetProperty(ref _collinearTolDeg, Math.Max(0, value));
    }

    private double _fixedBufferWidth = 2;
    public double FixedBufferWidth
    {
        get => _fixedBufferWidth;
        set => SetProperty(ref _fixedBufferWidth, Math.Max(0.01, value));
    }

    private double _duplicateDx = 5;
    public double DuplicateDx
    {
        get => _duplicateDx;
        set => SetProperty(ref _duplicateDx, value);
    }

    private double _duplicateDy = 0;
    public double DuplicateDy
    {
        get => _duplicateDy;
        set => SetProperty(ref _duplicateDy, value);
    }

    private int _randomSubsetN = 5;
    public int RandomSubsetN
    {
        get => _randomSubsetN;
        set => SetProperty(ref _randomSubsetN, Math.Max(1, value));
    }

    private double _spatialJoinDistance = 0;
    public double SpatialJoinDistance
    {
        get => _spatialJoinDistance;
        set => SetProperty(ref _spatialJoinDistance, Math.Max(0, value));
    }

    private double _angleMinDeg = 0;
    public double AngleMinDeg
    {
        get => _angleMinDeg;
        set => SetProperty(ref _angleMinDeg, Math.Max(0, value));
    }

    private double _orientedBboxPad = 0;
    public double OrientedBboxPad
    {
        get => _orientedBboxPad;
        set => SetProperty(ref _orientedBboxPad, Math.Max(0, value));
    }

    private double _snapTolMeters = 0.05;
    public double SnapTolMeters
    {
        get => _snapTolMeters;
        set => SetProperty(ref _snapTolMeters, Math.Max(0, value));
    }

    private double _filterMinLengthM = 1;
    public double FilterMinLengthM
    {
        get => _filterMinLengthM;
        set => SetProperty(ref _filterMinLengthM, Math.Max(0, value));
    }

    private double _pointsAlongStepM = 5;
    public double PointsAlongStepM
    {
        get => _pointsAlongStepM;
        set => SetProperty(ref _pointsAlongStepM, Math.Max(0.01, value));
    }

    private double _offsetLineMeters = 1;
    public double OffsetLineMeters
    {
        get => _offsetLineMeters;
        set => SetProperty(ref _offsetLineMeters, value);
    }

    private double _deleteDupTolMeters = 0.01;
    public double DeleteDupTolMeters
    {
        get => _deleteDupTolMeters;
        set => SetProperty(ref _deleteDupTolMeters, Math.Max(0, value));
    }

    private int _simplifyMaxVertices = 8;
    public int SimplifyMaxVertices
    {
        get => _simplifyMaxVertices;
        set => SetProperty(ref _simplifyMaxVertices, Math.Max(2, value));
    }

    private double _splitMaxLengthM = 10;
    public double SplitMaxLengthM
    {
        get => _splitMaxLengthM;
        set => SetProperty(ref _splitMaxLengthM, Math.Max(0.01, value));
    }

    private double _rectGridCellW = 10;
    public double RectGridCellW
    {
        get => _rectGridCellW;
        set => SetProperty(ref _rectGridCellW, Math.Max(0.01, value));
    }

    private double _rectGridCellH = 10;
    public double RectGridCellH
    {
        get => _rectGridCellH;
        set => SetProperty(ref _rectGridCellH, Math.Max(0.01, value));
    }

    private double _aspectMin = 0.25;
    public double AspectMin
    {
        get => _aspectMin;
        set => SetProperty(ref _aspectMin, Math.Max(0, value));
    }

    private double _aspectMax = 4;
    public double AspectMax
    {
        get => _aspectMax;
        set => SetProperty(ref _aspectMax, Math.Max(0, value));
    }

    private int _randomPointsPerPoly = 3;
    public int RandomPointsPerPoly
    {
        get => _randomPointsPerPoly;
        set => SetProperty(ref _randomPointsPerPoly, Math.Max(1, value));
    }

    private int _filterMinVertices = 3;
    public int FilterMinVertices
    {
        get => _filterMinVertices;
        set => SetProperty(ref _filterMinVertices, Math.Max(0, value));
    }

    private int _filterMaxVertices = 1000;
    public int FilterMaxVertices
    {
        get => _filterMaxVertices;
        set => SetProperty(ref _filterMaxVertices, Math.Max(0, value));
    }

    private int _concentricRings = 3;
    public int ConcentricRings
    {
        get => _concentricRings;
        set => SetProperty(ref _concentricRings, Math.Max(1, value));
    }

    private double _concentricStepM = 2;
    public double ConcentricStepM
    {
        get => _concentricStepM;
        set => SetProperty(ref _concentricStepM, Math.Max(0.01, value));
    }

    private double _vertexAlongShiftM = 1;
    public double VertexAlongShiftM
    {
        get => _vertexAlongShiftM;
        set => SetProperty(ref _vertexAlongShiftM, value);
    }

    private string _overnightKindFilter = "Polygon";
    public string OvernightKindFilter
    {
        get => _overnightKindFilter;
        set => SetProperty(ref _overnightKindFilter, string.IsNullOrWhiteSpace(value) ? "Polygon" : value.Trim());
    }

    private double _bboxDiagMinM = 1;
    public double BboxDiagMinM
    {
        get => _bboxDiagMinM;
        set => SetProperty(ref _bboxDiagMinM, Math.Max(0, value));
    }

    private double _filterMinPerimeterM = 5;
    public double FilterMinPerimeterM
    {
        get => _filterMinPerimeterM;
        set => SetProperty(ref _filterMinPerimeterM, Math.Max(0, value));
    }

    private int _keepEveryNth = 2;
    public int KeepEveryNth
    {
        get => _keepEveryNth;
        set => SetProperty(ref _keepEveryNth, Math.Max(2, value));
    }

    private double _filterMaxPerimeterM = 1e6;
    public double FilterMaxPerimeterM
    {
        get => _filterMaxPerimeterM;
        set => SetProperty(ref _filterMaxPerimeterM, Math.Max(0, value));
    }

    private double _degenerateTolM = 0.01;
    public double DegenerateTolM
    {
        get => _degenerateTolM;
        set => SetProperty(ref _degenerateTolM, Math.Max(1e-9, value));
    }

    private double _squareBufferHalfM = 5;
    public double SquareBufferHalfM
    {
        get => _squareBufferHalfM;
        set => SetProperty(ref _squareBufferHalfM, Math.Max(0.01, value));
    }

    private double _circleBufferRadiusM = 5;
    public double CircleBufferRadiusM
    {
        get => _circleBufferRadiusM;
        set => SetProperty(ref _circleBufferRadiusM, Math.Max(0.01, value));
    }

    private double _clampMinX = -1e6;
    public double ClampMinX
    {
        get => _clampMinX;
        set => SetProperty(ref _clampMinX, value);
    }

    private double _clampMinY = -1e6;
    public double ClampMinY
    {
        get => _clampMinY;
        set => SetProperty(ref _clampMinY, value);
    }

    private double _clampMaxX = 1e6;
    public double ClampMaxX
    {
        get => _clampMaxX;
        set => SetProperty(ref _clampMaxX, value);
    }

    private double _clampMaxY = 1e6;
    public double ClampMaxY
    {
        get => _clampMaxY;
        set => SetProperty(ref _clampMaxY, value);
    }

    private double _triangleMarkerHalfM = 1;
    public double TriangleMarkerHalfM
    {
        get => _triangleMarkerHalfM;
        set => SetProperty(ref _triangleMarkerHalfM, Math.Max(0.01, value));
    }

    private string _overnightTextFilter = "";
    public string OvernightTextFilter
    {
        get => _overnightTextFilter;
        set => SetProperty(ref _overnightTextFilter, value ?? "");
    }

    private double _scaleFromOrigin = 1.1;
    public double ScaleFromOriginFactor
    {
        get => _scaleFromOrigin;
        set => SetProperty(ref _scaleFromOrigin, value);
    }

    private double _crossMarkerHalfM = 1;
    public double CrossMarkerHalfM
    {
        get => _crossMarkerHalfM;
        set => SetProperty(ref _crossMarkerHalfM, Math.Max(0.01, value));
    }

    private double _shearK = 0.25;
    public double ShearK
    {
        get => _shearK;
        set => SetProperty(ref _shearK, value);
    }

    private double _zigZagOffsetM = 0.5;
    public double ZigZagOffsetM
    {
        get => _zigZagOffsetM;
        set => SetProperty(ref _zigZagOffsetM, value);
    }

    private double _nonZeroMinLengthM = 0.01;
    public double NonZeroMinLengthM
    {
        get => _nonZeroMinLengthM;
        set => SetProperty(ref _nonZeroMinLengthM, Math.Max(0, value));
    }

    private double _arrowHeadLenM = 1;
    public double ArrowHeadLenM
    {
        get => _arrowHeadLenM;
        set => SetProperty(ref _arrowHeadLenM, Math.Max(0.01, value));
    }

    private string _overnightObjectCodeFilter = "";
    public string OvernightObjectCodeFilter
    {
        get => _overnightObjectCodeFilter;
        set => SetProperty(ref _overnightObjectCodeFilter, value ?? "");
    }

    private double _bisectorRayLenM = 2;
    public double BisectorRayLenM
    {
        get => _bisectorRayLenM;
        set => SetProperty(ref _bisectorRayLenM, Math.Max(0.01, value));
    }

    private double _filterMaxAreaM2 = 1e6;
    public double FilterMaxAreaM2
    {
        get => _filterMaxAreaM2;
        set => SetProperty(ref _filterMaxAreaM2, Math.Max(0, value));
    }

    private double _filterMinBboxAreaM2 = 1;
    public double FilterMinBboxAreaM2
    {
        get => _filterMinBboxAreaM2;
        set => SetProperty(ref _filterMinBboxAreaM2, Math.Max(0, value));
    }

    private double _tickHalfLenM = 0.5;
    public double TickHalfLenM
    {
        get => _tickHalfLenM;
        set => SetProperty(ref _tickHalfLenM, Math.Max(0.01, value));
    }

    private double _filterMaxBboxAreaM2 = 1e9;
    public double FilterMaxBboxAreaM2
    {
        get => _filterMaxBboxAreaM2;
        set => SetProperty(ref _filterMaxBboxAreaM2, Math.Max(0, value));
    }

    private double _vertexDotHalfM = 0.25;
    public double VertexDotHalfM
    {
        get => _vertexDotHalfM;
        set => SetProperty(ref _vertexDotHalfM, Math.Max(0.01, value));
    }

    private double _closedRingTolM = 0.01;
    public double ClosedRingTolM
    {
        get => _closedRingTolM;
        set => SetProperty(ref _closedRingTolM, Math.Max(1e-9, value));
    }

    private double _midArrowLenM = 1;
    public double MidArrowLenM
    {
        get => _midArrowLenM;
        set => SetProperty(ref _midArrowLenM, Math.Max(0.01, value));
    }

    private double _scaleAboutOriginK = 1.1;
    public double ScaleAboutOriginK
    {
        get => _scaleAboutOriginK;
        set => SetProperty(ref _scaleAboutOriginK, value);
    }

    private double _filletChordCutM = 0.5;
    public double FilletChordCutM
    {
        get => _filletChordCutM;
        set => SetProperty(ref _filletChordCutM, Math.Max(0.01, value));
    }

    private double _dualOffsetM = 1;
    public double DualOffsetM
    {
        get => _dualOffsetM;
        set => SetProperty(ref _dualOffsetM, Math.Max(0.01, value));
    }

    private double _openRingTolM = 0.01;
    public double OpenRingTolM
    {
        get => _openRingTolM;
        set => SetProperty(ref _openRingTolM, Math.Max(1e-9, value));
    }

    private double _hashSpacingM = 5;
    public double HashSpacingM
    {
        get => _hashSpacingM;
        set => SetProperty(ref _hashSpacingM, Math.Max(0.05, value));
    }

    private double _hashHalfLenM = 0.4;
    public double HashHalfLenM
    {
        get => _hashHalfLenM;
        set => SetProperty(ref _hashHalfLenM, Math.Max(0.01, value));
    }

    private int _filterMinSegments = 2;
    public int FilterMinSegments
    {
        get => _filterMinSegments;
        set => SetProperty(ref _filterMinSegments, Math.Max(1, value));
    }

    private double _startEndHalfM = 0.3;
    public double StartEndHalfM
    {
        get => _startEndHalfM;
        set => SetProperty(ref _startEndHalfM, Math.Max(0.01, value));
    }

    private int _exactVertexCount = 4;
    public int ExactVertexCount
    {
        get => _exactVertexCount;
        set => SetProperty(ref _exactVertexCount, Math.Max(0, value));
    }

    private int _filterMaxSegments = 100;
    public int FilterMaxSegments
    {
        get => _filterMaxSegments;
        set => SetProperty(ref _filterMaxSegments, Math.Max(0, value));
    }

    private double _scaleOwnCentroidK = 1.1;
    public double ScaleOwnCentroidK
    {
        get => _scaleOwnCentroidK;
        set => SetProperty(ref _scaleOwnCentroidK, value);
    }

    private int _exactSegmentCount = 3;
    public int ExactSegmentCount
    {
        get => _exactSegmentCount;
        set => SetProperty(ref _exactSegmentCount, Math.Max(0, value));
    }

    private double _shearOwnCentroidK = 0.2;
    public double ShearOwnCentroidK
    {
        get => _shearOwnCentroidK;
        set => SetProperty(ref _shearOwnCentroidK, value);
    }

    private double _filterMaxExtentWidth = 100;
    public double FilterMaxExtentWidth
    {
        get => _filterMaxExtentWidth;
        set => SetProperty(ref _filterMaxExtentWidth, Math.Max(0, value));
    }

    private double _rotateOwnCentroidDeg = 15;
    public double RotateOwnCentroidDeg
    {
        get => _rotateOwnCentroidDeg;
        set => SetProperty(ref _rotateOwnCentroidDeg, value);
    }

    private double _filterMaxExtentHeight = 100;
    public double FilterMaxExtentHeight
    {
        get => _filterMaxExtentHeight;
        set => SetProperty(ref _filterMaxExtentHeight, Math.Max(0, value));
    }

    private double _crosshairHalfM = 1.0;
    public double CrosshairHalfM
    {
        get => _crosshairHalfM;
        set => SetProperty(ref _crosshairHalfM, Math.Max(0.01, value));
    }

    private double _filterMinExtentWidth = 1.0;
    public double FilterMinExtentWidth
    {
        get => _filterMinExtentWidth;
        set => SetProperty(ref _filterMinExtentWidth, Math.Max(0, value));
    }

    private double _filterMinExtentHeight = 1.0;
    public double FilterMinExtentHeight
    {
        get => _filterMinExtentHeight;
        set => SetProperty(ref _filterMinExtentHeight, Math.Max(0, value));
    }

    private double _inflateOwnCentroidM = 0.5;
    public double InflateOwnCentroidM
    {
        get => _inflateOwnCentroidM;
        set => SetProperty(ref _inflateOwnCentroidM, value);
    }

    private double _filterMaxSegmentLength = 100;
    public double FilterMaxSegmentLength
    {
        get => _filterMaxSegmentLength;
        set => SetProperty(ref _filterMaxSegmentLength, Math.Max(0, value));
    }

    private double _deflateOwnCentroidM = 0.5;
    public double DeflateOwnCentroidM
    {
        get => _deflateOwnCentroidM;
        set => SetProperty(ref _deflateOwnCentroidM, Math.Max(0, value));
    }

    private double _filterMinSegmentLength = 1.0;
    public double FilterMinSegmentLength
    {
        get => _filterMinSegmentLength;
        set => SetProperty(ref _filterMinSegmentLength, Math.Max(0, value));
    }

    private double _scaleYOwnCentroidK = 1.1;
    public double ScaleYOwnCentroidK
    {
        get => _scaleYOwnCentroidK;
        set => SetProperty(ref _scaleYOwnCentroidK, value);
    }

    private int _filterMaxTextLength = 100;
    public int FilterMaxTextLength
    {
        get => _filterMaxTextLength;
        set => SetProperty(ref _filterMaxTextLength, Math.Max(0, value));
    }

    private double _scaleXOwnCentroidK = 1.1;
    public double ScaleXOwnCentroidK
    {
        get => _scaleXOwnCentroidK;
        set => SetProperty(ref _scaleXOwnCentroidK, value);
    }

    private int _filterMinTextLength = 1;
    public int FilterMinTextLength
    {
        get => _filterMinTextLength;
        set => SetProperty(ref _filterMinTextLength, Math.Max(0, value));
    }

    private int _filterExactTextLength = 1;
    public int FilterExactTextLength
    {
        get => _filterExactTextLength;
        set => SetProperty(ref _filterExactTextLength, Math.Max(0, value));
    }

    private double _shearYOwnCentroidK = 0.2;
    public double ShearYOwnCentroidK
    {
        get => _shearYOwnCentroidK;
        set => SetProperty(ref _shearYOwnCentroidK, value);
    }

    private double _translateExtentFraction = 0.1;
    public double TranslateExtentFraction
    {
        get => _translateExtentFraction;
        set => SetProperty(ref _translateExtentFraction, value);
    }

    private string _filterTextStartsWith = "L";
    public string FilterTextStartsWith
    {
        get => _filterTextStartsWith;
        set => SetProperty(ref _filterTextStartsWith, value ?? "");
    }

    private double _scaleXyOwnCentroidKx = 1.1;
    public double ScaleXyOwnCentroidKx
    {
        get => _scaleXyOwnCentroidKx;
        set => SetProperty(ref _scaleXyOwnCentroidKx, value);
    }

    private double _scaleXyOwnCentroidKy = 0.9;
    public double ScaleXyOwnCentroidKy
    {
        get => _scaleXyOwnCentroidKy;
        set => SetProperty(ref _scaleXyOwnCentroidKy, value);
    }

    private string _filterTextEndsWith = "1";
    public string FilterTextEndsWith
    {
        get => _filterTextEndsWith;
        set => SetProperty(ref _filterTextEndsWith, value ?? "");
    }

    private double _expandFromMinCornerK = 1.2;
    public double ExpandFromMinCornerK
    {
        get => _expandFromMinCornerK;
        set => SetProperty(ref _expandFromMinCornerK, value);
    }

    private double _bboxInsetMeters = 1.0;
    public double BboxInsetMeters
    {
        get => _bboxInsetMeters;
        set => SetProperty(ref _bboxInsetMeters, Math.Max(0, value));
    }

    private string _filterTextEquals = "P";
    public string FilterTextEquals
    {
        get => _filterTextEquals;
        set => SetProperty(ref _filterTextEquals, value ?? "");
    }

    private double _contractToMaxCornerK = 0.8;
    public double ContractToMaxCornerK
    {
        get => _contractToMaxCornerK;
        set => SetProperty(ref _contractToMaxCornerK, value);
    }

    public void RunHexGrid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (zasięg) do siatki hex."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Siatka hex", GeoprocessingOp.Union);
            result.Name = "Siatka hex";
            var r = OvernightAnalysisService.CreateHexGridFromLayer(
                Document, InputLayer.Id, OvernightHexSizeMeters, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Siatka hex: {ex.Message}"; }
    }

    public void RunTri()
    {
        try
        {
            HeightGrid? dem = _lastDem;
            if (dem is null)
            {
                if (ProjectPoints.Count < 3)
                {
                    StatusMessage = "TRI: zbuduj DEM lub wczytaj punkty z H.";
                    return;
                }

                dem = DemHeightService.BuildIdwGrid(ProjectPoints.ToList(), cellSizeMeters: 2);
            }

            var r = OvernightAnalysisService.ComputeTri(dem);
            _lastDem = r.Tri;
            Results.Clear();
            ClearHighlights();
            foreach (AnalysisResultRow row in r.Rows)
            {
                row.IsHighlighted = true;
                Results.Add(row);
            }

            SummaryText = r.Summary;
            StatusMessage = r.Summary;
            SelectedResult = Results.FirstOrDefault();
            RequestMapInvalidate();
        }
        catch (Exception ex) { StatusMessage = $"TRI: {ex.Message}"; }
    }

    public void RunHubLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do linii hub."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Hub", GeoprocessingOp.Buffer);
            result.Name = "Hub";
            var r = OvernightAnalysisService.HubLines(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Hub: {ex.Message}"; }
    }

    public void RunSplitWithLines()
    {
        try
        {
            if (InputLayer is null || OverlayLayer is null)
            {
                StatusMessage = "Wejście = obiekty, overlay = linie-ostrza.";
                return;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Podział liniami", GeoprocessingOp.Clip);
            result.Name = "Podział liniami";
            var r = OvernightAnalysisService.SplitWithLines(
                Document, InputLayer.Id, OverlayLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Podział liniami: {ex.Message}"; }
    }

    public void RunAffine()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do affine."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Affine", GeoprocessingOp.Union);
            result.Name = "Affine";
            var r = OvernightAnalysisService.AffineTransform(
                Document, InputLayer.Id, result.Id,
                AffineDx, AffineDy, AffineAngleDeg, AffineScale,
                projectPoints: ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Affine: {ex.Message}"; }
    }

    public void RunConvexHull()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do otoczki wypukłej."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Otoczka wypukła", GeoprocessingOp.Union);
            result.Name = "Otoczka wypukła";
            var r = OvernightAnalysisService.ConvexHull(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Otoczka: {ex.Message}"; }
    }

    public void RunMinCircle()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do min. okręgu."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Min. okrąg", GeoprocessingOp.Buffer);
            result.Name = "Min. okrąg";
            var r = OvernightAnalysisService.MinimumEnclosingCircle(
                Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Min. okrąg: {ex.Message}"; }
    }

    public void RunPolygonToLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę poligonów."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Poligon→linie", GeoprocessingOp.Buffer);
            result.Name = "Poligon→linie";
            var r = OvernightAnalysisService.PolygonToLines(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Poligon→linie: {ex.Message}"; }
    }

    public void RunLinesToPolygons()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii (zamkniętych)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Linie→poligony", GeoprocessingOp.Union);
            result.Name = "Linie→poligony";
            var r = OvernightAnalysisService.LinesToPolygons(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Linie→poligony: {ex.Message}"; }
    }

    public void RunLineIntersections()
    {
        try
        {
            if (InputLayer is null || OverlayLayer is null)
            {
                StatusMessage = "Wybierz dwie warstwy linii (wejście + overlay).";
                return;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Skrzyżowania", GeoprocessingOp.Buffer);
            result.Name = "Skrzyżowania";
            var r = OvernightAnalysisService.LineIntersections(
                Document, InputLayer.Id, OverlayLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Skrzyżowania: {ex.Message}"; }
    }

    public void RunBoundary()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do granicy."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Granica", GeoprocessingOp.Buffer);
            result.Name = "Granica";
            var r = OvernightAnalysisService.Boundary(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Granica: {ex.Message}"; }
    }

    public void RunReverseLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii do odwrócenia."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Odwróć linie", GeoprocessingOp.Buffer);
            result.Name = "Odwróć linie";
            var r = OvernightAnalysisService.ReverseLines(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Odwróć linie: {ex.Message}"; }
    }

    public void RunDensifyByCount()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do densify by count."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Densify N", GeoprocessingOp.Buffer);
            result.Name = "Densify by count";
            var r = OvernightAnalysisService.DensifyByCount(Document, InputLayer.Id, DensifyByCountN, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Densify by count: {ex.Message}"; }
    }

    public void RunRectangularize()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do rectangularize."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Rectangularize", GeoprocessingOp.Union);
            result.Name = "Rectangularize";
            var r = OvernightAnalysisService.Rectangularize(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Rectangularize: {ex.Message}"; }
    }

    public void RunDeleteHoles()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę poligonów (delete holes)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Bez dziur", GeoprocessingOp.Union);
            result.Name = "Delete holes";
            var r = OvernightAnalysisService.DeleteHoles(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Delete holes: {ex.Message}"; }
    }

    public void RunKeepNLargest()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę poligonów (keep N largest)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "N largest", GeoprocessingOp.Union);
            result.Name = $"Keep {KeepNLargest} largest";
            var r = OvernightAnalysisService.KeepNLargest(
                Document, InputLayer.Id, KeepNLargest, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Keep N largest: {ex.Message}"; }
    }

    public void RunSampleRasterBatch()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do sample raster."; return; }
            HeightGrid? dem = _lastDem;
            if (dem is null)
            {
                if (ProjectPoints.Count < 3)
                {
                    StatusMessage = "Sample raster: zbuduj DEM lub wczytaj punkty z H.";
                    return;
                }

                dem = DemHeightService.BuildIdwGrid(ProjectPoints.ToList(), cellSizeMeters: 2);
                _lastDem = dem;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Raster sample", GeoprocessingOp.Buffer);
            result.Name = "Sample raster batch";
            var r = OvernightAnalysisService.SampleRasterBatch(
                Document, InputLayer.Id, dem, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Sample raster batch: {ex.Message}"; }
    }

    public void RunOrthogonalize()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do orthogonalize."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Orthogonalize", GeoprocessingOp.Union);
            result.Name = "Orthogonalize";
            var r = OvernightAnalysisService.Orthogonalize(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Orthogonalize: {ex.Message}"; }
    }

    public void RunSmoothChaikin()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do wygładzenia."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Smooth", GeoprocessingOp.Buffer);
            result.Name = "Smooth Chaikin";
            var r = OvernightAnalysisService.SmoothChaikin(Document, InputLayer.Id, SmoothIterations, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Smooth Chaikin: {ex.Message}"; }
    }

    public void RunExtendLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii do wydłużenia."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Extend", GeoprocessingOp.Buffer);
            result.Name = "Extend lines";
            var r = OvernightAnalysisService.ExtendLines(Document, InputLayer.Id, ExtendMeters, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Extend lines: {ex.Message}"; }
    }

    public void RunPointsToPath()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę punktów / wierzchołków."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Path", GeoprocessingOp.Buffer);
            result.Name = "Points to path";
            var r = OvernightAnalysisService.PointsToPath(Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Points to path: {ex.Message}"; }
    }

    public void RunDrapeOnDem()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do drape na DEM."; return; }
            HeightGrid? dem = _lastDem;
            if (dem is null)
            {
                if (ProjectPoints.Count < 3)
                {
                    StatusMessage = "Drape: zbuduj DEM lub wczytaj punkty z H.";
                    return;
                }

                dem = DemHeightService.BuildIdwGrid(ProjectPoints.ToList(), cellSizeMeters: 2);
                _lastDem = dem;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Drape", GeoprocessingOp.Buffer);
            result.Name = "Drape on DEM";
            var r = OvernightAnalysisService.DrapeOnDem(
                Document, InputLayer.Id, dem, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Drape on DEM: {ex.Message}"; }
    }

    public void RunShortenLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii do skrócenia."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Shorten", GeoprocessingOp.Buffer);
            result.Name = "Shorten lines";
            var r = OvernightAnalysisService.ShortenLines(Document, InputLayer.Id, ExtendMeters, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Shorten lines: {ex.Message}"; }
    }

    public void RunRotateAroundCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do obrotu wokół centroidu."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "RotateC", GeoprocessingOp.Union);
            result.Name = "Rotate around centroid";
            var r = OvernightAnalysisService.RotateAroundCentroid(
                Document, InputLayer.Id, RotateCentroidDeg, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Rotate around centroid: {ex.Message}"; }
    }

    public void RunMergeAdjacentLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii do scalenia."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MergeLines", GeoprocessingOp.Buffer);
            result.Name = "Merge adjacent lines";
            var r = OvernightAnalysisService.MergeAdjacentLines(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Merge adjacent lines: {ex.Message}"; }
    }

    public void RunScaleAroundCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do skalowania."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ScaleC", GeoprocessingOp.Union);
            result.Name = "Scale around centroid";
            var r = OvernightAnalysisService.ScaleAroundCentroid(Document, InputLayer.Id, ScaleCentroid, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Scale around centroid: {ex.Message}"; }
    }

    public void RunTranslateByBearing()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do translacji."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Translate", GeoprocessingOp.Buffer);
            result.Name = "Translate by bearing";
            var r = OvernightAnalysisService.TranslateByBearing(
                Document, InputLayer.Id, TranslateDistanceMeters, TranslateBearingDeg, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Translate by bearing: {ex.Message}"; }
    }

    public void RunFilterByMinArea()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę poligonów (filtr powierzchni)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MinArea", GeoprocessingOp.Union);
            result.Name = "Filter by min area";
            var r = OvernightAnalysisService.FilterByMinArea(
                Document, InputLayer.Id, FilterMinAreaM2, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter by min area: {ex.Message}"; }
    }

    public void RunSegmentAngles()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii/poligonów (kąty odcinków)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SegAngles", GeoprocessingOp.Buffer);
            result.Name = "Segment angles";
            var r = OvernightAnalysisService.SegmentAngles(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Segment angles: {ex.Message}"; }
    }

    public void RunMirrorHorizontal()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do odbicia H."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MirrorH", GeoprocessingOp.Union);
            result.Name = "Mirror horizontal";
            var r = OvernightAnalysisService.MirrorHorizontal(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Mirror H: {ex.Message}"; }
    }

    public void RunMirrorVertical()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do odbicia V."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MirrorV", GeoprocessingOp.Union);
            result.Name = "Mirror vertical";
            var r = OvernightAnalysisService.MirrorVertical(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Mirror V: {ex.Message}"; }
    }

    public void RunRemoveCollinear()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do usunięcia współliniowych."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "NoCollinear", GeoprocessingOp.Buffer);
            result.Name = "Remove collinear";
            var r = OvernightAnalysisService.RemoveCollinearVertices(
                Document, InputLayer.Id, CollinearTolDeg, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Remove collinear: {ex.Message}"; }
    }

    public void RunOverlapCentroids()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę poligonów (nakładania)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Overlaps", GeoprocessingOp.Buffer);
            result.Name = "Overlap centroids";
            var r = OvernightAnalysisService.OverlapCentroids(
                Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Overlap centroids: {ex.Message}"; }
    }

    public void RunClipToExtent()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do clip."; return; }
            var verts = Document.Entities.Where(e => e.LayerId == InputLayer.Id).SelectMany(e => e.Vertices).ToList();
            if (!DrawingGeometry.TryGetExtent(verts, out double minX, out double minY, out double maxX, out double maxY))
            {
                StatusMessage = "Clip: brak zasięgu warstwy.";
                return;
            }

            // clip to central 80% of extent
            double mx = (minX + maxX) * 0.5, my = (minY + maxY) * 0.5;
            double hx = (maxX - minX) * 0.4, hy = (maxY - minY) * 0.4;
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ClipExt", GeoprocessingOp.Clip);
            result.Name = "Clip to extent";
            var r = OvernightAnalysisService.ClipToExtent(
                Document, InputLayer.Id, mx - hx, my - hy, mx + hx, my + hy, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Clip to extent: {ex.Message}"; }
    }

    public void RunAddGeometryAttributes()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do atrybutów geometrii."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "GeomAttrs", GeoprocessingOp.Buffer);
            result.Name = "Geometry attributes";
            var r = OvernightAnalysisService.AddGeometryAttributes(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Geometry attributes: {ex.Message}"; }
    }

    public void RunSortByArea()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę poligonów (sort by area)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SortArea", GeoprocessingOp.Union);
            result.Name = "Sort by area";
            var r = OvernightAnalysisService.SortByArea(
                Document, InputLayer.Id, result.Id, ProjectPoints.ToList());
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Sort by area: {ex.Message}"; }
    }

    public void RunFixedWidthBuffer()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii do bufora."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "FixBuf", GeoprocessingOp.Buffer);
            result.Name = "Fixed width buffer";
            var r = OvernightAnalysisService.FixedWidthBuffer(
                Document, InputLayer.Id, FixedBufferWidth, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Fixed width buffer: {ex.Message}"; }
    }

    public void RunExtractMidpoints()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do midpointów."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Midpoints", GeoprocessingOp.Buffer);
            result.Name = "Midpoints";
            var r = OvernightAnalysisService.ExtractMidpoints(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Midpoints: {ex.Message}"; }
    }

    public void RunExtractEndpoints()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii (endpointy)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Endpoints", GeoprocessingOp.Buffer);
            result.Name = "Endpoints";
            var r = OvernightAnalysisService.ExtractEndpoints(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Endpoints: {ex.Message}"; }
    }

    public void RunDuplicateWithOffset()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do duplikacji."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "DupOffset", GeoprocessingOp.Union);
            result.Name = "Duplicate offset";
            var r = OvernightAnalysisService.DuplicateWithOffset(
                Document, InputLayer.Id, DuplicateDx, DuplicateDy, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Duplicate offset: {ex.Message}"; }
    }

    public void RunCountVertices()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (count vertices)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "VtxCount", GeoprocessingOp.Buffer);
            result.Name = "Count vertices";
            var r = OvernightAnalysisService.CountVertices(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Count vertices: {ex.Message}"; }
    }

    public void RunRandomSubset()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do subsetu."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Random", GeoprocessingOp.Buffer);
            result.Name = "Random subset";
            var r = OvernightAnalysisService.RandomSubset(Document, InputLayer.Id, RandomSubsetN, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Random subset: {ex.Message}"; }
    }

    public void RunSpatialJoinCount()
    {
        try
        {
            if (InputLayer is null || OverlayLayer is null)
            {
                StatusMessage = "Wybierz poligony (wejście) + punkty (overlay).";
                return;
            }

            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "JoinCount", GeoprocessingOp.Union);
            result.Name = "Spatial join count";
            var r = OvernightAnalysisService.SpatialJoinCount(
                Document, InputLayer.Id, OverlayLayer.Id, SpatialJoinDistance, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Spatial join count: {ex.Message}"; }
    }

    public void RunLineBearingStats()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę linii (bearing stats)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BearStats", GeoprocessingOp.Buffer);
            result.Name = "Bearing stats";
            var r = OvernightAnalysisService.LineBearingStats(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Bearing stats: {ex.Message}"; }
    }

    public void RunCloseRings()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę do zamknięcia pierścieni."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "CloseRings", GeoprocessingOp.Union);
            result.Name = "Close rings";
            var r = OvernightAnalysisService.CloseRings(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Close rings: {ex.Message}"; }
    }

    public void RunPolygonsToCentroids()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz poligony (centroids)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Centroids", GeoprocessingOp.Buffer);
            result.Name = "Polygons→centroids";
            var r = OvernightAnalysisService.PolygonsToCentroids(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Polygons→centroids: {ex.Message}"; }
    }

    public void RunAngleBetweenLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz linie (kąty)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "LineAngles", GeoprocessingOp.Buffer);
            result.Name = "Angle between lines";
            var r = OvernightAnalysisService.AngleBetweenLines(Document, InputLayer.Id, result.Id, AngleMinDeg);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Angle between lines: {ex.Message}"; }
    }

    public void RunOrientedBoundingBoxes()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (oriented BBOX)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "OBB", GeoprocessingOp.Union);
            result.Name = "Oriented BBOX";
            var r = OvernightAnalysisService.OrientedBoundingBoxes(Document, InputLayer.Id, result.Id, OrientedBboxPad);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Oriented BBOX: {ex.Message}"; }
    }

    public void RunPolylineToBbox()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz linie (polyline→BBOX)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "PolyBbox", GeoprocessingOp.Union);
            result.Name = "Polyline→BBOX";
            var r = OvernightAnalysisService.PolylineToBbox(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Polyline→BBOX: {ex.Message}"; }
    }

    public void RunExplodeToSegments()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (explode→segments)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ExplodeSeg", GeoprocessingOp.Buffer);
            result.Name = "Explode→segments";
            var r = OvernightAnalysisService.ExplodeToSegments(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Explode→segments: {ex.Message}"; }
    }

    public void RunSnapVertices()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (snap vertices)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SnapVtx", GeoprocessingOp.Union);
            result.Name = "Snap vertices";
            var r = OvernightAnalysisService.SnapVertices(Document, InputLayer.Id, result.Id, SnapTolMeters);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Snap vertices: {ex.Message}"; }
    }

    public void RunFilterByMinLength()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz linie (filter by length)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MinLen", GeoprocessingOp.Buffer);
            result.Name = "Filter min length";
            var r = OvernightAnalysisService.FilterByMinLength(Document, InputLayer.Id, result.Id, FilterMinLengthM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter min length: {ex.Message}"; }
    }

    public void RunPointsAlongLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz linie (points along)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "PtsAlong", GeoprocessingOp.Buffer);
            result.Name = "Points along lines";
            var r = OvernightAnalysisService.PointsAlongLines(Document, InputLayer.Id, result.Id, PointsAlongStepM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Points along lines: {ex.Message}"; }
    }

    public void RunOvernightOffsetLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz linie (offset)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "OffsetL", GeoprocessingOp.Buffer);
            result.Name = "Offset lines";
            var r = OvernightAnalysisService.OffsetLines(Document, InputLayer.Id, result.Id, OffsetLineMeters);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Offset lines: {ex.Message}"; }
    }

    public void RunOvernightDeleteDuplicates()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (delete duplicates)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "NoDup", GeoprocessingOp.Union);
            result.Name = "Delete duplicates";
            var r = OvernightAnalysisService.DeleteDuplicateGeometries(Document, InputLayer.Id, result.Id, DeleteDupTolMeters);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Delete duplicates: {ex.Message}"; }
    }

    public void RunOvernightSequentialIds()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (seq IDs)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SeqId", GeoprocessingOp.Buffer);
            result.Name = "Sequential IDs";
            var r = OvernightAnalysisService.AddSequentialIds(Document, InputLayer.Id, result.Id, 1);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Sequential IDs: {ex.Message}"; }
    }

    public void RunOvernightSimplifyVertices()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (simplify)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Simpl", GeoprocessingOp.Union);
            result.Name = "Simplify vertices";
            var r = OvernightAnalysisService.SimplifyByVertexBudget(Document, InputLayer.Id, result.Id, SimplifyMaxVertices);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Simplify: {ex.Message}"; }
    }

    public void RunOvernightSplitMaxLength()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz linie (split max length)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SplitMax", GeoprocessingOp.Buffer);
            result.Name = "Split max length";
            var r = OvernightAnalysisService.SplitLinesByMaxLength(Document, InputLayer.Id, result.Id, SplitMaxLengthM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Split max length: {ex.Message}"; }
    }

    public void RunOvernightMeanCoordinates()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (mean XY)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MeanXY", GeoprocessingOp.Buffer);
            result.Name = "Mean coordinates";
            var r = OvernightAnalysisService.MeanCoordinates(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Mean coordinates: {ex.Message}"; }
    }

    public void RunOvernightRectGrid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (zasięg siatki)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "RectGrid", GeoprocessingOp.Union);
            result.Name = "Rect grid";
            var r = OvernightAnalysisService.RectGridFromExtent(
                Document, InputLayer.Id, result.Id, RectGridCellW, RectGridCellH);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Rect grid: {ex.Message}"; }
    }

    public void RunOvernightFilterAspect()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz poligony (aspect filter)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Aspect", GeoprocessingOp.Buffer);
            result.Name = "Filter aspect";
            var r = OvernightAnalysisService.FilterByAspectRatio(
                Document, InputLayer.Id, result.Id, AspectMin, AspectMax);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter aspect: {ex.Message}"; }
    }

    public void RunOvernightSortByLength()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz linie (sort by length)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SortLen", GeoprocessingOp.Buffer);
            result.Name = "Sort by length";
            var r = OvernightAnalysisService.SortByLength(Document, InputLayer.Id, result.Id, descending: true);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Sort by length: {ex.Message}"; }
    }

    public void RunOvernightNearestNeighbor()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (nearest neighbor)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "NN", GeoprocessingOp.Buffer);
            result.Name = "Nearest neighbor";
            var r = OvernightAnalysisService.NearestNeighborConnect(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Nearest neighbor: {ex.Message}"; }
    }

    public void RunOvernightRandomPointsInPolygons()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz poligony (random points)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "RndPoly", GeoprocessingOp.Buffer);
            result.Name = "Random in polygons";
            var r = OvernightAnalysisService.RandomPointsInPolygons(
                Document, InputLayer.Id, result.Id, RandomPointsPerPoly);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Random in polygons: {ex.Message}"; }
    }

    public void RunOvernightCentroidsHull()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (centroids hull)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "CentHull", GeoprocessingOp.Union);
            result.Name = "Centroids hull";
            var r = OvernightAnalysisService.CentroidsConvexHull(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Centroids hull: {ex.Message}"; }
    }

    public void RunOvernightFilterVertexCount()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (filter vtx)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "VtxFilter", GeoprocessingOp.Buffer);
            result.Name = "Filter vertex count";
            var r = OvernightAnalysisService.FilterByVertexCount(
                Document, InputLayer.Id, result.Id, FilterMinVertices, FilterMaxVertices);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter vertex count: {ex.Message}"; }
    }

    public void RunOvernightSegmentLengthStats()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (seg length stats)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SegLen", GeoprocessingOp.Buffer);
            result.Name = "Segment length stats";
            var r = OvernightAnalysisService.SegmentLengthStats(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Segment length stats: {ex.Message}"; }
    }

    public void RunOvernightConcentricBuffers()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (concentric buffers)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ConcBuf", GeoprocessingOp.Union);
            result.Name = "Concentric buffers";
            var r = OvernightAnalysisService.ConcentricBuffers(
                Document, InputLayer.Id, result.Id, ConcentricRings, ConcentricStepM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Concentric buffers: {ex.Message}"; }
    }

    public void RunOvernightExtractCentroidExtent()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (extract by extent)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "CentExt", GeoprocessingOp.Clip);
            result.Name = "Extract by centroid extent";
            // default window around first entity centroid ±50 m, else 0..100
            double minX = 0, minY = 0, maxX = 100, maxY = 100;
            var first = Document.Entities.FirstOrDefault(e => e.LayerId == InputLayer.Id && e.Vertices.Count > 0);
            if (first is not null)
            {
                double cx = first.Vertices.Average(v => v.X);
                double cy = first.Vertices.Average(v => v.Y);
                minX = cx - 50; maxX = cx + 50; minY = cy - 50; maxY = cy + 50;
            }

            var r = OvernightAnalysisService.ExtractByCentroidExtent(
                Document, InputLayer.Id, result.Id, minX, minY, maxX, maxY);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Extract by centroid extent: {ex.Message}"; }
    }

    public void RunOvernightFilterEmpty()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (filter empty)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "NoEmpty", GeoprocessingOp.Buffer);
            result.Name = "Filter empty";
            var r = OvernightAnalysisService.FilterEmptyGeometries(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter empty: {ex.Message}"; }
    }

    public void RunOvernightEdgeLengthLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (edge lengths)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "EdgeLen", GeoprocessingOp.Buffer);
            result.Name = "Edge length labels";
            var r = OvernightAnalysisService.EdgeLengthLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Edge length labels: {ex.Message}"; }
    }

    public void RunOvernightTranslateVerticesAlong()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (shift along)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ShiftAlong", GeoprocessingOp.Union);
            result.Name = "Translate vertices along";
            var r = OvernightAnalysisService.TranslateVerticesAlong(
                Document, InputLayer.Id, result.Id, VertexAlongShiftM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Translate vertices along: {ex.Message}"; }
    }

    public void RunOvernightPairwiseDistances()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (pairwise distances)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "PairDist", GeoprocessingOp.Buffer);
            result.Name = "Pairwise distances";
            var r = OvernightAnalysisService.PairwiseDistanceMatrix(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Pairwise distances: {ex.Message}"; }
    }

    public void RunOvernightStarSpokes()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (star spokes)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "StarSpokes", GeoprocessingOp.Buffer);
            result.Name = "Star spokes";
            var r = OvernightAnalysisService.CreateStarSpokes(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Star spokes: {ex.Message}"; }
    }

    public void RunOvernightFilterByKind()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (filter by kind)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ByKind", GeoprocessingOp.Buffer);
            result.Name = $"Filter kind={OvernightKindFilter}";
            var r = OvernightAnalysisService.FilterByEntityKind(
                Document, InputLayer.Id, result.Id, OvernightKindFilter);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter by kind: {ex.Message}"; }
    }

    public void RunOvernightUniqueVertices()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (unique vertices)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "UniqVtx", GeoprocessingOp.Buffer);
            result.Name = "Unique vertices";
            var r = OvernightAnalysisService.ExtractUniqueVertices(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Unique vertices: {ex.Message}"; }
    }

    public void RunOvernightReverseVertices()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (reverse vertices)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "RevVtx", GeoprocessingOp.Union);
            result.Name = "Reverse vertices";
            var r = OvernightAnalysisService.ReverseVertexOrder(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Reverse vertices: {ex.Message}"; }
    }

    public void RunOvernightSegmentMidpoints()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (segment midpoints)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SegMid", GeoprocessingOp.Buffer);
            result.Name = "Segment midpoints";
            var r = OvernightAnalysisService.SegmentMidpoints(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Segment midpoints: {ex.Message}"; }
    }

    public void RunOvernightFilterBboxDiag()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox diagonal)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BboxDiag", GeoprocessingOp.Buffer);
            result.Name = $"Bbox diag≥{BboxDiagMinM:F1} m";
            var r = OvernightAnalysisService.FilterByBboxDiagonal(
                Document, InputLayer.Id, result.Id, BboxDiagMinM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter bbox diagonal: {ex.Message}"; }
    }

    public void RunOvernightCloseRings()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (close rings)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "CloseRing", GeoprocessingOp.Union);
            result.Name = "Close rings";
            var r = OvernightAnalysisService.CloseOpenRings(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Close rings: {ex.Message}"; }
    }

    public void RunOvernightBearingLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bearing labels)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Bearing", GeoprocessingOp.Buffer);
            result.Name = "Bearing labels";
            var r = OvernightAnalysisService.BearingLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Bearing labels: {ex.Message}"; }
    }

    public void RunOvernightChordLines()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (chord lines)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Chords", GeoprocessingOp.Buffer);
            result.Name = "Chord lines";
            var r = OvernightAnalysisService.ChordLines(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Chord lines: {ex.Message}"; }
    }

    public void RunOvernightFilterMinPerimeter()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (min perimeter)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MinPeri", GeoprocessingOp.Buffer);
            result.Name = $"Peri≥{FilterMinPerimeterM:F1} m";
            var r = OvernightAnalysisService.FilterByMinPerimeter(
                Document, InputLayer.Id, result.Id, FilterMinPerimeterM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter min perimeter: {ex.Message}"; }
    }

    public void RunOvernightKeepEveryNth()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (keep every Nth)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "EveryNth", GeoprocessingOp.Union);
            result.Name = $"Every {KeepEveryNth}th vertex";
            var r = OvernightAnalysisService.KeepEveryNthVertex(
                Document, InputLayer.Id, result.Id, KeepEveryNth);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Keep every Nth: {ex.Message}"; }
    }

    public void RunOvernightVertexIndexLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (vertex indices)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "VtxIdx", GeoprocessingOp.Buffer);
            result.Name = "Vertex index labels";
            var r = OvernightAnalysisService.VertexIndexLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Vertex index labels: {ex.Message}"; }
    }

    public void RunOvernightAxisAlignedBboxes()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (AABB)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "AABB", GeoprocessingOp.Buffer);
            result.Name = "Axis-aligned BBOX";
            var r = OvernightAnalysisService.AxisAlignedBboxes(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"AABB: {ex.Message}"; }
    }

    public void RunOvernightFilterMaxPerimeter()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (max perimeter)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MaxPeri", GeoprocessingOp.Buffer);
            result.Name = $"Peri≤{FilterMaxPerimeterM:F1} m";
            var r = OvernightAnalysisService.FilterByMaxPerimeter(
                Document, InputLayer.Id, result.Id, FilterMaxPerimeterM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter max perimeter: {ex.Message}"; }
    }

    public void RunOvernightDropDegenerate()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (drop degenerate)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "NoDeg", GeoprocessingOp.Union);
            result.Name = "Drop degenerate";
            var r = OvernightAnalysisService.DropDegenerateVertices(
                Document, InputLayer.Id, result.Id, DegenerateTolM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Drop degenerate: {ex.Message}"; }
    }

    public void RunOvernightCentroidPath()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (centroid path)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "CentPath", GeoprocessingOp.Buffer);
            result.Name = "Centroid path";
            var r = OvernightAnalysisService.CentroidPath(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Centroid path: {ex.Message}"; }
    }

    public void RunOvernightSquareBuffers()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (square buffers)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SqBuf", GeoprocessingOp.Buffer);
            result.Name = $"Square buf ±{SquareBufferHalfM:F1} m";
            var r = OvernightAnalysisService.SquareBuffers(
                Document, InputLayer.Id, result.Id, SquareBufferHalfM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Square buffers: {ex.Message}"; }
    }

    public void RunOvernightSwapXY()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (swap XY)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SwapXY", GeoprocessingOp.Union);
            result.Name = "Swap XY";
            var r = OvernightAnalysisService.SwapXY(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Swap XY: {ex.Message}"; }
    }

    public void RunOvernightLayerExtent()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (layer extent)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "LyrExt", GeoprocessingOp.Buffer);
            result.Name = "Layer extent";
            var r = OvernightAnalysisService.LayerExtentPolygon(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Layer extent: {ex.Message}"; }
    }

    public void RunOvernightFeatureCountLabel()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (feature count)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "FeatN", GeoprocessingOp.Buffer);
            result.Name = "Feature count";
            var r = OvernightAnalysisService.FeatureCountLabel(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Feature count: {ex.Message}"; }
    }

    public void RunOvernightCircleBuffers()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (circle buffers)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "CircBuf", GeoprocessingOp.Buffer);
            result.Name = $"Circle buf r={CircleBufferRadiusM:F1} m";
            var r = OvernightAnalysisService.CircleBuffers(
                Document, InputLayer.Id, result.Id, CircleBufferRadiusM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Circle buffers: {ex.Message}"; }
    }

    public void RunOvernightClampCoords()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (clamp coords)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ClampXY", GeoprocessingOp.Union);
            result.Name = "Clamp coordinates";
            var r = OvernightAnalysisService.ClampCoordinates(
                Document, InputLayer.Id, result.Id, ClampMinX, ClampMinY, ClampMaxX, ClampMaxY);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Clamp coords: {ex.Message}"; }
    }

    public void RunOvernightBboxDiagonals()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox diagonals)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BboxDiagL", GeoprocessingOp.Buffer);
            result.Name = "BBox diagonals";
            var r = OvernightAnalysisService.BboxDiagonals(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox diagonals: {ex.Message}"; }
    }

    public void RunOvernightExcludeByKind()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (exclude by kind)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ExKind", GeoprocessingOp.Buffer);
            result.Name = $"Exclude kind={OvernightKindFilter}";
            var r = OvernightAnalysisService.ExcludeByEntityKind(
                Document, InputLayer.Id, result.Id, OvernightKindFilter);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Exclude by kind: {ex.Message}"; }
    }

    public void RunOvernightTriangleMarkers()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (triangle markers)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "TriMark", GeoprocessingOp.Buffer);
            result.Name = "Triangle markers";
            var r = OvernightAnalysisService.TriangleMarkers(
                Document, InputLayer.Id, result.Id, TriangleMarkerHalfM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Triangle markers: {ex.Message}"; }
    }

    public void RunOvernightFilterTextContains()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (text contains)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "TxtHas", GeoprocessingOp.Buffer);
            result.Name = $"Text contains „{OvernightTextFilter}”";
            var r = OvernightAnalysisService.FilterByTextContains(
                Document, InputLayer.Id, result.Id, OvernightTextFilter);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter text: {ex.Message}"; }
    }

    public void RunOvernightScaleFromOrigin()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (scale from origin)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ScOrig", GeoprocessingOp.Union);
            result.Name = $"Scale ×{ScaleFromOriginFactor:F2} @0";
            var r = OvernightAnalysisService.ScaleFromOrigin(
                Document, InputLayer.Id, result.Id, ScaleFromOriginFactor);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Scale from origin: {ex.Message}"; }
    }

    public void RunOvernightSegmentCountLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (segment count)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SegN", GeoprocessingOp.Buffer);
            result.Name = "Segment count labels";
            var r = OvernightAnalysisService.SegmentCountLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Segment count labels: {ex.Message}"; }
    }

    public void RunOvernightCrossMarkers()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (cross markers)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "XMark", GeoprocessingOp.Buffer);
            result.Name = "Cross markers";
            var r = OvernightAnalysisService.CrossMarkers(
                Document, InputLayer.Id, result.Id, CrossMarkerHalfM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Cross markers: {ex.Message}"; }
    }

    public void RunOvernightFilterMaxVertices()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (max vertices)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MaxVt", GeoprocessingOp.Buffer);
            result.Name = $"vt≤{FilterMaxVertices}";
            var r = OvernightAnalysisService.FilterByMaxVertexCount(
                Document, InputLayer.Id, result.Id, FilterMaxVertices);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter max vertices: {ex.Message}"; }
    }

    public void RunOvernightShearXY()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (shear XY)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ShearXY", GeoprocessingOp.Union);
            result.Name = $"Shear k={ShearK:F2}";
            var r = OvernightAnalysisService.ShearXY(Document, InputLayer.Id, result.Id, ShearK);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Shear XY: {ex.Message}"; }
    }

    public void RunOvernightAreaLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (area labels)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "AreaLbl", GeoprocessingOp.Buffer);
            result.Name = "Area labels";
            var r = OvernightAnalysisService.AreaLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Area labels: {ex.Message}"; }
    }

    public void RunOvernightZigZag()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (zig-zag)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ZigZag", GeoprocessingOp.Union);
            result.Name = $"Zig-zag ±{ZigZagOffsetM:F2} m";
            var r = OvernightAnalysisService.ZigZagOffset(
                Document, InputLayer.Id, result.Id, ZigZagOffsetM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Zig-zag: {ex.Message}"; }
    }

    public void RunOvernightFilterNonZeroLength()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (non-zero length)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "NonZeroL", GeoprocessingOp.Buffer);
            result.Name = $"L≥{NonZeroMinLengthM:F3} m";
            var r = OvernightAnalysisService.FilterNonZeroLength(
                Document, InputLayer.Id, result.Id, NonZeroMinLengthM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter non-zero length: {ex.Message}"; }
    }

    public void RunOvernightNormalizeUnitBox()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (normalize unit box)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "UnitBox", GeoprocessingOp.Union);
            result.Name = "Normalize unit box";
            var r = OvernightAnalysisService.NormalizeToUnitBox(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Normalize unit box: {ex.Message}"; }
    }

    public void RunOvernightPerimeterLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (perimeter labels)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "PeriLbl", GeoprocessingOp.Buffer);
            result.Name = "Perimeter labels";
            var r = OvernightAnalysisService.PerimeterLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Perimeter labels: {ex.Message}"; }
    }

    public void RunOvernightArrowHeads()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (arrow heads)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Arrows", GeoprocessingOp.Buffer);
            result.Name = "Arrow heads";
            var r = OvernightAnalysisService.ArrowHeads(
                Document, InputLayer.Id, result.Id, ArrowHeadLenM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Arrow heads: {ex.Message}"; }
    }

    public void RunOvernightFilterObjectCode()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (ObjectCode)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ByCode", GeoprocessingOp.Buffer);
            result.Name = $"ObjectCode „{OvernightObjectCodeFilter}”";
            var r = OvernightAnalysisService.FilterByObjectCode(
                Document, InputLayer.Id, result.Id, OvernightObjectCodeFilter);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter ObjectCode: {ex.Message}"; }
    }

    public void RunOvernightFlipY()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (flip Y)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "FlipY", GeoprocessingOp.Union);
            result.Name = "Flip Y about 0";
            var r = OvernightAnalysisService.FlipYAboutZero(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Flip Y: {ex.Message}"; }
    }

    public void RunOvernightBoundingCircles()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bounding circles)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BndCirc", GeoprocessingOp.Buffer);
            result.Name = "Bounding circles";
            var r = OvernightAnalysisService.BoundingCircles(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Bounding circles: {ex.Message}"; }
    }

    public void RunOvernightBisectorRays()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bisector rays)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Bisect", GeoprocessingOp.Buffer);
            result.Name = "Bisector rays";
            var r = OvernightAnalysisService.BisectorRays(
                Document, InputLayer.Id, result.Id, BisectorRayLenM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Bisector rays: {ex.Message}"; }
    }

    public void RunOvernightFilterMaxArea()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (max area)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MaxArea", GeoprocessingOp.Buffer);
            result.Name = $"Area ≤ {FilterMaxAreaM2:F0} m²";
            var r = OvernightAnalysisService.FilterByMaxArea(
                Document, InputLayer.Id, result.Id, FilterMaxAreaM2);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter max area: {ex.Message}"; }
    }

    public void RunOvernightFlipX()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (flip X)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "FlipX", GeoprocessingOp.Union);
            result.Name = "Flip X about 0";
            var r = OvernightAnalysisService.FlipXAboutZero(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Flip X: {ex.Message}"; }
    }

    public void RunOvernightAspectRatioLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (aspect labels)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Aspect", GeoprocessingOp.Buffer);
            result.Name = "Aspect ratio labels";
            var r = OvernightAnalysisService.AspectRatioLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Aspect ratio labels: {ex.Message}"; }
    }

    public void RunOvernightInteriorAngleLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (kąty)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Angles", GeoprocessingOp.Buffer);
            result.Name = "Interior angle labels";
            var r = OvernightAnalysisService.InteriorAngleLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Interior angles: {ex.Message}"; }
    }

    public void RunOvernightFilterMinBboxArea()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (min bbox)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MinBbox", GeoprocessingOp.Buffer);
            result.Name = $"BBox ≥ {FilterMinBboxAreaM2:F0} m²";
            var r = OvernightAnalysisService.FilterByMinBboxArea(
                Document, InputLayer.Id, result.Id, FilterMinBboxAreaM2);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter min bbox: {ex.Message}"; }
    }

    public void RunOvernightRotate90Cw()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (rotate 90)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Rot90", GeoprocessingOp.Union);
            result.Name = "Rotate 90° CW @0";
            var r = OvernightAnalysisService.Rotate90CwAboutOrigin(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Rotate 90° CW: {ex.Message}"; }
    }

    public void RunOvernightDiagonalLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (diagonal labels)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "DiagLbl", GeoprocessingOp.Buffer);
            result.Name = "Diagonal labels";
            var r = OvernightAnalysisService.DiagonalLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Diagonal labels: {ex.Message}"; }
    }

    public void RunOvernightSegmentTicks()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (ticks)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Ticks", GeoprocessingOp.Buffer);
            result.Name = "Segment ticks";
            var r = OvernightAnalysisService.SegmentTickMarks(
                Document, InputLayer.Id, result.Id, TickHalfLenM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Segment ticks: {ex.Message}"; }
    }

    public void RunOvernightFilterMaxBboxArea()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (max bbox)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MaxBbox", GeoprocessingOp.Buffer);
            result.Name = $"BBox ≤ {FilterMaxBboxAreaM2:F0} m²";
            var r = OvernightAnalysisService.FilterByMaxBboxArea(
                Document, InputLayer.Id, result.Id, FilterMaxBboxAreaM2);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter max bbox: {ex.Message}"; }
    }

    public void RunOvernightRotate90Ccw()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (rotate 90 CCW)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Rot90Ccw", GeoprocessingOp.Union);
            result.Name = "Rotate 90° CCW @0";
            var r = OvernightAnalysisService.Rotate90CcwAboutOrigin(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Rotate 90° CCW: {ex.Message}"; }
    }

    public void RunOvernightExtentWidthLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (width labels)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "WidthLbl", GeoprocessingOp.Buffer);
            result.Name = "Extent width labels";
            var r = OvernightAnalysisService.ExtentWidthLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Extent width labels: {ex.Message}"; }
    }

    public void RunOvernightVertexDots()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (vertex dots)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "VDots", GeoprocessingOp.Buffer);
            result.Name = "Vertex dots";
            var r = OvernightAnalysisService.VertexDotMarkers(
                Document, InputLayer.Id, result.Id, VertexDotHalfM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Vertex dots: {ex.Message}"; }
    }

    public void RunOvernightFilterClosedRings()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (closed rings)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Closed", GeoprocessingOp.Buffer);
            result.Name = "Closed rings only";
            var r = OvernightAnalysisService.FilterClosedRingsOnly(
                Document, InputLayer.Id, result.Id, ClosedRingTolM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter closed rings: {ex.Message}"; }
    }

    public void RunOvernightTranslateToOrigin()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (→origin)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ToOrigin", GeoprocessingOp.Union);
            result.Name = "Centroid → origin";
            var r = OvernightAnalysisService.TranslateCentroidToOrigin(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Translate→origin: {ex.Message}"; }
    }

    public void RunOvernightExtentHeightLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (height labels)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "HeightLbl", GeoprocessingOp.Buffer);
            result.Name = "Extent height labels";
            var r = OvernightAnalysisService.ExtentHeightLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Extent height labels: {ex.Message}"; }
    }

    public void RunOvernightMidSegmentArrows()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (mid arrows)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MidArr", GeoprocessingOp.Buffer);
            result.Name = "Mid-segment arrows";
            var r = OvernightAnalysisService.MidSegmentArrows(
                Document, InputLayer.Id, result.Id, MidArrowLenM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Mid-segment arrows: {ex.Message}"; }
    }

    public void RunOvernightFilterOddVertices()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (odd vertices)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "OddVt", GeoprocessingOp.Buffer);
            result.Name = "Odd vertex count";
            var r = OvernightAnalysisService.FilterByOddVertexCount(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter odd vertices: {ex.Message}"; }
    }

    public void RunOvernightScaleAboutOrigin()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (scale @0)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Sc0u", GeoprocessingOp.Union);
            result.Name = $"Scale @0 ×{ScaleAboutOriginK:F2}";
            var r = OvernightAnalysisService.ScaleUniformAboutOrigin(
                Document, InputLayer.Id, result.Id, ScaleAboutOriginK);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Scale @0: {ex.Message}"; }
    }

    public void RunOvernightCentroidDistanceLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (centroid distance)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "CDist", GeoprocessingOp.Buffer);
            result.Name = "Centroid distance labels";
            var r = OvernightAnalysisService.CentroidDistanceLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Centroid distance: {ex.Message}"; }
    }

    public void RunOvernightFilletChords()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (fillet chords)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "FilletC", GeoprocessingOp.Buffer);
            result.Name = "Fillet chords";
            var r = OvernightAnalysisService.CornerFilletChords(
                Document, InputLayer.Id, result.Id, FilletChordCutM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Fillet chords: {ex.Message}"; }
    }

    public void RunOvernightFilterEvenVertices()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (even vertices)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "EvenVt", GeoprocessingOp.Buffer);
            result.Name = "Even vertex count";
            var r = OvernightAnalysisService.FilterByEvenVertexCount(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter even vertices: {ex.Message}"; }
    }

    public void RunOvernightReflectYeqX()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (reflect y=x)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "YeqX", GeoprocessingOp.Union);
            result.Name = "Reflect y=x";
            var r = OvernightAnalysisService.ReflectAboutYEqualsX(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Reflect y=x: {ex.Message}"; }
    }

    public void RunOvernightBboxAreaLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox area)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbArea", GeoprocessingOp.Buffer);
            result.Name = "BBox area labels";
            var r = OvernightAnalysisService.BoundingBoxAreaLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox area labels: {ex.Message}"; }
    }

    public void RunOvernightDualOffsets()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (dual offsets)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "DualOff", GeoprocessingOp.Buffer);
            result.Name = $"Dual offsets ±{DualOffsetM:F2}";
            var r = OvernightAnalysisService.DualSideOffsets(
                Document, InputLayer.Id, result.Id, DualOffsetM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Dual offsets: {ex.Message}"; }
    }

    public void RunOvernightFilterOpenRings()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (open rings)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Open", GeoprocessingOp.Buffer);
            result.Name = "Open rings only";
            var r = OvernightAnalysisService.FilterOpenRingsOnly(
                Document, InputLayer.Id, result.Id, OpenRingTolM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter open rings: {ex.Message}"; }
    }

    public void RunOvernightNormalizeDiagonal()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (norm diag)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "NormDiag", GeoprocessingOp.Union);
            result.Name = "Normalize by diagonal";
            var r = OvernightAnalysisService.NormalizeByDiagonal(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Normalize diagonal: {ex.Message}"; }
    }

    public void RunOvernightLayerMeanCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (mean centroid)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MeanC", GeoprocessingOp.Buffer);
            result.Name = "Layer mean centroid";
            var r = OvernightAnalysisService.LayerMeanCentroidLabel(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Layer mean centroid: {ex.Message}"; }
    }

    public void RunOvernightHashMarks()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (hash marks)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Hash", GeoprocessingOp.Buffer);
            result.Name = "Hash marks";
            var r = OvernightAnalysisService.HashMarksAlong(
                Document, InputLayer.Id, result.Id, HashSpacingM, HashHalfLenM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Hash marks: {ex.Message}"; }
    }

    public void RunOvernightFilterMinSegments()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (min segments)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MinSeg", GeoprocessingOp.Buffer);
            result.Name = $"Segs ≥ {FilterMinSegments}";
            var r = OvernightAnalysisService.FilterByMinSegmentCount(
                Document, InputLayer.Id, result.Id, FilterMinSegments);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter min segments: {ex.Message}"; }
    }

    public void RunOvernightInvertOrigin()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (invert @0)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Inv0", GeoprocessingOp.Union);
            result.Name = "Invert through origin";
            var r = OvernightAnalysisService.InvertThroughOrigin(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Invert @0: {ex.Message}"; }
    }

    public void RunOvernightFeatureIndexLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (index labels)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "IdxLbl", GeoprocessingOp.Buffer);
            result.Name = "Feature index labels";
            var r = OvernightAnalysisService.FeatureIndexLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Feature index labels: {ex.Message}"; }
    }

    public void RunOvernightStartEndSquares()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (S/E squares)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SESq", GeoprocessingOp.Buffer);
            result.Name = "Start/end squares";
            var r = OvernightAnalysisService.StartEndSquareMarkers(
                Document, InputLayer.Id, result.Id, StartEndHalfM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Start/end squares: {ex.Message}"; }
    }

    public void RunOvernightFilterExactVertices()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (exact verts)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ExactVt", GeoprocessingOp.Buffer);
            result.Name = $"Verts = {ExactVertexCount}";
            var r = OvernightAnalysisService.FilterByExactVertexCount(
                Document, InputLayer.Id, result.Id, ExactVertexCount);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter exact verts: {ex.Message}"; }
    }

    public void RunOvernightTranslateDelta()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (translate Δ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "TrDelta", GeoprocessingOp.Union);
            result.Name = $"Translate Δ=({AffineDx:F1},{AffineDy:F1})";
            var r = OvernightAnalysisService.TranslateByFixedDelta(
                Document, InputLayer.Id, result.Id, AffineDx, AffineDy);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Translate Δ: {ex.Message}"; }
    }

    public void RunOvernightBboxPerimeterLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox peri)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbPeri", GeoprocessingOp.Buffer);
            result.Name = "BBox perimeter labels";
            var r = OvernightAnalysisService.BoundingBoxPerimeterLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox perimeter labels: {ex.Message}"; }
    }

    public void RunOvernightSpokesFromFirst()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (spokes)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Spokes0", GeoprocessingOp.Buffer);
            result.Name = "Spokes from first";
            var r = OvernightAnalysisService.SpokesFromFirstVertex(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Spokes from first: {ex.Message}"; }
    }

    public void RunOvernightFilterMaxSegments()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (max segments)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MaxSeg", GeoprocessingOp.Buffer);
            result.Name = $"Segs ≤ {FilterMaxSegments}";
            var r = OvernightAnalysisService.FilterByMaxSegmentCount(
                Document, InputLayer.Id, result.Id, FilterMaxSegments);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter max segments: {ex.Message}"; }
    }

    public void RunOvernightScaleOwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (scale @centroid)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ScOwn", GeoprocessingOp.Union);
            result.Name = $"Scale @centroid ×{ScaleOwnCentroidK:F2}";
            var r = OvernightAnalysisService.ScaleAboutOwnCentroid(
                Document, InputLayer.Id, result.Id, ScaleOwnCentroidK);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Scale @centroid: {ex.Message}"; }
    }

    public void RunOvernightBearingFromOrigin()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bearing @0)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Brg0", GeoprocessingOp.Buffer);
            result.Name = "Bearing from origin";
            var r = OvernightAnalysisService.BearingFromOriginLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Bearing from origin: {ex.Message}"; }
    }

    public void RunOvernightSpokesToLast()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (spokes→last)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "SpokesN", GeoprocessingOp.Buffer);
            result.Name = "Spokes to last";
            var r = OvernightAnalysisService.SpokesToLastVertex(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Spokes to last: {ex.Message}"; }
    }

    public void RunOvernightFilterExactSegments()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (exact segments)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ExactSeg", GeoprocessingOp.Buffer);
            result.Name = $"Segs = {ExactSegmentCount}";
            var r = OvernightAnalysisService.FilterByExactSegmentCount(
                Document, InputLayer.Id, result.Id, ExactSegmentCount);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter exact segments: {ex.Message}"; }
    }

    public void RunOvernightShearOwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (shear @centroid)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ShOwn", GeoprocessingOp.Union);
            result.Name = $"Shear X @centroid k={ShearOwnCentroidK:F2}";
            var r = OvernightAnalysisService.ShearXAboutOwnCentroid(
                Document, InputLayer.Id, result.Id, ShearOwnCentroidK);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Shear X @centroid: {ex.Message}"; }
    }

    public void RunOvernightDistanceFromOrigin()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (dist @0)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "D0", GeoprocessingOp.Buffer);
            result.Name = "Distance from origin";
            var r = OvernightAnalysisService.DistanceFromOriginLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Distance from origin: {ex.Message}"; }
    }

    public void RunOvernightFirstLastChord()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (first–last chord)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "FLChord", GeoprocessingOp.Buffer);
            result.Name = "First–last chord";
            var r = OvernightAnalysisService.FirstLastChordLines(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"First–last chord: {ex.Message}"; }
    }

    public void RunOvernightFilterMaxExtentWidth()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (max width)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MaxW", GeoprocessingOp.Buffer);
            result.Name = $"Width ≤ {FilterMaxExtentWidth:F1}";
            var r = OvernightAnalysisService.FilterByMaxExtentWidth(
                Document, InputLayer.Id, result.Id, FilterMaxExtentWidth);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter max width: {ex.Message}"; }
    }

    public void RunOvernightRotateOwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (rotate @centroid)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "RotOwn", GeoprocessingOp.Union);
            result.Name = $"Rotate @centroid {RotateOwnCentroidDeg:F1}°";
            var r = OvernightAnalysisService.RotateAboutOwnCentroid(
                Document, InputLayer.Id, result.Id, RotateOwnCentroidDeg);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Rotate @centroid: {ex.Message}"; }
    }

    public void RunOvernightVertexCountLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (vertex count)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "VtxN", GeoprocessingOp.Buffer);
            result.Name = "Vertex count labels";
            var r = OvernightAnalysisService.VertexCountLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Vertex count labels: {ex.Message}"; }
    }

    public void RunOvernightBboxCorners()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox corners)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbCrn", GeoprocessingOp.Buffer);
            result.Name = "BBox corners";
            var r = OvernightAnalysisService.BoundingBoxCornerMarkers(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox corners: {ex.Message}"; }
    }

    public void RunOvernightFilterMaxExtentHeight()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (max height)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MaxH", GeoprocessingOp.Buffer);
            result.Name = $"Height ≤ {FilterMaxExtentHeight:F1}";
            var r = OvernightAnalysisService.FilterByMaxExtentHeight(
                Document, InputLayer.Id, result.Id, FilterMaxExtentHeight);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter max height: {ex.Message}"; }
    }

    public void RunOvernightMirrorOwnCentroidV()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (mirror |μ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MirV", GeoprocessingOp.Union);
            result.Name = "Mirror |centroid";
            var r = OvernightAnalysisService.MirrorAboutOwnCentroidVertical(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Mirror |centroid: {ex.Message}"; }
    }

    public void RunOvernightMeanSegmentLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (mean seg)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MeanSeg", GeoprocessingOp.Buffer);
            result.Name = "Mean segment labels";
            var r = OvernightAnalysisService.MeanSegmentLengthLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Mean segment labels: {ex.Message}"; }
    }

    public void RunOvernightCentroidCrosshair()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (crosshair)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Cross", GeoprocessingOp.Buffer);
            result.Name = $"Centroid + ½={CrosshairHalfM:F2}";
            var r = OvernightAnalysisService.CentroidCrosshairMarkers(
                Document, InputLayer.Id, result.Id, CrosshairHalfM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Centroid crosshair: {ex.Message}"; }
    }

    public void RunOvernightFilterMinExtentWidth()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (min width)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MinW", GeoprocessingOp.Buffer);
            result.Name = $"Width ≥ {FilterMinExtentWidth:F1}";
            var r = OvernightAnalysisService.FilterByMinExtentWidth(
                Document, InputLayer.Id, result.Id, FilterMinExtentWidth);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter min width: {ex.Message}"; }
    }

    public void RunOvernightMirrorOwnCentroidH()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (mirror —μ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MirH", GeoprocessingOp.Union);
            result.Name = "Mirror —centroid";
            var r = OvernightAnalysisService.MirrorAboutOwnCentroidHorizontal(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Mirror —centroid: {ex.Message}"; }
    }

    public void RunOvernightExtentAreaLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (extent area)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ExtA", GeoprocessingOp.Buffer);
            result.Name = "Extent area labels";
            var r = OvernightAnalysisService.ExtentAreaLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Extent area labels: {ex.Message}"; }
    }

    public void RunOvernightBboxDiagonalCross()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox ×)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbX", GeoprocessingOp.Buffer);
            result.Name = "BBox diagonal ×";
            var r = OvernightAnalysisService.BoundingBoxDiagonalCross(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox diagonal ×: {ex.Message}"; }
    }

    public void RunOvernightFilterMinExtentHeight()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (min height)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MinH", GeoprocessingOp.Buffer);
            result.Name = $"Height ≥ {FilterMinExtentHeight:F1}";
            var r = OvernightAnalysisService.FilterByMinExtentHeight(
                Document, InputLayer.Id, result.Id, FilterMinExtentHeight);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter min height: {ex.Message}"; }
    }

    public void RunOvernightInflateOwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (inflate @μ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Infl", GeoprocessingOp.Union);
            result.Name = $"Inflate @centroid Δ={InflateOwnCentroidM:F2}";
            var r = OvernightAnalysisService.InflateFromOwnCentroid(
                Document, InputLayer.Id, result.Id, InflateOwnCentroidM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Inflate @centroid: {ex.Message}"; }
    }

    public void RunOvernightExtentPerimeterLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (extent peri)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ExtP", GeoprocessingOp.Buffer);
            result.Name = "Extent perimeter labels";
            var r = OvernightAnalysisService.ExtentPerimeterLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Extent perimeter labels: {ex.Message}"; }
    }

    public void RunOvernightVertexIndexMarkers()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (vtx idx)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "VtxI", GeoprocessingOp.Buffer);
            result.Name = "Vertex index markers";
            var r = OvernightAnalysisService.VertexIndexMarkers(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Vertex index markers: {ex.Message}"; }
    }

    public void RunOvernightFilterMaxSegmentLength()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (max seg L)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MaxSL", GeoprocessingOp.Buffer);
            result.Name = $"MaxSeg ≤ {FilterMaxSegmentLength:F1}";
            var r = OvernightAnalysisService.FilterByMaxSegmentLength(
                Document, InputLayer.Id, result.Id, FilterMaxSegmentLength);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter max segment length: {ex.Message}"; }
    }

    public void RunOvernightDeflateOwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (deflate @μ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Defl", GeoprocessingOp.Union);
            result.Name = $"Deflate @centroid Δ={DeflateOwnCentroidM:F2}";
            var r = OvernightAnalysisService.DeflateFromOwnCentroid(
                Document, InputLayer.Id, result.Id, DeflateOwnCentroidM);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Deflate @centroid: {ex.Message}"; }
    }

    public void RunOvernightCentroidXyLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (centroid xy)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Cxy", GeoprocessingOp.Buffer);
            result.Name = "Centroid XY labels";
            var r = OvernightAnalysisService.CentroidCoordinateLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Centroid XY labels: {ex.Message}"; }
    }

    public void RunOvernightFirstVertexMarkers()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (vtx0)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "Vtx0", GeoprocessingOp.Buffer);
            result.Name = "First vertex markers";
            var r = OvernightAnalysisService.FirstVertexMarkers(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"First vertex markers: {ex.Message}"; }
    }

    public void RunOvernightFilterMinSegmentLength()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (min seg L)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MinSL", GeoprocessingOp.Buffer);
            result.Name = $"MinSeg ≥ {FilterMinSegmentLength:F1}";
            var r = OvernightAnalysisService.FilterByMinSegmentLength(
                Document, InputLayer.Id, result.Id, FilterMinSegmentLength);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter min segment length: {ex.Message}"; }
    }

    public void RunOvernightRotate180OwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (rot 180 @μ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "R180", GeoprocessingOp.Union);
            result.Name = "Rotate 180° @centroid";
            var r = OvernightAnalysisService.Rotate180AboutOwnCentroid(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Rotate 180° @centroid: {ex.Message}"; }
    }

    public void RunOvernightObjectCodeLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (object code)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "CodeL", GeoprocessingOp.Buffer);
            result.Name = "Object code labels";
            var r = OvernightAnalysisService.ObjectCodeLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Object code labels: {ex.Message}"; }
    }

    public void RunOvernightLastVertexMarkers()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (vtxN)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "VtxN", GeoprocessingOp.Buffer);
            result.Name = "Last vertex markers";
            var r = OvernightAnalysisService.LastVertexMarkers(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Last vertex markers: {ex.Message}"; }
    }

    public void RunOvernightFilterNonEmptyText()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (non-empty text)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "HasTxt", GeoprocessingOp.Buffer);
            result.Name = "Non-empty text";
            var r = OvernightAnalysisService.FilterByNonEmptyText(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter non-empty text: {ex.Message}"; }
    }

    public void RunOvernightScaleYOwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (scale Y @μ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ScY", GeoprocessingOp.Union);
            result.Name = $"Scale Y @centroid ×{ScaleYOwnCentroidK:F2}";
            var r = OvernightAnalysisService.ScaleYAboutOwnCentroid(
                Document, InputLayer.Id, result.Id, ScaleYOwnCentroidK);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Scale Y @centroid: {ex.Message}"; }
    }

    public void RunOvernightTextLengthLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (text length)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "TxtLen", GeoprocessingOp.Buffer);
            result.Name = "Text length labels";
            var r = OvernightAnalysisService.TextLengthLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Text length labels: {ex.Message}"; }
    }

    public void RunOvernightBboxEdges()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox edges)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbEdg", GeoprocessingOp.Buffer);
            result.Name = "BBox edges";
            var r = OvernightAnalysisService.BoundingBoxEdgeMarkers(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox edges: {ex.Message}"; }
    }

    public void RunOvernightFilterMaxTextLength()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (max |T|)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MaxT", GeoprocessingOp.Buffer);
            result.Name = $"|T| ≤ {FilterMaxTextLength}";
            var r = OvernightAnalysisService.FilterByMaxTextLength(
                Document, InputLayer.Id, result.Id, FilterMaxTextLength);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter max text length: {ex.Message}"; }
    }

    public void RunOvernightScaleXOwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (scale X @μ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ScX", GeoprocessingOp.Union);
            result.Name = $"Scale X @centroid ×{ScaleXOwnCentroidK:F2}";
            var r = OvernightAnalysisService.ScaleXAboutOwnCentroid(
                Document, InputLayer.Id, result.Id, ScaleXOwnCentroidK);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Scale X @centroid: {ex.Message}"; }
    }

    public void RunOvernightEntityKindLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (kind labels)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "KindL", GeoprocessingOp.Buffer);
            result.Name = "Entity kind labels";
            var r = OvernightAnalysisService.EntityKindLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Entity kind labels: {ex.Message}"; }
    }

    public void RunOvernightBboxCenter()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox center)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbCtr", GeoprocessingOp.Buffer);
            result.Name = "BBox center";
            var r = OvernightAnalysisService.BoundingBoxCenterMarkers(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox center: {ex.Message}"; }
    }

    public void RunOvernightFilterMinTextLength()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (min |T|)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "MinT", GeoprocessingOp.Buffer);
            result.Name = $"|T| ≥ {FilterMinTextLength}";
            var r = OvernightAnalysisService.FilterByMinTextLength(
                Document, InputLayer.Id, result.Id, FilterMinTextLength);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter min text length: {ex.Message}"; }
    }

    public void RunOvernightRotate90CwOwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (R90 CW @μ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "R90", GeoprocessingOp.Union);
            result.Name = "Rotate 90° CW @centroid";
            var r = OvernightAnalysisService.Rotate90CwAboutOwnCentroid(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Rotate 90° CW @centroid: {ex.Message}"; }
    }

    public void RunOvernightBboxDiagonalLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox diag)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbDiag", GeoprocessingOp.Buffer);
            result.Name = "BBox diagonal labels";
            var r = OvernightAnalysisService.BoundingBoxDiagonalLengthLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox diagonal labels: {ex.Message}"; }
    }

    public void RunOvernightBboxMidEdges()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox mid-edges)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbMid", GeoprocessingOp.Buffer);
            result.Name = "BBox mid-edges";
            var r = OvernightAnalysisService.BoundingBoxMidEdgeMarkers(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox mid-edges: {ex.Message}"; }
    }

    public void RunOvernightFilterExactTextLength()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (|T|=N)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ExactT", GeoprocessingOp.Buffer);
            result.Name = $"|T| = {FilterExactTextLength}";
            var r = OvernightAnalysisService.FilterByExactTextLength(
                Document, InputLayer.Id, result.Id, FilterExactTextLength);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter exact text length: {ex.Message}"; }
    }

    public void RunOvernightRotate90CcwOwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (R90 CCW @μ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "R90Ccw", GeoprocessingOp.Union);
            result.Name = "Rotate 90° CCW @centroid";
            var r = OvernightAnalysisService.Rotate90CcwAboutOwnCentroid(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Rotate 90° CCW @centroid: {ex.Message}"; }
    }

    public void RunOvernightEntityIdShortLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (id labels)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "IdL", GeoprocessingOp.Buffer);
            result.Name = "Entity id labels";
            var r = OvernightAnalysisService.EntityIdShortLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Entity id labels: {ex.Message}"; }
    }

    public void RunOvernightBboxWhCross()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox W×H)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbWH", GeoprocessingOp.Buffer);
            result.Name = "BBox W×H cross";
            var r = OvernightAnalysisService.BoundingBoxWidthHeightCross(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox W×H cross: {ex.Message}"; }
    }

    public void RunOvernightFilterOddTextLength()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (|T| odd)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "OddT", GeoprocessingOp.Buffer);
            result.Name = "|T| odd";
            var r = OvernightAnalysisService.FilterByOddTextLength(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter odd text length: {ex.Message}"; }
    }

    public void RunOvernightShearYOwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (shear Y @μ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ShY", GeoprocessingOp.Union);
            result.Name = $"Shear Y @centroid k={ShearYOwnCentroidK:F2}";
            var r = OvernightAnalysisService.ShearYAboutOwnCentroid(
                Document, InputLayer.Id, result.Id, ShearYOwnCentroidK);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Shear Y @centroid: {ex.Message}"; }
    }

    public void RunOvernightKindAndTextLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (kind+text)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "KindT", GeoprocessingOp.Buffer);
            result.Name = "Kind+text labels";
            var r = OvernightAnalysisService.KindAndTextLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Kind+text labels: {ex.Message}"; }
    }

    public void RunOvernightBboxMinCorner()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox min)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbMin", GeoprocessingOp.Buffer);
            result.Name = "BBox min corner";
            var r = OvernightAnalysisService.BoundingBoxMinCornerMarkers(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox min corner: {ex.Message}"; }
    }

    public void RunOvernightFilterEvenTextLength()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (|T| even)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "EvenT", GeoprocessingOp.Buffer);
            result.Name = "|T| even";
            var r = OvernightAnalysisService.FilterByEvenTextLength(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter even text length: {ex.Message}"; }
    }

    public void RunOvernightTranslateExtentFraction()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (translate×extent)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "TrExt", GeoprocessingOp.Union);
            result.Name = $"Translate ×extent f={TranslateExtentFraction:F2}";
            var r = OvernightAnalysisService.TranslateByExtentFraction(
                Document, InputLayer.Id, result.Id, TranslateExtentFraction);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Translate by extent fraction: {ex.Message}"; }
    }

    public void RunOvernightObjectCodeOrKindLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (code/kind)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "CodeK", GeoprocessingOp.Buffer);
            result.Name = "Code/kind labels";
            var r = OvernightAnalysisService.ObjectCodeOrKindLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Code/kind labels: {ex.Message}"; }
    }

    public void RunOvernightBboxMaxCorner()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox max)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbMax", GeoprocessingOp.Buffer);
            result.Name = "BBox max corner";
            var r = OvernightAnalysisService.BoundingBoxMaxCornerMarkers(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox max corner: {ex.Message}"; }
    }

    public void RunOvernightFilterTextStartsWith()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (T starts…)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "StartsT", GeoprocessingOp.Buffer);
            result.Name = $"T starts „{FilterTextStartsWith}”";
            var r = OvernightAnalysisService.FilterByTextStartsWith(
                Document, InputLayer.Id, result.Id, FilterTextStartsWith);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter text starts with: {ex.Message}"; }
    }

    public void RunOvernightScaleXyOwnCentroid()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (scale XY @μ)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ScXY", GeoprocessingOp.Union);
            result.Name = $"Scale XY @centroid ×{ScaleXyOwnCentroidKx:F2}/×{ScaleXyOwnCentroidKy:F2}";
            var r = OvernightAnalysisService.ScaleXYAboutOwnCentroid(
                Document, InputLayer.Id, result.Id, ScaleXyOwnCentroidKx, ScaleXyOwnCentroidKy);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Scale XY @centroid: {ex.Message}"; }
    }

    public void RunOvernightAttributeKeyCountLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (attr keys)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "AttrN", GeoprocessingOp.Buffer);
            result.Name = "Attribute key count labels";
            var r = OvernightAnalysisService.AttributeKeyCountLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Attribute key count labels: {ex.Message}"; }
    }

    public void RunOvernightBboxDiagMids()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox diag mids)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbDiagM", GeoprocessingOp.Buffer);
            result.Name = "BBox diagonal mids";
            var r = OvernightAnalysisService.BoundingBoxDiagonalMidMarkers(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox diagonal mids: {ex.Message}"; }
    }

    public void RunOvernightFilterTextEndsWith()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (T ends…)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "EndsT", GeoprocessingOp.Buffer);
            result.Name = $"T ends „{FilterTextEndsWith}”";
            var r = OvernightAnalysisService.FilterByTextEndsWith(
                Document, InputLayer.Id, result.Id, FilterTextEndsWith);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter text ends with: {ex.Message}"; }
    }

    public void RunOvernightExpandFromMinCorner()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (expand min corner)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "ExpMin", GeoprocessingOp.Union);
            result.Name = $"Expand from min ×{ExpandFromMinCornerK:F2}";
            var r = OvernightAnalysisService.ExpandFromMinCorner(
                Document, InputLayer.Id, result.Id, ExpandFromMinCornerK);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Expand from min corner: {ex.Message}"; }
    }

    public void RunOvernightFirstCharLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (first char)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "FChar", GeoprocessingOp.Buffer);
            result.Name = "First-char labels";
            var r = OvernightAnalysisService.FirstCharLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"First-char labels: {ex.Message}"; }
    }

    public void RunOvernightBboxInsetRing()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (bbox inset)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "BbIns", GeoprocessingOp.Union);
            result.Name = $"BBox inset Δ={BboxInsetMeters:F2}";
            var r = OvernightAnalysisService.BoundingBoxInsetRing(
                Document, InputLayer.Id, result.Id, BboxInsetMeters);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"BBox inset ring: {ex.Message}"; }
    }

    public void RunOvernightFilterTextEquals()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (T=…)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "EqT", GeoprocessingOp.Buffer);
            result.Name = $"T = „{FilterTextEquals}”";
            var r = OvernightAnalysisService.FilterByTextEquals(
                Document, InputLayer.Id, result.Id, FilterTextEquals);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Filter text equals: {ex.Message}"; }
    }

    public void RunOvernightContractToMaxCorner()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (contract max)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "CtrMax", GeoprocessingOp.Union);
            result.Name = $"Contract to max ×{ContractToMaxCornerK:F2}";
            var r = OvernightAnalysisService.ContractToMaxCorner(
                Document, InputLayer.Id, result.Id, ContractToMaxCornerK);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Contract to max corner: {ex.Message}"; }
    }

    public void RunOvernightLastCharLabels()
    {
        try
        {
            if (InputLayer is null) { StatusMessage = "Wybierz warstwę (last char)."; return; }
            DrawingLayer result = AnalysisResultStore.EnsureResultLayer(Document, "LChar", GeoprocessingOp.Buffer);
            result.Name = "Last-char labels";
            var r = OvernightAnalysisService.LastCharLabels(Document, InputLayer.Id, result.Id);
            ApplyToolbox(result, ToOvernight(r));
        }
        catch (Exception ex) { StatusMessage = $"Last-char labels: {ex.Message}"; }
    }

    private static VectorToolboxService.ToolboxResult ToOvernight(OvernightAnalysisService.ToolboxResult r) =>
        new(r.Entities, r.Rows, r.Summary);
}
