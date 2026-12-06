using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Avalonia.Media;
using GeoAPP.Models;
using GeoAPP.Models.Analysis;
using GeoAPP.Services;

namespace GeoAPP.ViewModels;

public partial class ObliczeniaViewModel
{
    // ── Geometryczna: wariant metody w oknie Niwelacja ───────────────────────
    private static readonly string[] NivGeomModeKeys =
    [
        "Ciąg BS/FS",
        "W przód",
        "Ze środka",
        "Techniczna",
        "Precyzyjna (tam–powrót)",
        "Powierzchniowa"
    ];

    public IReadOnlyList<string> NivGeomModeOptions =>
        NivGeomModeKeys.Select(LocalizationService.Translate).ToArray();

    private string _selectedNivGeomMode = NivGeomModeKeys[0];
    public string SelectedNivGeomMode
    {
        get => LocalizationService.Translate(_selectedNivGeomMode);
        set
        {
            string key = NivGeomModeKeys.FirstOrDefault(m =>
                m == value || LocalizationService.Translate(m) == value) ?? NivGeomModeKeys[0];
            if (!SetProperty(ref _selectedNivGeomMode, key)) return;
            OnPropertyChanged(nameof(IsNivModeChain));
            OnPropertyChanged(nameof(IsNivModeForward));
            OnPropertyChanged(nameof(IsNivModeCenter));
            OnPropertyChanged(nameof(IsNivModeTechnical));
            OnPropertyChanged(nameof(IsNivModePrecise));
            OnPropertyChanged(nameof(IsNivModeSurface));
            OnPropertyChanged(nameof(IsNivModeChainLike));
        }
    }

    public bool IsNivModeChain => _selectedNivGeomMode == NivGeomModeKeys[0];
    public bool IsNivModeForward => _selectedNivGeomMode == NivGeomModeKeys[1];
    public bool IsNivModeCenter => _selectedNivGeomMode == NivGeomModeKeys[2];
    public bool IsNivModeTechnical => _selectedNivGeomMode == NivGeomModeKeys[3];
    public bool IsNivModePrecise => _selectedNivGeomMode == NivGeomModeKeys[4];
    public bool IsNivModeSurface => _selectedNivGeomMode == NivGeomModeKeys[5];
    public bool IsNivModeChainLike => IsNivModeChain || IsNivModeTechnical;

    private string _nivInstrumentH = "1.500";
    public string NivInstrumentH { get => _nivInstrumentH; set => SetProperty(ref _nivInstrumentH, value); }
    private string _nivForwardReading = "";
    public string NivForwardReading { get => _nivForwardReading; set => SetProperty(ref _nivForwardReading, value); }
    private string _nivForwardTarget = "";
    public string NivForwardTarget { get => _nivForwardTarget; set => SetProperty(ref _nivForwardTarget, value); }
    private string _nivCenterBs = "";
    public string NivCenterBs { get => _nivCenterBs; set => SetProperty(ref _nivCenterBs, value); }
    private string _nivCenterFs = "";
    public string NivCenterFs { get => _nivCenterFs; set => SetProperty(ref _nivCenterFs, value); }
    private string _nivCenterTarget = "";
    public string NivCenterTarget { get => _nivCenterTarget; set => SetProperty(ref _nivCenterTarget, value); }
    private string _nivCenterDistA = "";
    public string NivCenterDistA { get => _nivCenterDistA; set => SetProperty(ref _nivCenterDistA, value); }
    private string _nivCenterDistB = "";
    public string NivCenterDistB { get => _nivCenterDistB; set => SetProperty(ref _nivCenterDistB, value); }
    private string _nivPreciseDhFwd = "";
    public string NivPreciseDhFwd { get => _nivPreciseDhFwd; set => SetProperty(ref _nivPreciseDhFwd, value); }
    private string _nivPreciseDhBack = "";
    public string NivPreciseDhBack { get => _nivPreciseDhBack; set => SetProperty(ref _nivPreciseDhBack, value); }
    private string _nivPreciseDist = "";
    public string NivPreciseDist { get => _nivPreciseDist; set => SetProperty(ref _nivPreciseDist, value); }
    private string _nivSurfaceBs = "";
    public string NivSurfaceBs { get => _nivSurfaceBs; set => SetProperty(ref _nivSurfaceBs, value); }
    private string _nivSurfaceStation = "St1";
    public string NivSurfaceStation { get => _nivSurfaceStation; set => SetProperty(ref _nivSurfaceStation, value); }
    private string _nivToleranceC = "20";
    public string NivToleranceC { get => _nivToleranceC; set => SetProperty(ref _nivToleranceC, value); }

    public ObservableCollection<LevelingSurfaceSightRow> NivSurfaceSights { get; } = [];
    public ObservableCollection<LevelingErrorFlagRow> NivErrorFlags { get; } = [];

    public void AddNivSurfaceSight() => NivSurfaceSights.Add(new LevelingSurfaceSightRow());
    public void RemoveNivSurfaceSight(LevelingSurfaceSightRow row) => NivSurfaceSights.Remove(row);

    // ── Metody niwelacji (osobne okno) ───────────────────────────────────────
    private static readonly string[] MetodyNiwModeKeys =
    [
        "Trygonometryczna (tachymetryczna)",
        "Hydrostatyczna",
        "Barometryczna",
        "Satelitarna / GNSS",
        "Laserowa",
        "Fotogrametryczna / DSM-DTM",
        "Wzajemna / przeszkoda / rzeka",
        "Różnicowa"
    ];

    public IReadOnlyList<string> MetodyNiwModeOptions =>
        MetodyNiwModeKeys.Select(LocalizationService.Translate).ToArray();

    private string _selectedMetodyNiwMode = MetodyNiwModeKeys[0];
    public string SelectedMetodyNiwMode
    {
        get => LocalizationService.Translate(_selectedMetodyNiwMode);
        set
        {
            string key = MetodyNiwModeKeys.FirstOrDefault(m =>
                m == value || LocalizationService.Translate(m) == value) ?? MetodyNiwModeKeys[0];
            if (!SetProperty(ref _selectedMetodyNiwMode, key)) return;
            OnPropertyChanged(nameof(IsMnTrig));
            OnPropertyChanged(nameof(IsMnHydro));
            OnPropertyChanged(nameof(IsMnBaro));
            OnPropertyChanged(nameof(IsMnGnss));
            OnPropertyChanged(nameof(IsMnLaser));
            OnPropertyChanged(nameof(IsMnFoto));
            OnPropertyChanged(nameof(IsMnReciprocal));
            OnPropertyChanged(nameof(IsMnDiff));
        }
    }

    public bool IsMnTrig => _selectedMetodyNiwMode == MetodyNiwModeKeys[0];
    public bool IsMnHydro => _selectedMetodyNiwMode == MetodyNiwModeKeys[1];
    public bool IsMnBaro => _selectedMetodyNiwMode == MetodyNiwModeKeys[2];
    public bool IsMnGnss => _selectedMetodyNiwMode == MetodyNiwModeKeys[3];
    public bool IsMnLaser => _selectedMetodyNiwMode == MetodyNiwModeKeys[4];
    public bool IsMnFoto => _selectedMetodyNiwMode == MetodyNiwModeKeys[5];
    public bool IsMnReciprocal => _selectedMetodyNiwMode == MetodyNiwModeKeys[6];
    public bool IsMnDiff => _selectedMetodyNiwMode == MetodyNiwModeKeys[7];

    // shared I/O
    private string _mnPointA = "A"; public string MnPointA { get => _mnPointA; set => SetProperty(ref _mnPointA, value); }
    private string _mnPointB = "B"; public string MnPointB { get => _mnPointB; set => SetProperty(ref _mnPointB, value); }
    private string _mnHa = ""; public string MnHa { get => _mnHa; set => SetProperty(ref _mnHa, value); }
    private string _mnProtocol = ""; public string MnProtocol { get => _mnProtocol; private set => SetProperty(ref _mnProtocol, value); }
    private string _mnStatus = ""; public string MnStatus { get => _mnStatus; private set => SetProperty(ref _mnStatus, value); }
    private string _mnResultH = ""; public string MnResultH { get => _mnResultH; private set => SetProperty(ref _mnResultH, value); }
    private bool _canSaveMn; public bool CanSaveMn { get => _canSaveMn; private set => SetProperty(ref _canSaveMn, value); }
    private LevelingMethodsCalculator.MethodResult? _lastMn;

    // hydro
    private string _mnHydroRa = ""; public string MnHydroRa { get => _mnHydroRa; set => SetProperty(ref _mnHydroRa, value); }
    private string _mnHydroRb = ""; public string MnHydroRb { get => _mnHydroRb; set => SetProperty(ref _mnHydroRb, value); }
    private string _mnHydroDt = ""; public string MnHydroDt { get => _mnHydroDt; set => SetProperty(ref _mnHydroDt, value); }
    private string _mnHydroL = ""; public string MnHydroL { get => _mnHydroL; set => SetProperty(ref _mnHydroL, value); }

    // baro
    private string _mnBaroPa = ""; public string MnBaroPa { get => _mnBaroPa; set => SetProperty(ref _mnBaroPa, value); }
    private string _mnBaroPb = ""; public string MnBaroPb { get => _mnBaroPb; set => SetProperty(ref _mnBaroPb, value); }
    private string _mnBaroT = "15"; public string MnBaroT { get => _mnBaroT; set => SetProperty(ref _mnBaroT, value); }

    // gnss
    private string _mnGnssHEll = ""; public string MnGnssHEll { get => _mnGnssHEll; set => SetProperty(ref _mnGnssHEll, value); }
    private string _mnGnssX = ""; public string MnGnssX { get => _mnGnssX; set => SetProperty(ref _mnGnssX, value); }
    private string _mnGnssY = ""; public string MnGnssY { get => _mnGnssY; set => SetProperty(ref _mnGnssY, value); }
    private string _mnGnssEpsg = "2178"; public string MnGnssEpsg { get => _mnGnssEpsg; set => SetProperty(ref _mnGnssEpsg, value); }
    private static readonly string[] MnGnssTargetKeys = ["PL-EVRF2007-NH", "PL-KRON86-NH"];
    public IReadOnlyList<string> MnGnssTargetOptions => MnGnssTargetKeys;
    private string _mnGnssTarget = "PL-EVRF2007-NH";
    public string MnGnssTarget { get => _mnGnssTarget; set => SetProperty(ref _mnGnssTarget, value); }
    private string _mnGnssHEllB = ""; public string MnGnssHEllB { get => _mnGnssHEllB; set => SetProperty(ref _mnGnssHEllB, value); }
    private string _mnGnssXb = ""; public string MnGnssXb { get => _mnGnssXb; set => SetProperty(ref _mnGnssXb, value); }
    private string _mnGnssYb = ""; public string MnGnssYb { get => _mnGnssYb; set => SetProperty(ref _mnGnssYb, value); }
    private bool _mnGnssDifferential; public bool MnGnssDifferential { get => _mnGnssDifferential; set => SetProperty(ref _mnGnssDifferential, value); }

    // laser
    private string _mnLaserPlane = ""; public string MnLaserPlane { get => _mnLaserPlane; set => SetProperty(ref _mnLaserPlane, value); }
    private string _mnLaserReading = ""; public string MnLaserReading { get => _mnLaserReading; set => SetProperty(ref _mnLaserReading, value); }
    private bool _mnLaserInverted; public bool MnLaserInverted { get => _mnLaserInverted; set => SetProperty(ref _mnLaserInverted, value); }

    // foto / DEM — siatka wklejana jako CSV x,y,h lub próbka z ręcznych XY + siatka demo
    private string _mnFotoX = ""; public string MnFotoX { get => _mnFotoX; set => SetProperty(ref _mnFotoX, value); }
    private string _mnFotoY = ""; public string MnFotoY { get => _mnFotoY; set => SetProperty(ref _mnFotoY, value); }
    private string _mnFotoOriginX = "0"; public string MnFotoOriginX { get => _mnFotoOriginX; set => SetProperty(ref _mnFotoOriginX, value); }
    private string _mnFotoOriginY = "0"; public string MnFotoOriginY { get => _mnFotoOriginY; set => SetProperty(ref _mnFotoOriginY, value); }
    private string _mnFotoCell = "1"; public string MnFotoCell { get => _mnFotoCell; set => SetProperty(ref _mnFotoCell, value); }
    private string _mnFotoGridCsv = ""; public string MnFotoGridCsv { get => _mnFotoGridCsv; set => SetProperty(ref _mnFotoGridCsv, value); }
    private string _mnFotoLabel = "DTM"; public string MnFotoLabel { get => _mnFotoLabel; set => SetProperty(ref _mnFotoLabel, value); }
    public ObservableCollection<LevelingDemPointRow> MnFotoPoints { get; } = [];

    // reciprocal
    private string _mnRecIa = "1.500"; public string MnRecIa { get => _mnRecIa; set => SetProperty(ref _mnRecIa, value); }
    private string _mnRecIb = "1.500"; public string MnRecIb { get => _mnRecIb; set => SetProperty(ref _mnRecIb, value); }
    private string _mnRecAb = ""; public string MnRecAb { get => _mnRecAb; set => SetProperty(ref _mnRecAb, value); }
    private string _mnRecBa = ""; public string MnRecBa { get => _mnRecBa; set => SetProperty(ref _mnRecBa, value); }
    private string _mnRecAb2 = ""; public string MnRecAb2 { get => _mnRecAb2; set => SetProperty(ref _mnRecAb2, value); }
    private string _mnRecBa2 = ""; public string MnRecBa2 { get => _mnRecBa2; set => SetProperty(ref _mnRecBa2, value); }
    private string _mnRecDist = ""; public string MnRecDist { get => _mnRecDist; set => SetProperty(ref _mnRecDist, value); }

    // diff
    private string _mnDiffHb = ""; public string MnDiffHb { get => _mnDiffHb; set => SetProperty(ref _mnDiffHb, value); }

    // trig (inline tach height)
    private string _mnTrigS = ""; public string MnTrigS { get => _mnTrigS; set => SetProperty(ref _mnTrigS, value); }
    private string _mnTrigZenith = ""; public string MnTrigZenith { get => _mnTrigZenith; set => SetProperty(ref _mnTrigZenith, value); }
    private string _mnTrigAz = "0"; public string MnTrigAz { get => _mnTrigAz; set => SetProperty(ref _mnTrigAz, value); }
    private string _mnTrigI = "1.5"; public string MnTrigI { get => _mnTrigI; set => SetProperty(ref _mnTrigI, value); }
    private string _mnTrigT = "0"; public string MnTrigT { get => _mnTrigT; set => SetProperty(ref _mnTrigT, value); }
    private string _mnTrigSx = "0"; public string MnTrigSx { get => _mnTrigSx; set => SetProperty(ref _mnTrigSx, value); }
    private string _mnTrigSy = "0"; public string MnTrigSy { get => _mnTrigSy; set => SetProperty(ref _mnTrigSy, value); }

    public ObservableCollection<LevelingErrorFlagRow> SiecErrorFlags { get; } = [];
    public ObservableCollection<string> MnResultLines { get; } = [];

    // ── Window chrome: Metody niwelacji ──────────────────────────────────────
    private bool _isMetodyNiwelacjiWindowOpen;
    public bool IsMetodyNiwelacjiWindowOpen
    {
        get => _isMetodyNiwelacjiWindowOpen;
        private set
        {
            if (!SetProperty(ref _isMetodyNiwelacjiWindowOpen, value)) return;
            OnPropertyChanged(nameof(IsMetodyNiwelacjiWindowVisible));
            OnPropertyChanged(nameof(IsMetodyNiwelacjiTaskbarVisible));
        }
    }
    public bool IsMetodyNiwelacjiWindowVisible =>
        IsMetodyNiwelacjiWindowOpen && !IsMetodyNiwelacjiWindowMinimized;
    public bool IsMetodyNiwelacjiTaskbarVisible =>
        IsMetodyNiwelacjiWindowOpen && IsMetodyNiwelacjiWindowMinimized;
    private bool _isMetodyNiwelacjiWindowMinimized;
    public bool IsMetodyNiwelacjiWindowMinimized
    {
        get => _isMetodyNiwelacjiWindowMinimized;
        set
        {
            if (!SetProperty(ref _isMetodyNiwelacjiWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsMetodyNiwelacjiWindowVisible));
            OnPropertyChanged(nameof(IsMetodyNiwelacjiTaskbarVisible));
        }
    }
    private bool _isMetodyNiwelacjiWindowMaximized;
    public bool IsMetodyNiwelacjiWindowMaximized
    {
        get => _isMetodyNiwelacjiWindowMaximized;
        set
        {
            if (!SetProperty(ref _isMetodyNiwelacjiWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsMetodyNiwelacjiResizeGripVisible));
        }
    }
    public bool IsMetodyNiwelacjiResizeGripVisible => !IsMetodyNiwelacjiWindowMaximized;
    public string MetodyNiwelacjiWindowTitle =>
        LocalizationService.Translate("Metody niwelacji (trygonometryczna…GNSS…laser…DSM)");

    public void OpenMetodyNiwelacjiWindow()
    {
        IsMetodyNiwelacjiWindowMinimized = false;
        IsMetodyNiwelacjiWindowMaximized = false;
        IsMetodyNiwelacjiWindowOpen = true;
        OnMetodyNiwelacjiOpened();
    }
    public void CloseMetodyNiwelacjiWindow()
    {
        IsMetodyNiwelacjiWindowOpen = false;
        IsMetodyNiwelacjiWindowMinimized = false;
        IsMetodyNiwelacjiWindowMaximized = false;
    }
    public void MinimizeMetodyNiwelacjiWindow()
    {
        if (!IsMetodyNiwelacjiWindowOpen) return;
        IsMetodyNiwelacjiWindowMinimized = true;
        IsMetodyNiwelacjiWindowMaximized = false;
    }
    public void RestoreMetodyNiwelacjiWindow()
    {
        if (!IsMetodyNiwelacjiWindowOpen) return;
        IsMetodyNiwelacjiWindowMinimized = false;
    }

    private void OnMetodyNiwelacjiOpened()
    {
        if (MnFotoPoints.Count == 0)
            MnFotoPoints.Add(new LevelingDemPointRow());
        OnPropertyChanged(nameof(MetodyNiwModeOptions));
        OnPropertyChanged(nameof(SelectedMetodyNiwMode));
        MnStatus = LocalizationService.Translate(
            "Metody poza ciągiem BS/FS: tachymetria H, hydro/baro, GNSS→EVRF/KRON, laser, DSM/DTM, wzajemna/rzeka, różnicowa. Oblicz → Zapisz H.");
        CanSaveMn = false;
    }

    public void AddMnFotoPoint() => MnFotoPoints.Add(new LevelingDemPointRow());
    public void RemoveMnFotoPoint(LevelingDemPointRow row) => MnFotoPoints.Remove(row);

    // ── Run geometryczna (rozszerzona) ───────────────────────────────────────
    public void RunLevelingExtended()
    {
        try
        {
            NivErrorFlags.Clear();
            LevelingMethodsCalculator.MethodResult? method = null;
            LevelingCalculator.Result? chain = null;
            List<LevelingCalculator.Sight>? sights = null;

            if (IsNivModeChain || IsNivModeTechnical)
            {
                if (!TryReadCoordinate(NivStartH, out double startH) || string.IsNullOrWhiteSpace(NivStartPoint))
                    throw new FormatException("Podaj punkt startowy i jego H.");
                sights = new List<LevelingCalculator.Sight>();
                foreach (LevelingSightRow row in LevelingSights)
                {
                    if (string.IsNullOrWhiteSpace(row.FromStation) || string.IsNullOrWhiteSpace(row.ToPoint))
                        continue;
                    if (!TryReadCoordinate(row.Backsight, out double bs) ||
                        !TryReadCoordinate(row.Foresight, out double fs) ||
                        !TryReadCoordinate(row.Distance, out double d))
                        throw new FormatException($"Odczyt {row.FromStation}→{row.ToPoint}: BS/FS/d.");
                    sights.Add(new LevelingCalculator.Sight(row.FromStation.Trim(), row.ToPoint.Trim(), bs, fs, d));
                }
                string? endPt = NivClosed ? NivEndPoint.Trim() : null;
                double? endH = null;
                if (NivClosed)
                {
                    if (!TryReadCoordinate(NivEndH, out double eh))
                        throw new FormatException("Ciąg zamknięty: podaj H końcową.");
                    endH = eh;
                }

                if (IsNivModeTechnical)
                {
                    double c = TryReadCoordinate(NivToleranceC, out double cv) ? cv : 20;
                    method = LevelingMethodsCalculator.Technical(
                        NivStartPoint.Trim(), startH, sights, endPt, endH, c);
                    chain = LevelingCalculator.Calculate(NivStartPoint.Trim(), startH, sights, endPt, endH);
                }
                else
                {
                    chain = LevelingCalculator.Calculate(NivStartPoint.Trim(), startH, sights, endPt, endH);
                    _lastLeveling = chain;
                    LevelingResultLines.Clear();
                    foreach (var h in chain.Value.Heights)
                        LevelingResultLines.Add(
                            $"{h.Point}: H={h.H:F4} m  v={h.Correction * 1000:F2} mm{(h.IsFixed ? " (stały)" : "")}");
                    NivProtocol = chain.Value.Protocol;
                    NivStatus = chain.Value.Summary;
                }
            }
            else if (IsNivModeForward)
            {
                if (!TryReadCoordinate(NivStartH, out double ha) || string.IsNullOrWhiteSpace(NivStartPoint))
                    throw new FormatException("Podaj punkt znany i H.");
                if (!TryReadCoordinate(NivInstrumentH, out double i) ||
                    !TryReadCoordinate(NivForwardReading, out double r) ||
                    string.IsNullOrWhiteSpace(NivForwardTarget))
                    throw new FormatException("Podaj i, odczyt i punkt docelowy.");
                method = LevelingMethodsCalculator.Forward(
                    NivStartPoint.Trim(), ha, i, NivForwardTarget.Trim(), r);
            }
            else if (IsNivModeCenter)
            {
                if (!TryReadCoordinate(NivStartH, out double ha) || string.IsNullOrWhiteSpace(NivStartPoint))
                    throw new FormatException("Podaj punkt A i H.");
                if (!TryReadCoordinate(NivCenterBs, out double bs) ||
                    !TryReadCoordinate(NivCenterFs, out double fs) ||
                    string.IsNullOrWhiteSpace(NivCenterTarget))
                    throw new FormatException("Podaj BS, FS i punkt B.");
                double? da = TryReadCoordinate(NivCenterDistA, out double dava) ? dava : null;
                double? db = TryReadCoordinate(NivCenterDistB, out double davb) ? davb : null;
                method = LevelingMethodsCalculator.FromCenter(
                    NivStartPoint.Trim(), ha, NivCenterTarget.Trim(), bs, fs, da, db);
            }
            else if (IsNivModePrecise)
            {
                if (!TryReadCoordinate(NivStartH, out double ha) || string.IsNullOrWhiteSpace(NivStartPoint))
                    throw new FormatException("Podaj punkt startowy i H.");
                if (!TryReadCoordinate(NivPreciseDhFwd, out double df) ||
                    !TryReadCoordinate(NivPreciseDhBack, out double db) ||
                    !TryReadCoordinate(NivPreciseDist, out double dist) ||
                    string.IsNullOrWhiteSpace(NivEndPoint))
                    throw new FormatException("Podaj ΔH tam/powrót, L i punkt końcowy.");
                double c = TryReadCoordinate(NivToleranceC, out double cv) ? cv : 4;
                method = LevelingMethodsCalculator.PreciseDoubleRun(
                    NivStartPoint.Trim(), ha, NivEndPoint.Trim(), df, db, dist, c);
            }
            else if (IsNivModeSurface)
            {
                if (!TryReadCoordinate(NivStartH, out double ha) || string.IsNullOrWhiteSpace(NivStartPoint))
                    throw new FormatException("Podaj punkt znany i H.");
                if (!TryReadCoordinate(NivSurfaceBs, out double bs))
                    throw new FormatException("Podaj BS.");
                var fsList = new List<LevelingMethodsCalculator.SurfaceSight>();
                foreach (var row in NivSurfaceSights)
                {
                    if (string.IsNullOrWhiteSpace(row.Point)) continue;
                    if (!TryReadCoordinate(row.Foresight, out double fs))
                        throw new FormatException($"FS {row.Point}.");
                    double? d = TryReadCoordinate(row.Distance, out double dv) ? dv : null;
                    fsList.Add(new LevelingMethodsCalculator.SurfaceSight(row.Point.Trim(), fs, d));
                }
                method = LevelingMethodsCalculator.Surface(
                    NivStartPoint.Trim(), ha, bs, NivSurfaceStation.Trim(), fsList);
            }

            if (method is not null)
            {
                ApplyMethodToNivUi(method.Value);
                // Synthesize chain for diagnostics when possible
                if (chain is null && IsNivModeCenter && sights is null)
                {
                    // no chain diagnostics
                }
            }

            if (chain is not null && sights is not null)
            {
                _lastLeveling = chain;
                var diag = LevelingErrorDiagnostics.DiagnoseChain(chain.Value, sights);
                ApplyNivErrorFlags(diag);
                if (method is null)
                {
                    // already filled for chain mode
                }
                else
                {
                    NivProtocol = method.Value.Protocol + "\n" + diag.Protocol;
                    NivStatus = method.Value.Summary + " | " + diag.Summary;
                }
                if (IsNivModeChain)
                {
                    NivProtocol = chain.Value.Protocol + "\n" + diag.Protocol;
                    NivStatus = chain.Value.Summary + " | " + diag.Summary;
                }
            }
            else if (method is not null)
            {
                NivProtocol = method.Value.Protocol;
                NivStatus = method.Value.Summary;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            _lastLeveling = null;
            LevelingResultLines.Clear();
            NivErrorFlags.Clear();
            NivStatus = ex.Message;
        }
    }

    private void ApplyMethodToNivUi(LevelingMethodsCalculator.MethodResult method)
    {
        LevelingResultLines.Clear();
        foreach (var h in method.Heights)
            LevelingResultLines.Add($"{h.Point}: H={h.H:F4} m{(string.IsNullOrEmpty(h.Note) ? "" : "  (" + h.Note + ")")}");

        // Build synthetic leveling result for SaveLevelingHeights reuse
        var heights = method.Heights
            .Select((h, i) => new LevelingCalculator.StationHeight(h.Point, h.H, 0, i == 0))
            .ToList();
        _lastLeveling = new LevelingCalculator.Result(
            heights, method.DeltaH ?? 0, 0, 0, 0, method.Summary, method.Protocol);
    }

    private static readonly IBrush GrossBrush = new SolidColorBrush(Color.Parse("#E74C3C"));
    private static readonly IBrush SystematicBrush = new SolidColorBrush(Color.Parse("#F1C40F"));

    private void ApplyNivErrorFlags(LevelingErrorDiagnostics.Report diag)
    {
        NivErrorFlags.Clear();
        foreach (var f in diag.Flags)
        {
            bool gross = f.Severity == LevelingErrorDiagnostics.Severity.Gross;
            NivErrorFlags.Add(new LevelingErrorFlagRow
            {
                Color = gross ? "CZERWONY" : "ŻÓŁTY",
                Brush = gross ? GrossBrush : SystematicBrush,
                Scope = f.Scope,
                Label = f.Label,
                Test = f.TestName,
                Message = f.Message + (f.ConfidenceHigh ? "" : " [heurystyka]")
            });
        }
    }

    // ── Run metody ───────────────────────────────────────────────────────────
    public void RunMetodyNiwelacji()
    {
        try
        {
            LevelingMethodsCalculator.MethodResult result;
            if (IsMnTrig)
            {
                if (!TryReadCoordinate(MnHa, out double sh) ||
                    !TryReadCoordinate(MnTrigSx, out double sx) ||
                    !TryReadCoordinate(MnTrigSy, out double sy) ||
                    !TryReadCoordinate(MnTrigS, out double s) ||
                    !TryReadCoordinate(MnTrigZenith, out double z) ||
                    !TryReadCoordinate(MnTrigAz, out double az) ||
                    !TryReadCoordinate(MnTrigI, out double i) ||
                    !TryReadCoordinate(MnTrigT, out double t))
                    throw new FormatException("Podaj stanowisko XYH, S, z, Az, i, t.");
                var tach = TacheometryCalculator.Reduce(
                    sx, sy, sh, s,
                    IntersectionCalculator.ToRadians(z, UseGons),
                    IntersectionCalculator.ToRadians(az, UseGons),
                    i, t);
                result = new LevelingMethodsCalculator.MethodResult(
                    [
                        new LevelingMethodsCalculator.HeightPoint(MnPointA.Trim(), sh, "stanowisko"),
                        new LevelingMethodsCalculator.HeightPoint(MnPointB.Trim(), tach.TargetH, "tachymetria")
                    ],
                    tach.HeightDifference,
                    "Trygonometryczna",
                    tach.Summary,
                    tach.Summary + $"\nX={tach.TargetX:F3} Y={tach.TargetY:F3} H={tach.TargetH:F4}");
            }
            else if (IsMnHydro)
            {
                if (!TryReadCoordinate(MnHa, out double ha) ||
                    !TryReadCoordinate(MnHydroRa, out double ra) ||
                    !TryReadCoordinate(MnHydroRb, out double rb))
                    throw new FormatException("Podaj H_A oraz odczyty hydrostatyczne.");
                double? dt = TryReadCoordinate(MnHydroDt, out double dtv) ? dtv : null;
                double? l = TryReadCoordinate(MnHydroL, out double lv) ? lv : null;
                result = LevelingMethodsCalculator.Hydrostatic(
                    MnPointA.Trim(), ha, MnPointB.Trim(), ra, rb, dt, l);
            }
            else if (IsMnBaro)
            {
                if (!TryReadCoordinate(MnHa, out double ha) ||
                    !TryReadCoordinate(MnBaroPa, out double pa) ||
                    !TryReadCoordinate(MnBaroPb, out double pb))
                    throw new FormatException("Podaj H_A oraz ciśnienia P_A, P_B.");
                double t = TryReadCoordinate(MnBaroT, out double tv) ? tv : 15;
                result = LevelingMethodsCalculator.Barometric(
                    MnPointA.Trim(), ha, MnPointB.Trim(), pa, pb, t);
            }
            else if (IsMnGnss)
            {
                if (!TryReadCoordinate(MnGnssHEll, out double hell))
                    throw new FormatException("Podaj h elipsoidalną.");
                double? x = TryReadCoordinate(MnGnssX, out double xv) ? xv : null;
                double? y = TryReadCoordinate(MnGnssY, out double yv) ? yv : null;
                int? epsg = int.TryParse(MnGnssEpsg.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int e)
                    ? e : null;
                string target = string.IsNullOrWhiteSpace(MnGnssTarget)
                    ? HeightSystemConversionService.PlEvrf2007
                    : MnGnssTarget.Trim();
                if (MnGnssDifferential)
                {
                    if (!TryReadCoordinate(MnGnssHEllB, out double hellB))
                        throw new FormatException("Podaj h elipsoidalną punktu B.");
                    double? xb = TryReadCoordinate(MnGnssXb, out double xbv) ? xbv : null;
                    double? yb = TryReadCoordinate(MnGnssYb, out double ybv) ? ybv : null;
                    result = LevelingMethodsCalculator.GnssDifferential(
                        MnPointA.Trim(), hell, MnPointB.Trim(), hellB,
                        x, y, epsg, xb, yb, epsg, target);
                }
                else
                {
                    result = LevelingMethodsCalculator.GnssSatellite(
                        MnPointA.Trim(), hell, x, y, epsg, target);
                }
            }
            else if (IsMnLaser)
            {
                if (!TryReadCoordinate(MnLaserPlane, out double plane) ||
                    !TryReadCoordinate(MnLaserReading, out double reading))
                    throw new FormatException("Podaj H płaszczyzny lasera i odczyt.");
                result = LevelingMethodsCalculator.LaserPlane(
                    MnPointA.Trim(), plane, MnPointB.Trim(), reading, MnLaserInverted);
            }
            else if (IsMnFoto)
            {
                var grid = BuildFotoGridFromCsv();
                var pts = new List<(string, double, double)>();
                foreach (var row in MnFotoPoints)
                {
                    if (string.IsNullOrWhiteSpace(row.Point)) continue;
                    if (!TryReadCoordinate(row.X, out double x) || !TryReadCoordinate(row.Y, out double y))
                        throw new FormatException($"Punkt {row.Point}: podaj X/Y.");
                    pts.Add((row.Point.Trim(), x, y));
                }
                if (pts.Count == 0)
                {
                    if (!TryReadCoordinate(MnFotoX, out double x) || !TryReadCoordinate(MnFotoY, out double y) ||
                        string.IsNullOrWhiteSpace(MnPointA))
                        throw new FormatException("Podaj punkt + XY albo listę punktów DEM.");
                    result = LevelingMethodsCalculator.FromDemSample(
                        MnPointA.Trim(), x, y, grid, MnFotoLabel.Trim());
                }
                else
                {
                    result = LevelingMethodsCalculator.FromDemSamples(pts, grid, MnFotoLabel.Trim());
                }
            }
            else if (IsMnReciprocal)
            {
                if (!TryReadCoordinate(MnHa, out double ha) ||
                    !TryReadCoordinate(MnRecIa, out double ia) ||
                    !TryReadCoordinate(MnRecIb, out double ib) ||
                    !TryReadCoordinate(MnRecAb, out double ab) ||
                    !TryReadCoordinate(MnRecBa, out double ba))
                    throw new FormatException("Podaj H_A, i_A, i_B oraz odczyty wzajemne.");
                double? ab2 = TryReadCoordinate(MnRecAb2, out double ab2v) ? ab2v : null;
                double? ba2 = TryReadCoordinate(MnRecBa2, out double ba2v) ? ba2v : null;
                double? dist = TryReadCoordinate(MnRecDist, out double dv) ? dv : null;
                result = LevelingMethodsCalculator.ReciprocalObstacle(
                    MnPointA.Trim(), ha, ia, MnPointB.Trim(), ib, ab, ba, dist, ab2, ba2);
            }
            else // diff
            {
                if (!TryReadCoordinate(MnHa, out double ha) || !TryReadCoordinate(MnDiffHb, out double hb))
                    throw new FormatException("Podaj H_A i H_B.");
                result = LevelingMethodsCalculator.Differential(
                    MnPointA.Trim(), ha, MnPointB.Trim(), hb);
            }

            _lastMn = result;
            MnProtocol = result.Protocol;
            MnStatus = result.Summary;
            MnResultLines.Clear();
            foreach (var h in result.Heights)
            {
                MnResultLines.Add($"{h.Point}: H={h.H:F4} m{(string.IsNullOrEmpty(h.Note) ? "" : " (" + h.Note + ")")}");
                MnResultH = Fmt(h.H);
            }
            CanSaveMn = true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            _lastMn = null;
            CanSaveMn = false;
            MnResultLines.Clear();
            MnResultH = "";
            MnStatus = ex.Message;
        }
    }

    public void SaveMetodyNiwelacji()
    {
        if (_lastMn is null || !CanSaveMn) return;
        int added = 0, updated = 0;
        foreach (var h in _lastMn.Value.Heights)
        {
            string hs = h.H.ToString("R", CultureInfo.InvariantCulture);
            int idx = -1;
            for (int i = 0; i < Points.Count; i++)
            {
                if (string.Equals(Points[i].Number, h.Point, StringComparison.Ordinal)) { idx = i; break; }
            }
            if (idx >= 0)
            {
                var old = Points[idx];
                Points[idx] = old with { H = hs };
                updated++;
            }
            else
            {
                Points.Add(new SurveyPoint(h.Point, "0", "0", hs, "NIW"));
                added++;
            }
        }
        if (!SavePoints(CreateOperationHistoryEntry("Metody niwelacji", MnStatus, new { Added = added, Updated = updated })))
        {
            MnStatus = LocalizationService.Translate("Zapis nieudany.");
            return;
        }
        MnStatus = LocalizationService.TranslateFormat(
            "Zapisano wysokości: +{0} nowych, {1} zaktualizowanych.", added, updated);
        CanSaveMn = false;
        RefreshPointCoordinateDisplays();
    }

    HeightGrid BuildFotoGridFromCsv()
    {
        if (!TryReadCoordinate(MnFotoOriginX, out double ox) ||
            !TryReadCoordinate(MnFotoOriginY, out double oy) ||
            !TryReadCoordinate(MnFotoCell, out double cell) || !(cell > 0))
            throw new FormatException("Podaj origin X/Y i cell size siatki DEM.");

        // CSV: rows of comma/space separated heights; empty = hole
        string csv = MnFotoGridCsv?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(csv))
        {
            // Demo 3×3 plane sloping
            var demo = new double[3, 3];
            var has = new bool[3, 3];
            for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
            {
                demo[r, c] = 100 + 0.5 * c + 0.2 * r;
                has[r, c] = true;
            }
            return new HeightGrid
            {
                OriginX = ox, OriginY = oy, CellSize = cell,
                Columns = 3, Rows = 3, Values = demo, HasValue = has,
                MinH = 100, MaxH = 101.4, Source = "demo-plane"
            };
        }

        var lines = csv.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int rows = lines.Length;
        var parsed = new List<double?[]>();
        int cols = 0;
        foreach (string line in lines)
        {
            string[] parts = line.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            cols = Math.Max(cols, parts.Length);
            var row = new double?[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] is "-" or "." or "")
                    row[i] = null;
                else if (TryReadCoordinate(parts[i], out double v))
                    row[i] = v;
                else
                    throw new FormatException($"DEM CSV: nieprawidłowa wartość '{parts[i]}'.");
            }
            parsed.Add(row);
        }
        if (cols < 2 || rows < 2)
            throw new FormatException("Siatka DEM wymaga co najmniej 2×2 wartości.");

        var values = new double[rows, cols];
        var hasVal = new bool[rows, cols];
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (c < parsed[r].Length && parsed[r][c] is double v)
                {
                    values[r, c] = v;
                    hasVal[r, c] = true;
                    if (v < min) min = v;
                    if (v > max) max = v;
                }
            }
        }
        return new HeightGrid
        {
            OriginX = ox, OriginY = oy, CellSize = cell,
            Columns = cols, Rows = rows, Values = values, HasValue = hasVal,
            MinH = double.IsFinite(min) ? min : 0,
            MaxH = double.IsFinite(max) ? max : 0,
            Source = "csv-paste"
        };
    }

    public void ApplySiecErrorDiagnostics(LevelingNetworkAdjuster.Result network)
    {
        var diag = LevelingErrorDiagnostics.DiagnoseNetwork(network);
        SiecErrorFlags.Clear();
        foreach (var f in diag.Flags)
        {
            bool gross = f.Severity == LevelingErrorDiagnostics.Severity.Gross;
            SiecErrorFlags.Add(new LevelingErrorFlagRow
            {
                Color = gross ? "CZERWONY" : "ŻÓŁTY",
                Brush = gross ? GrossBrush : SystematicBrush,
                Scope = f.Scope,
                Label = f.Label,
                Test = f.TestName,
                Message = f.Message + (f.ConfidenceHigh ? "" : " [heurystyka]")
            });
        }
        SiecProtocol = network.Protocol + "\n" + diag.Protocol;
        SiecStatus = network.Summary + " | " + diag.Summary;
    }
}
