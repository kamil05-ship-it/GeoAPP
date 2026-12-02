using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models;
using GeoAPP.Services;

namespace GeoAPP.ViewModels;

public partial class ObliczeniaViewModel
{
    // ── Domiar ───────────────────────────────────────────────────────────────
    private static readonly string[] DomiarModeKeys =
    [
        "Ortogonalny (l, d)",
        "Liniowy (wzdłuż A→B)",
        "Biegunowy pełny",
        "Biegunowy skrócony",
        "Biegunowy z wysokością",
        "Ortogonalny — łańcuch"
    ];
    private static readonly string[] DomiarSideKeys = ["Lewa (względem A→B)", "Prawa (względem A→B)"];
    public IReadOnlyList<string> DomiarModeOptions => DomiarModeKeys.Select(LocalizationService.Translate).ToArray();
    public IReadOnlyList<string> DomiarSideOptions => DomiarSideKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedDomiarMode = DomiarModeKeys[0];
    public string SelectedDomiarMode
    {
        get => LocalizationService.Translate(_selectedDomiarMode);
        set
        {
            string key = DomiarModeKeys.FirstOrDefault(m => m == value || LocalizationService.Translate(m) == value) ?? DomiarModeKeys[0];
            if (SetProperty(ref _selectedDomiarMode, key))
            {
                OnPropertyChanged(nameof(IsDomiarOrthogonal));
                OnPropertyChanged(nameof(IsDomiarLinear));
                OnPropertyChanged(nameof(IsDomiarPolarFull));
                OnPropertyChanged(nameof(IsDomiarPolarShort));
                OnPropertyChanged(nameof(IsDomiarPolarHeight));
                OnPropertyChanged(nameof(IsDomiarChain));
                OnPropertyChanged(nameof(IsDomiarNeedsBaseAB));
                OnPropertyChanged(nameof(IsDomiarPolarAny));
                RecalculateDomiar();
            }
        }
    }
    public bool IsDomiarOrthogonal => _selectedDomiarMode == DomiarModeKeys[0];
    public bool IsDomiarLinear => _selectedDomiarMode == DomiarModeKeys[1];
    public bool IsDomiarPolarFull => _selectedDomiarMode == DomiarModeKeys[2];
    public bool IsDomiarPolarShort => _selectedDomiarMode == DomiarModeKeys[3];
    public bool IsDomiarPolarHeight => _selectedDomiarMode == DomiarModeKeys[4];
    public bool IsDomiarChain => _selectedDomiarMode == DomiarModeKeys[5];
    public bool IsDomiarNeedsBaseAB => IsDomiarOrthogonal || IsDomiarLinear || IsDomiarChain || IsDomiarPolarFull || IsDomiarPolarHeight;
    public bool IsDomiarPolarAny => IsDomiarPolarFull || IsDomiarPolarShort || IsDomiarPolarHeight;
    private string _selectedDomiarSide = DomiarSideKeys[0];
    public string SelectedDomiarSide
    {
        get => LocalizationService.Translate(_selectedDomiarSide);
        set
        {
            string key = DomiarSideKeys.FirstOrDefault(s => s == value || LocalizationService.Translate(s) == value) ?? DomiarSideKeys[0];
            if (SetProperty(ref _selectedDomiarSide, key)) RecalculateDomiar();
        }
    }
    private string? _domiarPointA; public string? DomiarPointA { get => _domiarPointA; set { if (SetProperty(ref _domiarPointA, value)) { ApplyPointXYH(value, (x, y, h) => { DomiarAx = x; DomiarAy = y; if (!string.IsNullOrEmpty(h)) DomiarStationH = h; }); RecalculateDomiar(); } } }
    private string? _domiarPointB; public string? DomiarPointB { get => _domiarPointB; set { if (SetProperty(ref _domiarPointB, value)) { ApplyPointXY(value, (x, y) => { DomiarBx = x; DomiarBy = y; }); RecalculateDomiar(); } } }
    private string _domiarAx = ""; public string DomiarAx { get => _domiarAx; set { if (SetProperty(ref _domiarAx, value)) RecalculateDomiar(); } }
    private string _domiarAy = ""; public string DomiarAy { get => _domiarAy; set { if (SetProperty(ref _domiarAy, value)) RecalculateDomiar(); } }
    private string _domiarBx = ""; public string DomiarBx { get => _domiarBx; set { if (SetProperty(ref _domiarBx, value)) RecalculateDomiar(); } }
    private string _domiarBy = ""; public string DomiarBy { get => _domiarBy; set { if (SetProperty(ref _domiarBy, value)) RecalculateDomiar(); } }
    private string _domiarStation = ""; public string DomiarStation { get => _domiarStation; set { if (SetProperty(ref _domiarStation, value)) RecalculateDomiar(); } }
    private string _domiarOffset = ""; public string DomiarOffset { get => _domiarOffset; set { if (SetProperty(ref _domiarOffset, value)) RecalculateDomiar(); } }
    private string _domiarDistance = ""; public string DomiarDistance { get => _domiarDistance; set { if (SetProperty(ref _domiarDistance, value)) RecalculateDomiar(); } }
    private string _domiarAngle = ""; public string DomiarAngle { get => _domiarAngle; set { if (SetProperty(ref _domiarAngle, value)) RecalculateDomiar(); } }
    private string _domiarAzimuth = ""; public string DomiarAzimuth { get => _domiarAzimuth; set { if (SetProperty(ref _domiarAzimuth, value)) RecalculateDomiar(); } }
    private string _domiarSlope = ""; public string DomiarSlope { get => _domiarSlope; set { if (SetProperty(ref _domiarSlope, value)) RecalculateDomiar(); } }
    private string _domiarZenith = ""; public string DomiarZenith { get => _domiarZenith; set { if (SetProperty(ref _domiarZenith, value)) RecalculateDomiar(); } }
    private string _domiarStationH = ""; public string DomiarStationH { get => _domiarStationH; set { if (SetProperty(ref _domiarStationH, value)) RecalculateDomiar(); } }
    private string _domiarInstrumentH = "1.550"; public string DomiarInstrumentH { get => _domiarInstrumentH; set { if (SetProperty(ref _domiarInstrumentH, value)) RecalculateDomiar(); } }
    private string _domiarTargetH = "0"; public string DomiarTargetH { get => _domiarTargetH; set { if (SetProperty(ref _domiarTargetH, value)) RecalculateDomiar(); } }
    private string _domiarDeltaH = ""; public string DomiarDeltaH { get => _domiarDeltaH; set { if (SetProperty(ref _domiarDeltaH, value)) RecalculateDomiar(); } }
    private string _domiarChainShots = ""; public string DomiarChainShots { get => _domiarChainShots; set { if (SetProperty(ref _domiarChainShots, value)) RecalculateDomiar(); } }
    private bool _domiarChainIncremental;
    /// <summary>true = Δl przyrostowe (WinKalk); false = l absolutne od A.</summary>
    public bool DomiarChainIncremental
    {
        get => _domiarChainIncremental;
        set { if (SetProperty(ref _domiarChainIncremental, value)) RecalculateDomiar(); }
    }
    private string _domiarResultNumber = ""; public string DomiarResultNumber { get => _domiarResultNumber; set => SetProperty(ref _domiarResultNumber, value); }
    private string _domiarResultCode = "DOMIAR"; public string DomiarResultCode { get => _domiarResultCode; set => SetProperty(ref _domiarResultCode, value); }
    private string _domiarResultH = ""; public string DomiarResultH { get => _domiarResultH; set => SetProperty(ref _domiarResultH, value); }
    private string _domiarResultX = ""; public string DomiarResultX { get => _domiarResultX; private set => SetProperty(ref _domiarResultX, value); }
    private string _domiarResultY = ""; public string DomiarResultY { get => _domiarResultY; private set => SetProperty(ref _domiarResultY, value); }
    private string _domiarStatus = ""; public string DomiarStatus { get => _domiarStatus; private set => SetProperty(ref _domiarStatus, value); }
    private bool _canSaveDomiar; public bool CanSaveDomiar { get => _canSaveDomiar; private set => SetProperty(ref _canSaveDomiar, value); }
    public ObservableCollection<string> DomiarChainResultLines { get; } = [];

    private void OnDomiarOpened()
    {
        DomiarResultNumber = GetNextAvailablePointNumber();
        DomiarResultCode = "DOMIAR";
        OnPropertyChanged(nameof(CalcPointChoices));
        RecalculateDomiar();
    }

    private void RecalculateDomiar()
    {
        try
        {
            DomiarChainResultLines.Clear();
            double ax = 0, ay = 0, bx = 0, by = 0;
            bool needsAb = IsDomiarOrthogonal || IsDomiarLinear || IsDomiarChain || IsDomiarPolarFull || IsDomiarPolarHeight;
            if (needsAb)
            {
                if (!TryReadCoordinate(DomiarAx, out ax) || !TryReadCoordinate(DomiarAy, out ay) ||
                    !TryReadCoordinate(DomiarBx, out bx) || !TryReadCoordinate(DomiarBy, out by))
                {
                    DomiarResultX = DomiarResultY = ""; CanSaveDomiar = false;
                    DomiarStatus = LocalizationService.Translate(
                        IsDomiarPolarAny
                            ? "Podaj stanowisko (A) i punkt orientujący (B)."
                            : "Podaj punkty A i B (lub ich X/Y).");
                    return;
                }
            }

            if (IsDomiarOrthogonal)
            {
                if (!TryReadCoordinate(DomiarStation, out double l) || !TryReadCoordinate(DomiarOffset, out double d))
                    throw new FormatException(LocalizationService.Translate("Podaj odciętą l i rzędną d."));
                var side = _selectedDomiarSide.StartsWith("Prawa", StringComparison.Ordinal)
                    ? DomiarCalculator.OffsetSide.Right : DomiarCalculator.OffsetSide.Left;
                var r = DomiarCalculator.Orthogonal(ax, ay, bx, by, l, d, side);
                DomiarResultX = Fmt(r.X); DomiarResultY = Fmt(r.Y);
                CanSaveDomiar = true; DomiarStatus = r.Summary;
                return;
            }

            if (IsDomiarLinear)
            {
                if (!TryReadCoordinate(DomiarDistance, out double s))
                    throw new FormatException(LocalizationService.Translate("Podaj odległość wzdłuż A→B."));
                var r = DomiarCalculator.Linear(ax, ay, bx, by, s);
                DomiarResultX = Fmt(r.X); DomiarResultY = Fmt(r.Y);
                CanSaveDomiar = true; DomiarStatus = r.Summary;
                return;
            }

            if (IsDomiarChain)
            {
                var shots = ParseDomiarChainShots(DomiarChainShots);
                if (shots.Count == 0)
                    throw new FormatException(LocalizationService.Translate(
                        "Podaj łańcuch: wiersze „l;d;L|P” (odcięta;rzędna;strona)."));
                DomiarCalculator.Result[] results = DomiarChainIncremental
                    ? DomiarCalculator.OrthogonalChainIncremental(ax, ay, bx, by, shots)
                    : DomiarCalculator.OrthogonalChain(ax, ay, bx, by, shots);
                for (int i = 0; i < results.Length; i++)
                    DomiarChainResultLines.Add($"{i + 1}: X={Fmt(results[i].X)} Y={Fmt(results[i].Y)} — {results[i].Summary}");
                DomiarResultX = Fmt(results[^1].X); DomiarResultY = Fmt(results[^1].Y);
                CanSaveDomiar = true;
                DomiarStatus = LocalizationService.TranslateFormat(
                    DomiarChainIncremental
                        ? "Łańcuch przyrostowy (Δl) — {0} punktów (zapisze ostatni; pozostałe w podglądzie)."
                        : "Łańcuch ortogonalny — {0} punktów (zapisze ostatni; pozostałe w podglądzie).",
                    results.Length.ToString(CultureInfo.InvariantCulture));
                return;
            }

            // Biegunowe
            if (!TryReadCoordinate(DomiarAx, out ax) || !TryReadCoordinate(DomiarAy, out ay))
            {
                DomiarResultX = DomiarResultY = ""; CanSaveDomiar = false;
                DomiarStatus = LocalizationService.Translate("Podaj współrzędne stanowiska (A).");
                return;
            }

            double horizDist;
            if (TryReadCoordinate(DomiarSlope, out double slope) && TryReadCoordinate(DomiarZenith, out double zenithVal))
            {
                double zenithRad = IntersectionCalculator.ToRadians(zenithVal, UseGons);
                horizDist = DomiarCalculator.SlopeToHorizontal(slope, zenithRad);
            }
            else if (!TryReadCoordinate(DomiarDistance, out horizDist))
            {
                throw new FormatException(LocalizationService.Translate(
                    "Podaj odległość poziomą d albo skośną + kąt zenitalny."));
            }

            DomiarCalculator.PolarResult pr;
            if (IsDomiarPolarShort)
            {
                if (!TryReadCoordinate(DomiarAzimuth, out double azVal))
                    throw new FormatException(LocalizationService.Translate("Podaj azymut na punkt."));
                double? dh = TryReadCoordinate(DomiarDeltaH, out double dhv) ? dhv : null;
                double? hs = TryReadCoordinate(DomiarStationH, out double hsv) ? hsv : null;
                pr = DomiarCalculator.PolarShort(
                    ax, ay,
                    IntersectionCalculator.ToRadians(azVal, UseGons),
                    horizDist, hs, dh);
            }
            else
            {
                // pełny / z wysokością — orientacja z A→B
                if (!TryReadCoordinate(DomiarBx, out bx) || !TryReadCoordinate(DomiarBy, out by))
                    throw new FormatException(LocalizationService.Translate("Podaj punkt orientujący B."));
                if (!TryReadCoordinate(DomiarAngle, out double angVal))
                    throw new FormatException(LocalizationService.Translate("Podaj kąt poziomy β od orientacji."));
                double orientAz = TraverseCalculator.AzimuthBetween(ax, ay, bx, by);
                double? zenith = null, iH = null, tH = null, sH = null;
                if (IsDomiarPolarHeight)
                {
                    if (!TryReadCoordinate(DomiarStationH, out double hs))
                        throw new FormatException(LocalizationService.Translate("Podaj wysokość stanowiska H."));
                    if (!TryReadCoordinate(DomiarInstrumentH, out double ih) ||
                        !TryReadCoordinate(DomiarTargetH, out double th))
                        throw new FormatException(LocalizationService.Translate("Podaj wysokości instrumentu i celu (i, t)."));
                    if (!TryReadCoordinate(DomiarZenith, out double zv))
                        throw new FormatException(LocalizationService.Translate("Podaj kąt zenitalny."));
                    sH = hs; iH = ih; tH = th;
                    zenith = IntersectionCalculator.ToRadians(zv, UseGons);
                    if (TryReadCoordinate(DomiarSlope, out double sl))
                        horizDist = DomiarCalculator.SlopeToHorizontal(sl, zenith.Value);
                }

                pr = DomiarCalculator.PolarFull(
                    ax, ay, orientAz,
                    IntersectionCalculator.ToRadians(angVal, UseGons),
                    horizDist, sH, iH, tH, zenith);
            }

            DomiarResultX = Fmt(pr.X); DomiarResultY = Fmt(pr.Y);
            if (pr.H is double computedH)
                DomiarResultH = Fmt(computedH);
            CanSaveDomiar = true; DomiarStatus = pr.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            DomiarResultX = DomiarResultY = ""; CanSaveDomiar = false; DomiarStatus = ex.Message;
        }
    }

    private List<(double StationAlong, double Offset, DomiarCalculator.OffsetSide Side)> ParseDomiarChainShots(string text)
    {
        var list = new List<(double, double, DomiarCalculator.OffsetSide)>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        foreach (string rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            string[] parts = line.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            if (!TryReadCoordinate(parts[0], out double l) || !TryReadCoordinate(parts[1], out double d))
                continue;
            var side = DomiarCalculator.OffsetSide.Left;
            if (parts.Length >= 3 &&
                (parts[2].StartsWith("P", StringComparison.OrdinalIgnoreCase) ||
                 parts[2].StartsWith("R", StringComparison.OrdinalIgnoreCase)))
                side = DomiarCalculator.OffsetSide.Right;
            list.Add((l, d, side));
        }

        return list;
    }

    public void SaveDomiarResult()
    {
        if (!CanSaveDomiar) { DomiarStatus = LocalizationService.Translate("Brak poprawnego wyniku."); return; }
        if (!TryAddResultPoint(DomiarResultNumber, DomiarResultX, DomiarResultY, DomiarResultH, DomiarResultCode,
                "Domiar", $"Domiar: punkt {DomiarResultNumber.Trim()}."))
        {
            DomiarStatus = LocalizationService.Translate("Nie udało się zapisać punktu (numer zajęty lub złe dane).");
            return;
        }
        CloseDomiarWindow();
    }

    // ── Wcięcie wstecz ───────────────────────────────────────────────────────
    private static readonly string[] WciecieWsteczModeKeys = ["Pothenot (Cassini)", "Hansen"];
    public IReadOnlyList<string> WciecieWsteczModeOptions => WciecieWsteczModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedWciecieWsteczMode = WciecieWsteczModeKeys[0];
    public string SelectedWciecieWsteczMode
    {
        get => LocalizationService.Translate(_selectedWciecieWsteczMode);
        set
        {
            string key = WciecieWsteczModeKeys.FirstOrDefault(m => m == value || LocalizationService.Translate(m) == value) ?? WciecieWsteczModeKeys[0];
            if (SetProperty(ref _selectedWciecieWsteczMode, key))
            {
                OnPropertyChanged(nameof(IsPothenotMode));
                OnPropertyChanged(nameof(IsHansenMode));
                RecalculateWciecieWstecz();
            }
        }
    }
    public bool IsPothenotMode => _selectedWciecieWsteczMode == WciecieWsteczModeKeys[0];
    public bool IsHansenMode => _selectedWciecieWsteczMode == WciecieWsteczModeKeys[1];

    private string? _wwPointA; public string? WwPointA { get => _wwPointA; set { if (SetProperty(ref _wwPointA, value)) { ApplyPointXY(value, (x, y) => { WwAx = x; WwAy = y; }); RecalculateWciecieWstecz(); } } }
    private string? _wwPointB; public string? WwPointB { get => _wwPointB; set { if (SetProperty(ref _wwPointB, value)) { ApplyPointXY(value, (x, y) => { WwBx = x; WwBy = y; }); RecalculateWciecieWstecz(); } } }
    private string? _wwPointC; public string? WwPointC { get => _wwPointC; set { if (SetProperty(ref _wwPointC, value)) { ApplyPointXY(value, (x, y) => { WwCx = x; WwCy = y; }); RecalculateWciecieWstecz(); } } }
    private string _wwAx = ""; public string WwAx { get => _wwAx; set { if (SetProperty(ref _wwAx, value)) RecalculateWciecieWstecz(); } }
    private string _wwAy = ""; public string WwAy { get => _wwAy; set { if (SetProperty(ref _wwAy, value)) RecalculateWciecieWstecz(); } }
    private string _wwBx = ""; public string WwBx { get => _wwBx; set { if (SetProperty(ref _wwBx, value)) RecalculateWciecieWstecz(); } }
    private string _wwBy = ""; public string WwBy { get => _wwBy; set { if (SetProperty(ref _wwBy, value)) RecalculateWciecieWstecz(); } }
    private string _wwCx = ""; public string WwCx { get => _wwCx; set { if (SetProperty(ref _wwCx, value)) RecalculateWciecieWstecz(); } }
    private string _wwCy = ""; public string WwCy { get => _wwCy; set { if (SetProperty(ref _wwCy, value)) RecalculateWciecieWstecz(); } }
    private string _wwAlpha = ""; public string WwAlpha { get => _wwAlpha; set { if (SetProperty(ref _wwAlpha, value)) RecalculateWciecieWstecz(); } }
    private string _wwBeta = ""; public string WwBeta { get => _wwBeta; set { if (SetProperty(ref _wwBeta, value)) RecalculateWciecieWstecz(); } }
    private string _wwGamma = ""; public string WwGamma { get => _wwGamma; set { if (SetProperty(ref _wwGamma, value)) RecalculateWciecieWstecz(); } }
    private string _wwDelta = ""; public string WwDelta { get => _wwDelta; set { if (SetProperty(ref _wwDelta, value)) RecalculateWciecieWstecz(); } }
    private string _wwResultNumber = ""; public string WwResultNumber { get => _wwResultNumber; set => SetProperty(ref _wwResultNumber, value); }
    private string _wwResultNumberQ = ""; public string WwResultNumberQ { get => _wwResultNumberQ; set => SetProperty(ref _wwResultNumberQ, value); }
    private string _wwResultCode = "POT"; public string WwResultCode { get => _wwResultCode; set => SetProperty(ref _wwResultCode, value); }
    private string _wwResultX = ""; public string WwResultX { get => _wwResultX; private set => SetProperty(ref _wwResultX, value); }
    private string _wwResultY = ""; public string WwResultY { get => _wwResultY; private set => SetProperty(ref _wwResultY, value); }
    private string _wwResultQx = ""; public string WwResultQx { get => _wwResultQx; private set => SetProperty(ref _wwResultQx, value); }
    private string _wwResultQy = ""; public string WwResultQy { get => _wwResultQy; private set => SetProperty(ref _wwResultQy, value); }
    private string _wwStatus = ""; public string WwStatus { get => _wwStatus; private set => SetProperty(ref _wwStatus, value); }
    private bool _canSaveWw; public bool CanSaveWw { get => _canSaveWw; private set => SetProperty(ref _canSaveWw, value); }

    private void OnWciecieWsteczOpened()
    {
        WwResultNumber = GetNextAvailablePointNumber();
        WwResultNumberQ = "";
        WwResultCode = IsPothenotMode ? "POT" : "HAN";
        OnPropertyChanged(nameof(CalcPointChoices));
        RecalculateWciecieWstecz();
    }

    private void RecalculateWciecieWstecz()
    {
        try
        {
            if (!TryReadCoordinate(WwAx, out double ax) || !TryReadCoordinate(WwAy, out double ay) ||
                !TryReadCoordinate(WwBx, out double bx) || !TryReadCoordinate(WwBy, out double by))
            {
                ClearWw("Podaj punkty A i B.");
                return;
            }
            if (IsPothenotMode)
            {
                if (!TryReadCoordinate(WwCx, out double cx) || !TryReadCoordinate(WwCy, out double cy))
                { ClearWw("Pothenot: podaj punkt C."); return; }
                if (!TryReadCoordinate(WwAlpha, out double a) || !TryReadCoordinate(WwBeta, out double b))
                    throw new FormatException("Podaj kąty α=∠APB i β=∠BPC.");
                var r = ResectionCalculator.Pothenot(ax, ay, bx, by, cx, cy,
                    IntersectionCalculator.ToRadians(a, UseGons),
                    IntersectionCalculator.ToRadians(b, UseGons));
                WwResultX = Fmt(r.X); WwResultY = Fmt(r.Y);
                WwResultQx = WwResultQy = "";
                CanSaveWw = true; WwStatus = r.Summary;
            }
            else
            {
                if (!TryReadCoordinate(WwAlpha, out double a) || !TryReadCoordinate(WwBeta, out double b) ||
                    !TryReadCoordinate(WwGamma, out double g) || !TryReadCoordinate(WwDelta, out double d))
                    throw new FormatException("Hansen: podaj kąty α, β (w P) oraz γ, δ (w Q).");
                var r = ResectionCalculator.Hansen(ax, ay, bx, by,
                    IntersectionCalculator.ToRadians(a, UseGons),
                    IntersectionCalculator.ToRadians(b, UseGons),
                    IntersectionCalculator.ToRadians(g, UseGons),
                    IntersectionCalculator.ToRadians(d, UseGons));
                WwResultX = Fmt(r.Px); WwResultY = Fmt(r.Py);
                WwResultQx = Fmt(r.Qx); WwResultQy = Fmt(r.Qy);
                if (string.IsNullOrWhiteSpace(WwResultNumberQ))
                    WwResultNumberQ = GetNextAvailablePointNumber();
                CanSaveWw = true; WwStatus = r.Summary;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            ClearWw(ex.Message);
        }
    }

    private void ClearWw(string msg)
    {
        WwResultX = WwResultY = WwResultQx = WwResultQy = "";
        CanSaveWw = false; WwStatus = LocalizationService.Translate(msg);
    }

    public void SaveWciecieWsteczResult()
    {
        if (!CanSaveWw) { WwStatus = LocalizationService.Translate("Brak poprawnego wyniku."); return; }
        if (!TryAddResultPoint(WwResultNumber, WwResultX, WwResultY, "", WwResultCode,
                "Wcięcie wstecz", $"Wcięcie wstecz P: {WwResultNumber.Trim()}."))
        {
            WwStatus = LocalizationService.Translate("Nie udało się zapisać punktu P.");
            return;
        }
        if (IsHansenMode)
        {
            if (!TryAddResultPoint(WwResultNumberQ, WwResultQx, WwResultQy, "", "HAN",
                    "Wcięcie wstecz Hansen", $"Hansen Q: {WwResultNumberQ.Trim()}."))
            {
                WwStatus = LocalizationService.Translate("Zapisano P, ale nie udało się zapisać Q (numer zajęty?).");
                return;
            }
        }
        CloseWciecieWsteczWindow();
    }

    // ── Przecięcie ───────────────────────────────────────────────────────────
    private static readonly string[] PrzeciecieModeKeys = ["Prosta–prosta", "Prosta–okrąg", "Okrąg–okrąg"];
    public IReadOnlyList<string> PrzeciecieModeOptions => PrzeciecieModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedPrzeciecieMode = PrzeciecieModeKeys[0];
    public string SelectedPrzeciecieMode
    {
        get => LocalizationService.Translate(_selectedPrzeciecieMode);
        set
        {
            string key = PrzeciecieModeKeys.FirstOrDefault(m => m == value || LocalizationService.Translate(m) == value) ?? PrzeciecieModeKeys[0];
            if (SetProperty(ref _selectedPrzeciecieMode, key))
            {
                OnPropertyChanged(nameof(IsPrzeciecieLineLine));
                OnPropertyChanged(nameof(IsPrzeciecieLineCircle));
                OnPropertyChanged(nameof(IsPrzeciecieCircleCircle));
                RecalculatePrzeciecie();
            }
        }
    }
    public bool IsPrzeciecieLineLine => _selectedPrzeciecieMode == PrzeciecieModeKeys[0];
    public bool IsPrzeciecieLineCircle => _selectedPrzeciecieMode == PrzeciecieModeKeys[1];
    public bool IsPrzeciecieCircleCircle => _selectedPrzeciecieMode == PrzeciecieModeKeys[2];

    private string _prA1x = "", _prA1y = "", _prA2x = "", _prA2y = "";
    private string _prB1x = "", _prB1y = "", _prB2x = "", _prB2y = "";
    private string _prC1x = "", _prC1y = "", _prR1 = "", _prC2x = "", _prC2y = "", _prR2 = "";
    public string PrA1x { get => _prA1x; set { if (SetProperty(ref _prA1x, value)) RecalculatePrzeciecie(); } }
    public string PrA1y { get => _prA1y; set { if (SetProperty(ref _prA1y, value)) RecalculatePrzeciecie(); } }
    public string PrA2x { get => _prA2x; set { if (SetProperty(ref _prA2x, value)) RecalculatePrzeciecie(); } }
    public string PrA2y { get => _prA2y; set { if (SetProperty(ref _prA2y, value)) RecalculatePrzeciecie(); } }
    public string PrB1x { get => _prB1x; set { if (SetProperty(ref _prB1x, value)) RecalculatePrzeciecie(); } }
    public string PrB1y { get => _prB1y; set { if (SetProperty(ref _prB1y, value)) RecalculatePrzeciecie(); } }
    public string PrB2x { get => _prB2x; set { if (SetProperty(ref _prB2x, value)) RecalculatePrzeciecie(); } }
    public string PrB2y { get => _prB2y; set { if (SetProperty(ref _prB2y, value)) RecalculatePrzeciecie(); } }
    public string PrC1x { get => _prC1x; set { if (SetProperty(ref _prC1x, value)) RecalculatePrzeciecie(); } }
    public string PrC1y { get => _prC1y; set { if (SetProperty(ref _prC1y, value)) RecalculatePrzeciecie(); } }
    public string PrR1 { get => _prR1; set { if (SetProperty(ref _prR1, value)) RecalculatePrzeciecie(); } }
    public string PrC2x { get => _prC2x; set { if (SetProperty(ref _prC2x, value)) RecalculatePrzeciecie(); } }
    public string PrC2y { get => _prC2y; set { if (SetProperty(ref _prC2y, value)) RecalculatePrzeciecie(); } }
    public string PrR2 { get => _prR2; set { if (SetProperty(ref _prR2, value)) RecalculatePrzeciecie(); } }
    private string? _prPickA1; public string? PrPickA1 { get => _prPickA1; set { if (SetProperty(ref _prPickA1, value)) ApplyPointXY(value, (x, y) => { PrA1x = x; PrA1y = y; }); } }
    private string? _prPickA2; public string? PrPickA2 { get => _prPickA2; set { if (SetProperty(ref _prPickA2, value)) ApplyPointXY(value, (x, y) => { PrA2x = x; PrA2y = y; }); } }
    private string? _prPickB1; public string? PrPickB1 { get => _prPickB1; set { if (SetProperty(ref _prPickB1, value)) ApplyPointXY(value, (x, y) => { PrB1x = x; PrB1y = y; }); } }
    private string? _prPickB2; public string? PrPickB2 { get => _prPickB2; set { if (SetProperty(ref _prPickB2, value)) ApplyPointXY(value, (x, y) => { PrB2x = x; PrB2y = y; }); } }
    private string? _prPickC1; public string? PrPickC1 { get => _prPickC1; set { if (SetProperty(ref _prPickC1, value)) ApplyPointXY(value, (x, y) => { PrC1x = x; PrC1y = y; }); } }
    private string? _prPickC2; public string? PrPickC2 { get => _prPickC2; set { if (SetProperty(ref _prPickC2, value)) ApplyPointXY(value, (x, y) => { PrC2x = x; PrC2y = y; }); } }

    private string _prResultNumber = ""; public string PrResultNumber { get => _prResultNumber; set => SetProperty(ref _prResultNumber, value); }
    private string _prResultNumber2 = ""; public string PrResultNumber2 { get => _prResultNumber2; set => SetProperty(ref _prResultNumber2, value); }
    private string _prResultX = ""; public string PrResultX { get => _prResultX; private set => SetProperty(ref _prResultX, value); }
    private string _prResultY = ""; public string PrResultY { get => _prResultY; private set => SetProperty(ref _prResultY, value); }
    private string _prResultX2 = ""; public string PrResultX2 { get => _prResultX2; private set => SetProperty(ref _prResultX2, value); }
    private string _prResultY2 = ""; public string PrResultY2 { get => _prResultY2; private set => SetProperty(ref _prResultY2, value); }
    private string _prStatus = ""; public string PrStatus { get => _prStatus; private set => SetProperty(ref _prStatus, value); }
    private bool _canSavePr; public bool CanSavePr { get => _canSavePr; private set => SetProperty(ref _canSavePr, value); }
    private bool _prHasSecond; public bool PrHasSecond { get => _prHasSecond; private set => SetProperty(ref _prHasSecond, value); }

    private void OnPrzeciecieOpened()
    {
        PrResultNumber = GetNextAvailablePointNumber();
        OnPropertyChanged(nameof(CalcPointChoices));
        RecalculatePrzeciecie();
    }

    private void RecalculatePrzeciecie()
    {
        try
        {
            LineArcIntersectionCalculator.Result r;
            if (IsPrzeciecieLineLine)
            {
                if (!TryReadCoordinate(PrA1x, out double a1x) || !TryReadCoordinate(PrA1y, out double a1y) ||
                    !TryReadCoordinate(PrA2x, out double a2x) || !TryReadCoordinate(PrA2y, out double a2y) ||
                    !TryReadCoordinate(PrB1x, out double b1x) || !TryReadCoordinate(PrB1y, out double b1y) ||
                    !TryReadCoordinate(PrB2x, out double b2x) || !TryReadCoordinate(PrB2y, out double b2y))
                { ClearPr("Podaj po dwa punkty na każdej prostej."); return; }
                r = LineArcIntersectionCalculator.LineLine(a1x, a1y, a2x, a2y, b1x, b1y, b2x, b2y);
            }
            else if (IsPrzeciecieLineCircle)
            {
                if (!TryReadCoordinate(PrA1x, out double a1x) || !TryReadCoordinate(PrA1y, out double a1y) ||
                    !TryReadCoordinate(PrA2x, out double a2x) || !TryReadCoordinate(PrA2y, out double a2y) ||
                    !TryReadCoordinate(PrC1x, out double cx) || !TryReadCoordinate(PrC1y, out double cy) ||
                    !TryReadCoordinate(PrR1, out double radius))
                { ClearPr("Podaj prostą (2 pkt) oraz środek i promień okręgu."); return; }
                r = LineArcIntersectionCalculator.LineCircle(a1x, a1y, a2x, a2y, cx, cy, radius);
            }
            else
            {
                if (!TryReadCoordinate(PrC1x, out double c1x) || !TryReadCoordinate(PrC1y, out double c1y) ||
                    !TryReadCoordinate(PrR1, out double r1) ||
                    !TryReadCoordinate(PrC2x, out double c2x) || !TryReadCoordinate(PrC2y, out double c2y) ||
                    !TryReadCoordinate(PrR2, out double r2))
                { ClearPr("Podaj środki i promienie obu okręgów."); return; }
                r = LineArcIntersectionCalculator.CircleCircle(c1x, c1y, r1, c2x, c2y, r2);
            }

            PrResultX = Fmt(r.Points[0].X); PrResultY = Fmt(r.Points[0].Y);
            PrHasSecond = r.Points.Count > 1;
            if (PrHasSecond)
            {
                PrResultX2 = Fmt(r.Points[1].X); PrResultY2 = Fmt(r.Points[1].Y);
                if (string.IsNullOrWhiteSpace(PrResultNumber2))
                    PrResultNumber2 = GetNextAvailablePointNumber();
            }
            else { PrResultX2 = PrResultY2 = ""; }
            CanSavePr = true; PrStatus = r.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            ClearPr(ex.Message);
        }
    }

    private void ClearPr(string msg)
    {
        PrResultX = PrResultY = PrResultX2 = PrResultY2 = "";
        PrHasSecond = false; CanSavePr = false;
        PrStatus = LocalizationService.Translate(msg);
    }

    public void SavePrzeciecieResult()
    {
        if (!CanSavePr) return;
        if (!TryAddResultPoint(PrResultNumber, PrResultX, PrResultY, "", "PRZEC",
                "Przecięcie", $"Przecięcie P1: {PrResultNumber.Trim()}."))
        { PrStatus = LocalizationService.Translate("Nie udało się zapisać P1."); return; }
        if (PrHasSecond && !string.IsNullOrWhiteSpace(PrResultNumber2))
        {
            TryAddResultPoint(PrResultNumber2, PrResultX2, PrResultY2, "", "PRZEC",
                "Przecięcie", $"Przecięcie P2: {PrResultNumber2.Trim()}.");
        }
        ClosePrzeciecieWindow();
    }

    // ── Helmert / afiniczna ──────────────────────────────────────────────────
    private static readonly string[] HelmertModeKeys = ["Helmert 2D (4 param.)", "Afiniczna 2D (6 param.)"];
    public IReadOnlyList<string> HelmertModeOptions => HelmertModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedHelmertMode = HelmertModeKeys[0];
    public string SelectedHelmertMode
    {
        get => LocalizationService.Translate(_selectedHelmertMode);
        set
        {
            string key = HelmertModeKeys.FirstOrDefault(m => m == value || LocalizationService.Translate(m) == value) ?? HelmertModeKeys[0];
            SetProperty(ref _selectedHelmertMode, key);
        }
    }
    public ObservableCollection<HelmertPairRow> HelmertPairs { get; } = [];
    public ObservableCollection<string> HelmertResidualLines { get; } = [];
    private string _helmertStatus = ""; public string HelmertStatus { get => _helmertStatus; private set => SetProperty(ref _helmertStatus, value); }
    private string _helmertParamsText = ""; public string HelmertParamsText { get => _helmertParamsText; private set => SetProperty(ref _helmertParamsText, value); }
    private bool _canApplyHelmert; public bool CanApplyHelmert { get => _canApplyHelmert; private set => SetProperty(ref _canApplyHelmert, value); }
    private HelmertTransformCalculator.HelmertParams? _fittedHelmert;
    private HelmertTransformCalculator.AffineParams? _fittedAffine;

    private void OnHelmertOpened()
    {
        if (HelmertPairs.Count == 0)
        {
            HelmertPairs.Add(new HelmertPairRow());
            HelmertPairs.Add(new HelmertPairRow());
        }
        HelmertStatus = "";
        CanApplyHelmert = false;
    }

    public void AddHelmertPair() => HelmertPairs.Add(new HelmertPairRow());
    public void RemoveHelmertPair(HelmertPairRow row) => HelmertPairs.Remove(row);

    public void FitHelmertTransform()
    {
        try
        {
            var pairs = new List<HelmertTransformCalculator.ControlPair>();
            foreach (HelmertPairRow row in HelmertPairs)
            {
                if (!TryReadCoordinate(row.SourceX, out double sx) || !TryReadCoordinate(row.SourceY, out double sy) ||
                    !TryReadCoordinate(row.TargetX, out double tx) || !TryReadCoordinate(row.TargetY, out double ty))
                    continue;
                pairs.Add(new HelmertTransformCalculator.ControlPair(sx, sy, tx, ty));
            }

            HelmertResidualLines.Clear();
            if (_selectedHelmertMode == HelmertModeKeys[0])
            {
                _fittedHelmert = HelmertTransformCalculator.FitHelmert(pairs);
                _fittedAffine = null;
                HelmertParamsText = _fittedHelmert.Value.Summary;
                foreach (var p in pairs)
                {
                    var t = HelmertTransformCalculator.ApplyHelmert(p.SourceX, p.SourceY, _fittedHelmert.Value);
                    double vx = p.TargetX - t.X, vy = p.TargetY - t.Y;
                    HelmertResidualLines.Add($"vX={vx:F4}  vY={vy:F4}  vR={Math.Sqrt(vx * vx + vy * vy):F4}");
                }
            }
            else
            {
                _fittedAffine = HelmertTransformCalculator.FitAffine(pairs);
                _fittedHelmert = null;
                HelmertParamsText = _fittedAffine.Value.Summary;
                foreach (var p in pairs)
                {
                    var t = HelmertTransformCalculator.ApplyAffine(p.SourceX, p.SourceY, _fittedAffine.Value);
                    double vx = p.TargetX - t.X, vy = p.TargetY - t.Y;
                    HelmertResidualLines.Add($"vX={vx:F4}  vY={vy:F4}  vR={Math.Sqrt(vx * vx + vy * vy):F4}");
                }
            }
            CanApplyHelmert = true;
            HelmertStatus = LocalizationService.Translate("Dopasowanie OK — możesz przeliczyć punkty projektu.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            CanApplyHelmert = false;
            _fittedHelmert = null; _fittedAffine = null;
            HelmertStatus = ex.Message;
        }
    }

    public void ApplyHelmertToSelectedPoints()
    {
        if (!CanApplyHelmert) return;
        if (Points.Count == 0)
        {
            HelmertStatus = LocalizationService.Translate("Brak punktów w projekcie.");
            return;
        }

        var updated = new List<SurveyPoint>();
        int count = 0;
        foreach (SurveyPoint p in Points)
        {
            if (!TryReadCoordinate(p.X, out double x) || !TryReadCoordinate(p.Y, out double y))
            {
                HelmertStatus = LocalizationService.TranslateFormat("Punkt {0}: złe współrzędne.", p.Number);
                return;
            }
            HelmertTransformCalculator.TransformedPoint t = _fittedHelmert is { } h
                ? HelmertTransformCalculator.ApplyHelmert(x, y, h)
                : HelmertTransformCalculator.ApplyAffine(x, y, _fittedAffine!.Value);
            updated.Add(p with
            {
                X = t.X.ToString("R", CultureInfo.InvariantCulture),
                Y = t.Y.ToString("R", CultureInfo.InvariantCulture)
            });
            count++;
        }

        Points.Clear();
        foreach (var p in updated) Points.Add(p);
        if (!SavePoints(CreateOperationHistoryEntry(
                "Transformacja Helmerta/afiniczna",
                $"Przeliczono {count} punktów.",
                new { Mode = _selectedHelmertMode, Count = count })))
        {
            HelmertStatus = LocalizationService.Translate("Zapis projektu nieudany.");
            return;
        }
        HelmertStatus = LocalizationService.TranslateFormat("Przeliczono {0} punktów projektu.", count);
        RefreshPointCoordinateDisplays();
    }

    // ── Objętości / powierzchnie ─────────────────────────────────────────────
    public ObservableCollection<PolygonVertexRow> AreaVertices { get; } = [];
    private string _areaRefH = ""; public string AreaRefH { get => _areaRefH; set => SetProperty(ref _areaRefH, value); }
    private string _areaStatus = ""; public string AreaStatus { get => _areaStatus; private set => SetProperty(ref _areaStatus, value); }
    private string _areaResult = ""; public string AreaResult { get => _areaResult; private set => SetProperty(ref _areaResult, value); }

    private void OnObjetosciOpened()
    {
        if (AreaVertices.Count == 0)
        {
            for (int i = 0; i < 3; i++) AreaVertices.Add(new PolygonVertexRow());
        }
        OnPropertyChanged(nameof(CalcPointChoices));
    }

    public void AddAreaVertex() => AreaVertices.Add(new PolygonVertexRow());
    public void RemoveAreaVertex(PolygonVertexRow row) => AreaVertices.Remove(row);

    public void FillAreaVerticesFromPointNumbers()
    {
        foreach (PolygonVertexRow row in AreaVertices)
            ApplyPointXYH(row.PointNumber, (x, y, h) => { row.X = x; row.Y = y; row.H = h; });
        AreaStatus = LocalizationService.Translate("Uzupełniono XYH z numerów punktów projektu (gdy znaleziono).");
    }

    public void OnAreaVertexPointChanged(PolygonVertexRow row)
    {
        ApplyPointXYH(row.PointNumber, (x, y, h) => { row.X = x; row.Y = y; row.H = h; });
    }

    public void ComputeArea()
    {
        try
        {
            var pts = new List<AreaVolumeCalculator.Point2>();
            foreach (PolygonVertexRow row in AreaVertices)
            {
                if (!TryReadCoordinate(row.X, out double x) || !TryReadCoordinate(row.Y, out double y))
                    continue;
                pts.Add(new AreaVolumeCalculator.Point2(x, y));
            }
            var r = AreaVolumeCalculator.PolygonArea(pts);
            AreaResult = r.Summary; AreaStatus = "OK";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            AreaResult = ""; AreaStatus = ex.Message;
        }
    }

    public void ComputeVolume()
    {
        try
        {
            var pts = new List<AreaVolumeCalculator.Point3>();
            foreach (PolygonVertexRow row in AreaVertices)
            {
                if (!TryReadCoordinate(row.X, out double x) || !TryReadCoordinate(row.Y, out double y) ||
                    !TryReadCoordinate(row.H, out double h))
                    continue;
                pts.Add(new AreaVolumeCalculator.Point3(x, y, h));
            }
            double? href = TryReadCoordinate(AreaRefH, out double rh) ? rh : null;
            var r = AreaVolumeCalculator.PrismVolume(pts, href);
            AreaResult = r.Summary; AreaStatus = "OK";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            AreaResult = ""; AreaStatus = ex.Message;
        }
    }

    // ── Niwelacja ────────────────────────────────────────────────────────────
    public ObservableCollection<LevelingSightRow> LevelingSights { get; } = [];
    public ObservableCollection<string> LevelingResultLines { get; } = [];
    private string _nivStartPoint = ""; public string NivStartPoint { get => _nivStartPoint; set => SetProperty(ref _nivStartPoint, value); }
    private string _nivStartH = ""; public string NivStartH { get => _nivStartH; set => SetProperty(ref _nivStartH, value); }
    private string _nivEndPoint = ""; public string NivEndPoint { get => _nivEndPoint; set => SetProperty(ref _nivEndPoint, value); }
    private string _nivEndH = ""; public string NivEndH { get => _nivEndH; set => SetProperty(ref _nivEndH, value); }
    private bool _nivClosed; public bool NivClosed { get => _nivClosed; set => SetProperty(ref _nivClosed, value); }
    private string _nivStatus = ""; public string NivStatus { get => _nivStatus; private set => SetProperty(ref _nivStatus, value); }
    private string _nivProtocol = ""; public string NivProtocol { get => _nivProtocol; private set => SetProperty(ref _nivProtocol, value); }
    private LevelingCalculator.Result? _lastLeveling;

    private void OnNiwelacjaOpened()
    {
        if (LevelingSights.Count == 0)
            LevelingSights.Add(new LevelingSightRow());
    }

    public void AddLevelingSight() => LevelingSights.Add(new LevelingSightRow());
    public void RemoveLevelingSight(LevelingSightRow row) => LevelingSights.Remove(row);

    public void RunLeveling()
    {
        try
        {
            if (!TryReadCoordinate(NivStartH, out double startH) || string.IsNullOrWhiteSpace(NivStartPoint))
                throw new FormatException("Podaj punkt startowy i jego H.");
            var sights = new List<LevelingCalculator.Sight>();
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
            var result = LevelingCalculator.Calculate(NivStartPoint.Trim(), startH, sights, endPt, endH);
            _lastLeveling = result;
            LevelingResultLines.Clear();
            foreach (var h in result.Heights)
                LevelingResultLines.Add($"{h.Point}: H={h.H:F4} m  v={h.Correction * 1000:F2} mm{(h.IsFixed ? " (stały)" : "")}");
            NivProtocol = result.Protocol;
            NivStatus = result.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            _lastLeveling = null;
            LevelingResultLines.Clear();
            NivStatus = ex.Message;
        }
    }

    public void SaveLevelingHeights()
    {
        if (_lastLeveling is null) { NivStatus = LocalizationService.Translate("Najpierw oblicz ciąg."); return; }
        int added = 0, updated = 0;
        foreach (var h in _lastLeveling.Value.Heights)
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
        if (!SavePoints(CreateOperationHistoryEntry("Niwelacja", NivStatus, new { Added = added, Updated = updated })))
        {
            NivStatus = LocalizationService.Translate("Zapis nieudany.");
            return;
        }
        NivStatus = LocalizationService.TranslateFormat(
            "Zapisano wysokości: +{0} nowych, {1} zaktualizowanych.", added, updated);
        RefreshPointCoordinateDisplays();
    }

    // ── Tachymetria ──────────────────────────────────────────────────────────
    private string? _tachStation; public string? TachStation { get => _tachStation; set { if (SetProperty(ref _tachStation, value)) ApplyPointXYH(value, (x, y, h) => { TachSx = x; TachSy = y; TachSh = h; }); } }
    private string _tachSx = ""; public string TachSx { get => _tachSx; set { if (SetProperty(ref _tachSx, value)) RecalculateTachymetria(); } }
    private string _tachSy = ""; public string TachSy { get => _tachSy; set { if (SetProperty(ref _tachSy, value)) RecalculateTachymetria(); } }
    private string _tachSh = ""; public string TachSh { get => _tachSh; set { if (SetProperty(ref _tachSh, value)) RecalculateTachymetria(); } }
    private string _tachS = ""; public string TachS { get => _tachS; set { if (SetProperty(ref _tachS, value)) RecalculateTachymetria(); } }
    private string _tachZenith = ""; public string TachZenith { get => _tachZenith; set { if (SetProperty(ref _tachZenith, value)) RecalculateTachymetria(); } }
    private string _tachAzimuth = ""; public string TachAzimuth { get => _tachAzimuth; set { if (SetProperty(ref _tachAzimuth, value)) RecalculateTachymetria(); } }
    private string _tachI = "1.5"; public string TachI { get => _tachI; set { if (SetProperty(ref _tachI, value)) RecalculateTachymetria(); } }
    private string _tachT = "0"; public string TachT { get => _tachT; set { if (SetProperty(ref _tachT, value)) RecalculateTachymetria(); } }
    private string _tachK = "0.13"; public string TachK { get => _tachK; set { if (SetProperty(ref _tachK, value)) RecalculateTachymetria(); } }
    private bool _tachApplyRefraction = true; public bool TachApplyRefraction { get => _tachApplyRefraction; set { if (SetProperty(ref _tachApplyRefraction, value)) RecalculateTachymetria(); } }
    private string _tachResultNumber = ""; public string TachResultNumber { get => _tachResultNumber; set => SetProperty(ref _tachResultNumber, value); }
    private string _tachResultCode = "TACH"; public string TachResultCode { get => _tachResultCode; set => SetProperty(ref _tachResultCode, value); }
    private string _tachResultX = ""; public string TachResultX { get => _tachResultX; private set => SetProperty(ref _tachResultX, value); }
    private string _tachResultY = ""; public string TachResultY { get => _tachResultY; private set => SetProperty(ref _tachResultY, value); }
    private string _tachResultH = ""; public string TachResultH { get => _tachResultH; private set => SetProperty(ref _tachResultH, value); }
    private string _tachStatus = ""; public string TachStatus { get => _tachStatus; private set => SetProperty(ref _tachStatus, value); }
    private bool _canSaveTach; public bool CanSaveTach { get => _canSaveTach; private set => SetProperty(ref _canSaveTach, value); }

    private void OnTachymetriaOpened()
    {
        TachResultNumber = GetNextAvailablePointNumber();
        OnPropertyChanged(nameof(CalcPointChoices));
        RecalculateTachymetria();
    }

    private void RecalculateTachymetria()
    {
        try
        {
            if (!TryReadCoordinate(TachSx, out double sx) || !TryReadCoordinate(TachSy, out double sy) ||
                !TryReadCoordinate(TachSh, out double sh) || !TryReadCoordinate(TachS, out double s) ||
                !TryReadCoordinate(TachZenith, out double z) || !TryReadCoordinate(TachAzimuth, out double az) ||
                !TryReadCoordinate(TachI, out double i) || !TryReadCoordinate(TachT, out double t))
            {
                TachResultX = TachResultY = TachResultH = ""; CanSaveTach = false;
                TachStatus = LocalizationService.Translate("Podaj stanowisko, S, z, Az, i, t.");
                return;
            }
            double k = TryReadCoordinate(TachK, out double kv) ? kv : TacheometryCalculator.DefaultRefractionCoefficient;
            var r = TacheometryCalculator.Reduce(sx, sy, sh, s,
                IntersectionCalculator.ToRadians(z, UseGons),
                IntersectionCalculator.ToRadians(az, UseGons),
                i, t, k, TachApplyRefraction);
            TachResultX = Fmt(r.TargetX); TachResultY = Fmt(r.TargetY); TachResultH = Fmt(r.TargetH);
            CanSaveTach = true; TachStatus = r.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            TachResultX = TachResultY = TachResultH = ""; CanSaveTach = false; TachStatus = ex.Message;
        }
    }

    public void SaveTachymetriaResult()
    {
        if (!CanSaveTach) return;
        if (!TryAddResultPoint(TachResultNumber, TachResultX, TachResultY, TachResultH, TachResultCode,
                "Tachymetria", $"Tachymetria: {TachResultNumber.Trim()}."))
        { TachStatus = LocalizationService.Translate("Zapis nieudany."); return; }
        CloseTachymetriaWindow();
    }

    // ── Domiar H ─────────────────────────────────────────────────────────────
    private static readonly string[] DomiarHModeKeys = ["Domiar ΔH", "Wcięcie z 2 stanowisk", "Z kąta pionowego"];
    public IReadOnlyList<string> DomiarHModeOptions => DomiarHModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedDomiarHMode = DomiarHModeKeys[0];
    public string SelectedDomiarHMode
    {
        get => LocalizationService.Translate(_selectedDomiarHMode);
        set
        {
            string key = DomiarHModeKeys.FirstOrDefault(m => m == value || LocalizationService.Translate(m) == value) ?? DomiarHModeKeys[0];
            if (SetProperty(ref _selectedDomiarHMode, key))
            {
                OnPropertyChanged(nameof(IsDomiarHOffset));
                OnPropertyChanged(nameof(IsDomiarHIntersection));
                OnPropertyChanged(nameof(IsDomiarHVertical));
                RecalculateDomiarH();
            }
        }
    }
    public bool IsDomiarHOffset => _selectedDomiarHMode == DomiarHModeKeys[0];
    public bool IsDomiarHIntersection => _selectedDomiarHMode == DomiarHModeKeys[1];
    public bool IsDomiarHVertical => _selectedDomiarHMode == DomiarHModeKeys[2];

    private string _dhHa = ""; public string DhHa { get => _dhHa; set { if (SetProperty(ref _dhHa, value)) RecalculateDomiarH(); } }
    private string _dhDha = ""; public string DhDha { get => _dhDha; set { if (SetProperty(ref _dhDha, value)) RecalculateDomiarH(); } }
    private string _dhHb = ""; public string DhHb { get => _dhHb; set { if (SetProperty(ref _dhHb, value)) RecalculateDomiarH(); } }
    private string _dhDhb = ""; public string DhDhb { get => _dhDhb; set { if (SetProperty(ref _dhDhb, value)) RecalculateDomiarH(); } }
    private string _dhD = ""; public string DhD { get => _dhD; set { if (SetProperty(ref _dhD, value)) RecalculateDomiarH(); } }
    private string _dhV = ""; public string DhV { get => _dhV; set { if (SetProperty(ref _dhV, value)) RecalculateDomiarH(); } }
    private string _dhI = "1.5"; public string DhI { get => _dhI; set { if (SetProperty(ref _dhI, value)) RecalculateDomiarH(); } }
    private string _dhT = "0"; public string DhT { get => _dhT; set { if (SetProperty(ref _dhT, value)) RecalculateDomiarH(); } }
    private string? _dhPointA; public string? DhPointA { get => _dhPointA; set { if (SetProperty(ref _dhPointA, value)) { ApplyPointXYH(value, (_, _, h) => { if (!string.IsNullOrEmpty(h)) DhHa = h; }); RecalculateDomiarH(); } } }
    private string? _dhPointB; public string? DhPointB { get => _dhPointB; set { if (SetProperty(ref _dhPointB, value)) { ApplyPointXYH(value, (_, _, h) => { if (!string.IsNullOrEmpty(h)) DhHb = h; }); RecalculateDomiarH(); } } }
    private string _dhResultNumber = ""; public string DhResultNumber { get => _dhResultNumber; set => SetProperty(ref _dhResultNumber, value); }
    private string _dhResultH = ""; public string DhResultH { get => _dhResultH; private set => SetProperty(ref _dhResultH, value); }
    private string _dhStatus = ""; public string DhStatus { get => _dhStatus; private set => SetProperty(ref _dhStatus, value); }
    private bool _canSaveDh; public bool CanSaveDh { get => _canSaveDh; private set => SetProperty(ref _canSaveDh, value); }

    private void OnDomiarHOpened()
    {
        DhResultNumber = GetNextAvailablePointNumber();
        OnPropertyChanged(nameof(CalcPointChoices));
        OnPropertyChanged(nameof(DomiarHModeOptions));
        RecalculateDomiarH();
    }

    private void RecalculateDomiarH()
    {
        try
        {
            HeightIntersectionCalculator.Result r;
            if (IsDomiarHOffset)
            {
                if (!TryReadCoordinate(DhHa, out double ha) || !TryReadCoordinate(DhDha, out double dha))
                    throw new FormatException("Podaj H_A i ΔH.");
                r = HeightIntersectionCalculator.HeightOffset(ha, dha);
            }
            else if (IsDomiarHIntersection)
            {
                if (!TryReadCoordinate(DhHa, out double ha) || !TryReadCoordinate(DhDha, out double dha) ||
                    !TryReadCoordinate(DhHb, out double hb) || !TryReadCoordinate(DhDhb, out double dhb))
                    throw new FormatException("Podaj H i ΔH z obu stanowisk.");
                r = HeightIntersectionCalculator.HeightIntersection(ha, dha, hb, dhb);
            }
            else
            {
                if (!TryReadCoordinate(DhHa, out double ha) || !TryReadCoordinate(DhD, out double d) ||
                    !TryReadCoordinate(DhV, out double v) || !TryReadCoordinate(DhI, out double i) ||
                    !TryReadCoordinate(DhT, out double t))
                    throw new FormatException("Podaj H, D, v, i, t.");
                r = HeightIntersectionCalculator.FromVerticalAngle(ha, d,
                    IntersectionCalculator.ToRadians(v, UseGons), i, t);
            }
            DhResultH = Fmt(r.H); CanSaveDh = true; DhStatus = r.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            DhResultH = ""; CanSaveDh = false; DhStatus = ex.Message;
        }
    }

    public void SaveDomiarHResult()
    {
        if (!CanSaveDh) return;
        string number = DhResultNumber.Trim();
        if (string.IsNullOrWhiteSpace(number)) { DhStatus = LocalizationService.Translate("Podaj numer punktu."); return; }
        int idx = -1;
        for (int i = 0; i < Points.Count; i++)
        {
            if (string.Equals(Points[i].Number, number, StringComparison.Ordinal)) { idx = i; break; }
        }
        if (!TryNormalizeCoordinate(DhResultH, out string nh))
        { DhStatus = LocalizationService.Translate("Zła wysokość."); return; }

        if (idx >= 0)
        {
            var old = Points[idx];
            Points[idx] = old with { H = nh };
        }
        else
        {
            Points.Add(new SurveyPoint(number, "0", "0", nh, "DH"));
        }
        if (!SavePoints(CreateOperationHistoryEntry("Domiar wysokościowy", DhStatus, new { Number = number, H = nh })))
        {
            DhStatus = LocalizationService.Translate("Zapis nieudany.");
            return;
        }
        CloseDomiarHWindow();
        RefreshPointCoordinateDisplays();
    }

    // ── Kalibracja GNSS ──────────────────────────────────────────────────────
    private static readonly string[] KalibracjaModeKeys = ["Helmert 2D", "Afiniczna 2D"];
    public IReadOnlyList<string> KalibracjaModeOptions => KalibracjaModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedKalibracjaMode = KalibracjaModeKeys[0];
    public string SelectedKalibracjaMode
    {
        get => LocalizationService.Translate(_selectedKalibracjaMode);
        set
        {
            string key = KalibracjaModeKeys.FirstOrDefault(m => m == value || LocalizationService.Translate(m) == value) ?? KalibracjaModeKeys[0];
            SetProperty(ref _selectedKalibracjaMode, key);
        }
    }
    public ObservableCollection<GnssCalibrationPairRow> KalibracjaPairs { get; } = [];
    public ObservableCollection<string> KalibracjaResidualLines { get; } = [];
    private string _kalibracjaStatus = ""; public string KalibracjaStatus { get => _kalibracjaStatus; private set => SetProperty(ref _kalibracjaStatus, value); }
    private string _kalibracjaParams = ""; public string KalibracjaParams { get => _kalibracjaParams; private set => SetProperty(ref _kalibracjaParams, value); }
    private bool _canApplyKalibracja; public bool CanApplyKalibracja { get => _canApplyKalibracja; private set => SetProperty(ref _canApplyKalibracja, value); }
    private GnssLocalCalibrationCalculator.CalibrationResult? _lastKalibracja;

    private void OnKalibracjaGnssOpened()
    {
        if (KalibracjaPairs.Count == 0)
        {
            KalibracjaPairs.Add(new GnssCalibrationPairRow());
            KalibracjaPairs.Add(new GnssCalibrationPairRow());
        }
        OnPropertyChanged(nameof(CalcPointChoices));
        CanApplyKalibracja = false;
    }

    public void AddKalibracjaPair() => KalibracjaPairs.Add(new GnssCalibrationPairRow());
    public void RemoveKalibracjaPair(GnssCalibrationPairRow row) => KalibracjaPairs.Remove(row);

    public void FillKalibracjaFromPointNumbers()
    {
        foreach (GnssCalibrationPairRow row in KalibracjaPairs)
        {
            ApplyPointXY(row.GnssPoint, (x, y) => { row.GnssX = x; row.GnssY = y; });
            ApplyPointXY(row.ControlPoint, (x, y) => { row.ControlX = x; row.ControlY = y; });
        }
        KalibracjaStatus = LocalizationService.Translate("Uzupełniono współrzędne z numerów punktów projektu.");
    }

    public void OnKalibracjaGnssPointChanged(GnssCalibrationPairRow row)
    {
        ApplyPointXY(row.GnssPoint, (x, y) => { row.GnssX = x; row.GnssY = y; });
    }

    public void OnKalibracjaControlPointChanged(GnssCalibrationPairRow row)
    {
        ApplyPointXY(row.ControlPoint, (x, y) => { row.ControlX = x; row.ControlY = y; });
    }

    public void FitKalibracja()
    {
        try
        {
            var pairs = new List<GnssLocalCalibrationCalculator.Pair>();
            foreach (GnssCalibrationPairRow row in KalibracjaPairs)
            {
                if (!TryReadCoordinate(row.GnssX, out double gx) || !TryReadCoordinate(row.GnssY, out double gy) ||
                    !TryReadCoordinate(row.ControlX, out double cx) || !TryReadCoordinate(row.ControlY, out double cy))
                    continue;
                pairs.Add(new GnssLocalCalibrationCalculator.Pair(
                    string.IsNullOrWhiteSpace(row.Name) ? row.GnssPoint ?? "?" : row.Name.Trim(),
                    gx, gy, cx, cy));
            }
            _lastKalibracja = _selectedKalibracjaMode == KalibracjaModeKeys[0]
                ? GnssLocalCalibrationCalculator.CalibrateHelmert(pairs)
                : GnssLocalCalibrationCalculator.CalibrateAffine(pairs);
            KalibracjaParams = _lastKalibracja.Value.Summary;
            KalibracjaResidualLines.Clear();
            foreach (var r in _lastKalibracja.Value.Residuals)
                KalibracjaResidualLines.Add($"{r.Name}: vX={r.Vx:F4} vY={r.Vy:F4} vR={r.Vr:F4}");
            CanApplyKalibracja = true;
            KalibracjaStatus = LocalizationService.Translate("Kalibracja OK — przelicz zaznaczone punkty GNSS.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _lastKalibracja = null; CanApplyKalibracja = false;
            KalibracjaStatus = ex.Message;
        }
    }

    public void ApplyKalibracjaToSelected()
    {
        if (_lastKalibracja is null || !CanApplyKalibracja) return;
        if (Points.Count == 0)
        {
            KalibracjaStatus = LocalizationService.Translate("Brak punktów w projekcie.");
            return;
        }

        // Punkty łączne (osnowa) — nie ruszamy; pozostałe traktujemy jako GNSS do przeliczenia.
        var controlNames = new HashSet<string>(
            KalibracjaPairs
                .Select(r => r.ControlPoint)
                .Where(n => !string.IsNullOrWhiteSpace(n))!,
            StringComparer.Ordinal);

        var src = new List<(string Number, double X, double Y)>();
        foreach (var p in Points)
        {
            if (controlNames.Contains(p.Number)) continue;
            if (!TryReadCoordinate(p.X, out double x) || !TryReadCoordinate(p.Y, out double y))
            { KalibracjaStatus = LocalizationService.TranslateFormat("Złe współrzędne: {0}", p.Number); return; }
            src.Add((p.Number, x, y));
        }
        if (src.Count == 0)
        {
            KalibracjaStatus = LocalizationService.Translate("Brak punktów GNSS do przeliczenia (wszystkie to punkty osnowy).");
            return;
        }

        var transformed = GnssLocalCalibrationCalculator.TransformPoints(_lastKalibracja.Value, src);
        var map = transformed.ToDictionary(t => t.Number, t => t, StringComparer.Ordinal);
        var updated = Points.Select(p =>
        {
            if (!map.TryGetValue(p.Number, out var t)) return p;
            return p with
            {
                X = t.X.ToString("R", CultureInfo.InvariantCulture),
                Y = t.Y.ToString("R", CultureInfo.InvariantCulture)
            };
        }).ToList();
        Points.Clear();
        foreach (var p in updated) Points.Add(p);
        if (!SavePoints(CreateOperationHistoryEntry("Kalibracja GNSS", KalibracjaParams, new { Count = src.Count })))
        {
            KalibracjaStatus = LocalizationService.Translate("Zapis nieudany.");
            return;
        }
        KalibracjaStatus = LocalizationService.TranslateFormat("Przeliczono {0} punktów GNSS.", src.Count);
        RefreshPointCoordinateDisplays();
    }

    // ── Raporty klasyczne ────────────────────────────────────────────────────
    public ObservableCollection<string> RaportyEllipseLines { get; } = [];
    private string _raportyProtocol = ""; public string RaportyProtocol { get => _raportyProtocol; private set => SetProperty(ref _raportyProtocol, value); }
    private string _raportyStatus = ""; public string RaportyStatus { get => _raportyStatus; private set => SetProperty(ref _raportyStatus, value); }
    private string _raportySigma0 = ""; public string RaportySigma0 { get => _raportySigma0; private set => SetProperty(ref _raportySigma0, value); }

    private void OnRaportyOpened()
    {
        RaportyStatus = LocalizationService.Translate(
            "Uruchom raport na podstawie bieżących obserwacji i punktów sieci (jak w Wyrównaniu).");
    }

    public void GenerateClassicalReport()
    {
        try
        {
            if (!TryBuildAdjustmentInput(out var points, out var observations, out string? error))
            {
                RaportyProtocol = "";
                RaportyEllipseLines.Clear();
                RaportyStatus = error ?? LocalizationService.Translate("Nie można zbudować układu obserwacji.");
                return;
            }

            var adjustment = NetworkLeastSquaresAdjuster.Adjust(points, observations);
            // Użyj współrzędnych wyrównanych do elips
            var adjustedPoints = points.Select(p =>
            {
                var a = adjustment.Points.First(x => x.Number == p.Number);
                return new NetworkLeastSquaresAdjuster.Point(p.Number, a.X, a.Y, p.IsFixed);
            }).ToList();
            var report = ClassicalReportBuilder.BuildFromAdjustment(adjustment, adjustedPoints, observations);

            RaportySigma0 = Fmt(report.Sigma0);
            RaportyProtocol = report.ProtocolText;
            RaportyEllipseLines.Clear();
            foreach (var e in report.Ellipses)
            {
                double phiGon = e.OrientationRadians * 200.0 / Math.PI;
                RaportyEllipseLines.Add(
                    $"{e.PointNumber}: a={e.SemiMajorMeters:F4} b={e.SemiMinorMeters:F4} φ={phiGon:F2}ᵍ mP={e.Mp:F4}");
            }
            RaportyStatus = report.Summary;

            AdjustmentStatus = adjustment.Summary;
            AdjustmentStats =
                $"n={adjustment.ObservationCount} u={adjustment.UnknownCount} r={adjustment.Redundancy} m₀={adjustment.Sigma0:F4}";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            RaportyProtocol = "";
            RaportyEllipseLines.Clear();
            RaportyStatus = ex.Message;
        }
    }

    // ── Analiza dokładnościowa ───────────────────────────────────────────────
    private static readonly string[] AccConfidenceKeys = ["68% (1σ)", "95%", "99%"];
    public IReadOnlyList<string> AccConfidenceOptions =>
        AccConfidenceKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedAccConfidence = AccConfidenceKeys[1];
    public string SelectedAccConfidence
    {
        get => LocalizationService.Translate(_selectedAccConfidence);
        set
        {
            string key = AccConfidenceKeys.FirstOrDefault(m =>
                m == value || LocalizationService.Translate(m) == value) ?? AccConfidenceKeys[1];
            SetProperty(ref _selectedAccConfidence, key);
        }
    }

    public ObservableCollection<string> AccPointLines { get; } = [];
    public ObservableCollection<string> AccRelativeLines { get; } = [];
    private string _accProtocol = ""; public string AccProtocol { get => _accProtocol; private set => SetProperty(ref _accProtocol, value); }
    private string _accStatus = ""; public string AccStatus { get => _accStatus; private set => SetProperty(ref _accStatus, value); }
    private string _accSigma0 = ""; public string AccSigma0 { get => _accSigma0; private set => SetProperty(ref _accSigma0, value); }
    private string _accPairA = ""; public string AccPairA { get => _accPairA; set => SetProperty(ref _accPairA, value); }
    private string _accPairB = ""; public string AccPairB { get => _accPairB; set => SetProperty(ref _accPairB, value); }

    private void OnAnalizaDokladnosciowaOpened()
    {
        AccStatus = LocalizationService.Translate(
            "Oblicza elipsy / mP / dokładność względną z Qxx po wyrównaniu MNW (jak Raporty klasyczne).");
    }

    private static double AccConfidenceLevelFromKey(string key) => key switch
    {
        "68% (1σ)" => 1.0 - Math.Exp(-0.5), // ≈ 0.393 — actually 1σ circular; use scale=1 via special
        "99%" => 0.99,
        _ => 0.95
    };

    public void RunAnalizaDokladnosciowa()
    {
        try
        {
            if (!TryBuildAdjustmentInput(out var points, out var observations, out string? error))
            {
                AccProtocol = "";
                AccPointLines.Clear();
                AccRelativeLines.Clear();
                AccStatus = error ?? LocalizationService.Translate("Nie można zbudować układu obserwacji.");
                return;
            }

            var adjustment = NetworkLeastSquaresAdjuster.Adjust(points, observations);
            var adjustedPoints = points.Select(p =>
            {
                var a = adjustment.Points.First(x => x.Number == p.Number);
                return new NetworkLeastSquaresAdjuster.Point(p.Number, a.X, a.Y, p.IsFixed);
            }).ToList();

            double level = AccConfidenceLevelFromKey(_selectedAccConfidence);
            // Dla „68% (1σ)” wymuszamy skalę 1.0 przez poziom odpowiadający χ²=1 → p=1−e^{−0.5}
            if (_selectedAccConfidence == AccConfidenceKeys[0])
                level = 1.0 - Math.Exp(-0.5);

            List<(string A, string B)>? pairs = null;
            if (!string.IsNullOrWhiteSpace(AccPairA) && !string.IsNullOrWhiteSpace(AccPairB))
                pairs = [(AccPairA.Trim(), AccPairB.Trim())];

            var result = AccuracyAnalysisService.AnalyzeFromMnw(
                adjustment, adjustedPoints, observations, level, pairs);

            AccSigma0 = Fmt(result.Sigma0);
            AccProtocol = result.Protocol;
            AccPointLines.Clear();
            foreach (var p in result.Points)
            {
                double phiGon = p.OrientationRadians * 200.0 / Math.PI;
                AccPointLines.Add(
                    $"{p.PointNumber}: a={p.SemiMajor:F4} b={p.SemiMinor:F4} φ={phiGon:F2}ᵍ mP={p.Mp:F4}");
            }
            AccRelativeLines.Clear();
            foreach (var r in result.Relatives)
            {
                AccRelativeLines.Add(
                    $"{r.PointA}→{r.PointB}: d={r.DistanceMeters:F3} md={r.Md:F4} ({r.RelativePpm:F1} ppm) mPΔ={r.MpRel:F4}");
            }
            AccStatus = result.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            AccProtocol = "";
            AccPointLines.Clear();
            AccRelativeLines.Clear();
            AccStatus = ex.Message;
        }
    }

    // ── Analiza statystyczna ─────────────────────────────────────────────────
    private string _statAprioriSigma = "1"; public string StatAprioriSigma { get => _statAprioriSigma; set => SetProperty(ref _statAprioriSigma, value); }
    private string _statManualResiduals = ""; public string StatManualResiduals { get => _statManualResiduals; set => SetProperty(ref _statManualResiduals, value); }
    private string _statProtocol = ""; public string StatProtocol { get => _statProtocol; private set => SetProperty(ref _statProtocol, value); }
    private string _statStatus = ""; public string StatStatus { get => _statStatus; private set => SetProperty(ref _statStatus, value); }
    public ObservableCollection<string> StatOutlierLines { get; } = [];

    private void OnAnalizaStatystycznaOpened()
    {
        StatStatus = LocalizationService.Translate(
            "Analiza residuów MNW (3σ / τ / Baarda, χ² m₀, normalność) albo wklejonych wartości v/σ.");
    }

    public void RunAnalizaStatystycznaMnw()
    {
        try
        {
            if (!TryBuildAdjustmentInput(out var points, out var observations, out string? error))
            {
                StatProtocol = "";
                StatOutlierLines.Clear();
                StatStatus = error ?? LocalizationService.Translate("Nie można zbudować układu obserwacji.");
                return;
            }

            var adjustment = NetworkLeastSquaresAdjuster.Adjust(points, observations);
            var adjustedPoints = points.Select(p =>
            {
                var a = adjustment.Points.First(x => x.Number == p.Number);
                return new NetworkLeastSquaresAdjuster.Point(p.Number, a.X, a.Y, p.IsFixed);
            }).ToList();
            double[] qvv = NetworkLeastSquaresAdjuster.ComputeObservationQvv(adjustedPoints, observations);
            TryReadCoordinate(StatAprioriSigma, out double apriori);
            if (!(apriori > 0)) apriori = 1;

            var result = StatisticalGeodesyToolkit.AnalyzeFromMnw(
                adjustment, qvv, aprioriSigma0: apriori);
            ApplyStatResult(result);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            StatProtocol = "";
            StatOutlierLines.Clear();
            StatStatus = ex.Message;
        }
    }

    public void RunAnalizaStatystycznaManual()
    {
        try
        {
            var values = ParseManualResiduals(StatManualResiduals);
            if (values.Count < 3)
                throw new ArgumentException("Podaj co najmniej 3 liczby (v/σ), rozdzielone spacją / przecinkiem / średnikiem.");

            TryReadCoordinate(StatAprioriSigma, out double apriori);
            if (!(apriori > 0)) apriori = 1;
            var result = StatisticalGeodesyToolkit.AnalyzeResiduals(values, aprioriSigma0: apriori);
            ApplyStatResult(result);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            StatProtocol = "";
            StatOutlierLines.Clear();
            StatStatus = ex.Message;
        }
    }

    private void ApplyStatResult(StatisticalGeodesyToolkit.AnalysisResult result)
    {
        StatProtocol = result.Protocol;
        StatStatus = result.Summary;
        StatOutlierLines.Clear();
        foreach (var h in result.ThreeSigma.Where(x => x.IsOutlier)
                     .Concat(result.TauTest.Where(x => x.IsOutlier))
                     .Concat(result.Baarda.Where(x => x.IsOutlier))
                     .GroupBy(x => x.Label)
                     .Select(g => g.First()))
        {
            StatOutlierLines.Add(
                $"{h.TestName}: {h.Label}  stat={h.Statistic:F3} > {h.Critical:F3}");
        }
    }

    private static List<double> ParseManualResiduals(string text)
    {
        var list = new List<double>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        foreach (string part in text.Split([' ', '\t', '\r', '\n', ',', ';'],
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string s = part.Replace(',', '.');
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                list.Add(v);
        }
        return list;
    }

    // ── Wolne stanowisko ─────────────────────────────────────────────────────
    private static readonly string[] WolneStanowiskoModeKeys = ["Kątowa", "Liniowa", "Mieszana"];
    public IReadOnlyList<string> WolneStanowiskoModeOptions =>
        WolneStanowiskoModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedWolneStanowiskoMode = WolneStanowiskoModeKeys[0];
    public string SelectedWolneStanowiskoMode
    {
        get => LocalizationService.Translate(_selectedWolneStanowiskoMode);
        set
        {
            string key = WolneStanowiskoModeKeys.FirstOrDefault(m =>
                m == value || LocalizationService.Translate(m) == value) ?? WolneStanowiskoModeKeys[0];
            SetProperty(ref _selectedWolneStanowiskoMode, key);
        }
    }

    private static readonly string[] FreeStationObsKindKeys = ["Kierunek", "Odległość", "Kąt"];
    public IReadOnlyList<string> FreeStationObsKindOptions =>
        FreeStationObsKindKeys.Select(LocalizationService.Translate).ToArray();

    public ObservableCollection<FreeStationObsRow> FreeStationObservations { get; } = [];
    public ObservableCollection<FreeStationShotRow> FreeStationShots { get; } = [];
    public ObservableCollection<string> FreeStationResidualLines { get; } = [];

    private string _wsStationNumber = ""; public string WsStationNumber { get => _wsStationNumber; set => SetProperty(ref _wsStationNumber, value); }
    private string _wsStationCode = "WS"; public string WsStationCode { get => _wsStationCode; set => SetProperty(ref _wsStationCode, value); }
    private string _wsResultX = ""; public string WsResultX { get => _wsResultX; private set => SetProperty(ref _wsResultX, value); }
    private string _wsResultY = ""; public string WsResultY { get => _wsResultY; private set => SetProperty(ref _wsResultY, value); }
    private string _wsSigma0 = ""; public string WsSigma0 { get => _wsSigma0; private set => SetProperty(ref _wsSigma0, value); }
    private string _wsEllipse = ""; public string WsEllipse { get => _wsEllipse; private set => SetProperty(ref _wsEllipse, value); }
    private string _wsOrientation = ""; public string WsOrientation { get => _wsOrientation; private set => SetProperty(ref _wsOrientation, value); }
    private string _wsProtocol = ""; public string WsProtocol { get => _wsProtocol; private set => SetProperty(ref _wsProtocol, value); }
    private string _wsStatus = ""; public string WsStatus { get => _wsStatus; private set => SetProperty(ref _wsStatus, value); }
    private bool _canSaveWs; public bool CanSaveWs { get => _canSaveWs; private set => SetProperty(ref _canSaveWs, value); }
    private bool _wsShotsAreAzimuth; public bool WsShotsAreAzimuth { get => _wsShotsAreAzimuth; set => SetProperty(ref _wsShotsAreAzimuth, value); }
    private FreeStationCalculator.Result? _lastWsResult;

    private void OnWolneStanowiskoOpened()
    {
        if (FreeStationObservations.Count == 0)
        {
            AddFreeStationObservation();
            AddFreeStationObservation();
            AddFreeStationObservation();
        }
        if (string.IsNullOrWhiteSpace(WsStationNumber))
            WsStationNumber = GetNextAvailablePointNumber();
        OnPropertyChanged(nameof(CalcPointChoices));
        OnPropertyChanged(nameof(FreeStationObsKindOptions));
        WsStatus = LocalizationService.Translate(
            "Podaj cele nawiązania + obserwacje (kierunki/odległości/kąty). Opcjonalnie: polary do punktów nowych.");
    }

    public void AddFreeStationObservation()
    {
        FreeStationObservations.Add(new FreeStationObsRow
        {
            Kind = FreeStationObsKindKeys[0],
            Sigma = UseGons ? "0.3" : "0.005"
        });
    }

    public void RemoveFreeStationObservation(FreeStationObsRow row) =>
        FreeStationObservations.Remove(row);

    public void FillFreeStationObsFromPoint(FreeStationObsRow row)
    {
        ApplyPointXY(row.TargetPoint, (x, y) =>
        {
            row.X = x;
            row.Y = y;
            if (string.IsNullOrWhiteSpace(row.TargetName) && !string.IsNullOrWhiteSpace(row.TargetPoint))
                row.TargetName = row.TargetPoint!;
        });
    }

    public void FillAllFreeStationObsFromPoints()
    {
        foreach (FreeStationObsRow row in FreeStationObservations)
            FillFreeStationObsFromPoint(row);
        WsStatus = LocalizationService.Translate("Uzupełniono X/Y z numerów punktów projektu.");
    }

    public void AddFreeStationShot()
    {
        FreeStationShots.Add(new FreeStationShotRow
        {
            Number = GetNextAvailablePointNumber(),
            Code = "WS"
        });
    }

    public void RemoveFreeStationShot(FreeStationShotRow row) =>
        FreeStationShots.Remove(row);

    public void RunWolneStanowisko()
    {
        try
        {
            var mode = _selectedWolneStanowiskoMode switch
            {
                "Liniowa" => FreeStationCalculator.Mode.Linear,
                "Mieszana" => FreeStationCalculator.Mode.Mixed,
                _ => FreeStationCalculator.Mode.Angular
            };

            var controls = new List<FreeStationCalculator.ControlTarget>();
            var observations = new List<FreeStationCalculator.Observation>();
            var nameSet = new HashSet<string>(StringComparer.Ordinal);

            foreach (FreeStationObsRow row in FreeStationObservations)
            {
                if (!string.IsNullOrWhiteSpace(row.TargetPoint) &&
                    (string.IsNullOrWhiteSpace(row.X) || string.IsNullOrWhiteSpace(row.Y)))
                    FillFreeStationObsFromPoint(row);

                string name = string.IsNullOrWhiteSpace(row.TargetName)
                    ? row.TargetPoint?.Trim() ?? ""
                    : row.TargetName.Trim();
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                if (!TryReadCoordinate(row.X, out double x) || !TryReadCoordinate(row.Y, out double y))
                    throw new FormatException($"Cel „{name}”: podaj X/Y.");
                if (!TryReadCoordinate(row.Value, out double val))
                    throw new FormatException($"Cel „{name}”: podaj wartość obserwacji.");

                string kindKey = FreeStationObsKindKeys.FirstOrDefault(k =>
                    k == row.Kind || LocalizationService.Translate(k) == row.Kind) ?? FreeStationObsKindKeys[0];

                double defaultSigma = kindKey == "Odległość"
                    ? 0.005
                    : (UseGons ? IntersectionCalculator.ToRadians(0.3, true) : IntersectionCalculator.ToRadians(0.005, false));
                double sigma = TryReadCoordinate(row.Sigma, out double sigRaw)
                    ? (kindKey == "Odległość" ? sigRaw : IntersectionCalculator.ToRadians(sigRaw, UseGons))
                    : defaultSigma;

                if (nameSet.Add(name))
                    controls.Add(new FreeStationCalculator.ControlTarget(name, x, y));

                FreeStationCalculator.ObservationKind kind = kindKey switch
                {
                    "Odległość" => FreeStationCalculator.ObservationKind.Distance,
                    "Kąt" => FreeStationCalculator.ObservationKind.Angle,
                    _ => FreeStationCalculator.ObservationKind.Direction
                };

                double value = kind == FreeStationCalculator.ObservationKind.Distance
                    ? val
                    : IntersectionCalculator.ToRadians(val, UseGons);

                string? refName = null;
                if (kind == FreeStationCalculator.ObservationKind.Angle)
                {
                    refName = string.IsNullOrWhiteSpace(row.ReferenceName)
                        ? row.ReferencePoint?.Trim()
                        : row.ReferenceName.Trim();
                    if (string.IsNullOrWhiteSpace(refName))
                        throw new FormatException($"Kąt do „{name}”: podaj punkt odniesienia.");
                    // Odniesienie musi być wśród controls — dodaj jeśli wybrano z listy
                    if (!nameSet.Contains(refName))
                    {
                        SurveyPoint? rp = Points.FirstOrDefault(p =>
                            string.Equals(p.Number, refName, StringComparison.Ordinal));
                        if (rp is null ||
                            !TryReadCoordinate(rp.X, out double rx) ||
                            !TryReadCoordinate(rp.Y, out double ry))
                            throw new FormatException($"Odniesienie „{refName}” bez współrzędnych w projekcie.");
                        nameSet.Add(refName);
                        controls.Add(new FreeStationCalculator.ControlTarget(refName, rx, ry));
                    }
                }

                observations.Add(new FreeStationCalculator.Observation(kind, name, refName, value, sigma));
            }

            var shots = new List<FreeStationCalculator.PolarShot>();
            foreach (FreeStationShotRow shot in FreeStationShots)
            {
                if (string.IsNullOrWhiteSpace(shot.Number)) continue;
                if (!TryReadCoordinate(shot.Angle, out double ang) ||
                    !TryReadCoordinate(shot.Distance, out double dist))
                    continue;
                double? h = TryReadCoordinate(shot.H, out double hv) ? hv : null;
                shots.Add(new FreeStationCalculator.PolarShot(
                    shot.Number.Trim(),
                    string.IsNullOrWhiteSpace(shot.Code) ? "WS" : shot.Code.Trim(),
                    IntersectionCalculator.ToRadians(ang, UseGons),
                    dist,
                    h));
            }

            _lastWsResult = FreeStationCalculator.Adjust(
                mode, controls, observations, shots, WsShotsAreAzimuth);

            var r = _lastWsResult.Value;
            WsResultX = Fmt(r.StationX);
            WsResultY = Fmt(r.StationY);
            WsSigma0 = Fmt(r.Sigma0);
            WsOrientation = r.OrientationRadians is double oz
                ? Fmt(oz * (UseGons ? 200.0 / Math.PI : 180.0 / Math.PI))
                : "";
            WsEllipse = r.Ellipse is FreeStationCalculator.ErrorEllipse e
                ? $"a={e.SemiMajorMeters:F4} b={e.SemiMinorMeters:F4} φ={e.OrientationRadians * 200.0 / Math.PI:F2}ᵍ mP={e.Mp:F4}"
                : LocalizationService.Translate("(brak elipsy)");
            WsProtocol = r.Protocol;
            FreeStationResidualLines.Clear();
            foreach (var res in r.Residuals)
            {
                string v = res.Kind == FreeStationCalculator.ObservationKind.Distance
                    ? $"v={res.Correction:F4} m"
                    : $"v={res.Correction * (UseGons ? 200.0 / Math.PI : 180.0 / Math.PI):F4}";
                FreeStationResidualLines.Add($"{res.Kind} → {res.Target}: {v}");
            }
            foreach (var np in r.NewPoints)
            {
                FreeStationShotRow? row = FreeStationShots.FirstOrDefault(s =>
                    string.Equals(s.Number, np.Number, StringComparison.Ordinal));
                if (row is not null)
                {
                    row.ResultX = Fmt(np.X);
                    row.ResultY = Fmt(np.Y);
                }
            }
            CanSaveWs = true;
            WsStatus = r.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            _lastWsResult = null;
            CanSaveWs = false;
            WsResultX = WsResultY = WsSigma0 = WsEllipse = WsOrientation = WsProtocol = "";
            FreeStationResidualLines.Clear();
            WsStatus = ex.Message;
        }
    }

    public void SaveWolneStanowiskoResult()
    {
        if (!CanSaveWs || _lastWsResult is null)
        {
            WsStatus = LocalizationService.Translate("Brak poprawnego wyniku.");
            return;
        }

        var r = _lastWsResult.Value;
        if (!TryAddResultPoint(WsStationNumber, Fmt(r.StationX), Fmt(r.StationY), "", WsStationCode,
                "Wolne stanowisko", $"Wolne stanowisko {WsStationNumber.Trim()}: {r.Summary}"))
        {
            WsStatus = LocalizationService.Translate("Nie udało się zapisać stanowiska (numer zajęty?).");
            return;
        }

        int saved = 0;
        foreach (var np in r.NewPoints)
        {
            string h = np.H is double hh ? Fmt(hh) : "";
            if (TryAddResultPoint(np.Number, Fmt(np.X), Fmt(np.Y), h, np.Code,
                    "Wolne stanowisko — punkt nowy",
                    $"Punkt {np.Number} ze stanowiska {WsStationNumber.Trim()}."))
                saved++;
        }

        WsStatus = LocalizationService.TranslateFormat(
            "Zapisano stanowisko i {0} punktów nowych.", saved);
        CloseWolneStanowiskoWindow();
    }

    // ── Redukcje odległości ──────────────────────────────────────────────────
    private static readonly string[] RedukcjeInclineModeKeys =
        ["Już pozioma", "Kąt zenitalny", "ΔH (przewyższenie)"];
    public IReadOnlyList<string> RedukcjeInclineModeOptions =>
        RedukcjeInclineModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedRedukcjeInclineMode = RedukcjeInclineModeKeys[1];
    public string SelectedRedukcjeInclineMode
    {
        get => LocalizationService.Translate(_selectedRedukcjeInclineMode);
        set
        {
            string key = RedukcjeInclineModeKeys.FirstOrDefault(m =>
                m == value || LocalizationService.Translate(m) == value) ?? RedukcjeInclineModeKeys[0];
            if (SetProperty(ref _selectedRedukcjeInclineMode, key))
            {
                OnPropertyChanged(nameof(IsRedukcjeZenith));
                OnPropertyChanged(nameof(IsRedukcjeDeltaH));
                RecalculateRedukcje();
            }
        }
    }
    public bool IsRedukcjeZenith => _selectedRedukcjeInclineMode == RedukcjeInclineModeKeys[1];
    public bool IsRedukcjeDeltaH => _selectedRedukcjeInclineMode == RedukcjeInclineModeKeys[2];

    private string _redSlope = ""; public string RedSlope { get => _redSlope; set { if (SetProperty(ref _redSlope, value)) RecalculateRedukcje(); } }
    private string _redZenith = "100"; public string RedZenith { get => _redZenith; set { if (SetProperty(ref _redZenith, value)) RecalculateRedukcje(); } }
    private string _redDeltaH = ""; public string RedDeltaH { get => _redDeltaH; set { if (SetProperty(ref _redDeltaH, value)) RecalculateRedukcje(); } }
    private string _redMeanH = "0"; public string RedMeanH { get => _redMeanH; set { if (SetProperty(ref _redMeanH, value)) RecalculateRedukcje(); } }
    private string _redEarthR = "6371000"; public string RedEarthR { get => _redEarthR; set { if (SetProperty(ref _redEarthR, value)) RecalculateRedukcje(); } }
    private string _redPpm = "0"; public string RedPpm { get => _redPpm; set { if (SetProperty(ref _redPpm, value)) RecalculateRedukcje(); } }
    private string _redRefractionK = ""; public string RedRefractionK { get => _redRefractionK; set { if (SetProperty(ref _redRefractionK, value)) RecalculateRedukcje(); } }
    private string _redScale = "1"; public string RedScale { get => _redScale; set { if (SetProperty(ref _redScale, value)) RecalculateRedukcje(); } }
    private string _redPrism = "0"; public string RedPrism { get => _redPrism; set { if (SetProperty(ref _redPrism, value)) RecalculateRedukcje(); } }
    private string _redAdditive = "0"; public string RedAdditive { get => _redAdditive; set { if (SetProperty(ref _redAdditive, value)) RecalculateRedukcje(); } }
    private bool _redApplyRefLevel = true;
    public bool RedApplyRefLevel
    {
        get => _redApplyRefLevel;
        set { if (SetProperty(ref _redApplyRefLevel, value)) RecalculateRedukcje(); }
    }

    private string _redHorizontal = ""; public string RedHorizontal { get => _redHorizontal; private set => SetProperty(ref _redHorizontal, value); }
    private string _redAtRef = ""; public string RedAtRef { get => _redAtRef; private set => SetProperty(ref _redAtRef, value); }
    private string _redAtm = ""; public string RedAtm { get => _redAtm; private set => SetProperty(ref _redAtm, value); }
    private string _redFinal = ""; public string RedFinal { get => _redFinal; private set => SetProperty(ref _redFinal, value); }
    private string _redProtocol = ""; public string RedProtocol { get => _redProtocol; private set => SetProperty(ref _redProtocol, value); }
    private string _redStatus = ""; public string RedStatus { get => _redStatus; private set => SetProperty(ref _redStatus, value); }

    private void OnRedukcjeOpened()
    {
        RecalculateRedukcje();
    }

    private void RecalculateRedukcje()
    {
        try
        {
            if (!TryReadCoordinate(RedSlope, out double slope))
            {
                ClearRedukcje(LocalizationService.Translate("Podaj odległość skośną / mierzoną."));
                return;
            }

            double? zenith = null;
            double? dh = null;
            if (IsRedukcjeZenith)
            {
                if (!TryReadCoordinate(RedZenith, out double zVal))
                {
                    ClearRedukcje(LocalizationService.Translate("Podaj kąt zenitalny."));
                    return;
                }
                zenith = IntersectionCalculator.ToRadians(zVal, UseGons);
            }
            else if (IsRedukcjeDeltaH)
            {
                if (!TryReadCoordinate(RedDeltaH, out double dhv))
                {
                    ClearRedukcje(LocalizationService.Translate("Podaj ΔH."));
                    return;
                }
                dh = dhv;
            }

            TryReadCoordinate(RedMeanH, out double meanH);
            TryReadCoordinate(RedEarthR, out double earthR);
            if (!(earthR > 0)) earthR = DistanceReductionCalculator.DefaultEarthRadiusMeters;
            TryReadCoordinate(RedPpm, out double ppm);
            if (!TryReadCoordinate(RedScale, out double scale) || !(scale > 0)) scale = 1.0;
            TryReadCoordinate(RedPrism, out double prism);
            TryReadCoordinate(RedAdditive, out double additive);
            double? refractionK = null;
            if (!string.IsNullOrWhiteSpace(RedRefractionK) && TryReadCoordinate(RedRefractionK, out double kVal))
                refractionK = kVal;

            var r = DistanceReductionCalculator.Reduce(
                slope, zenith, dh, meanH, earthR, ppm, scale, prism, additive, RedApplyRefLevel, refractionK);

            RedHorizontal = Fmt(r.HorizontalDistance);
            RedAtRef = Fmt(r.DistanceAtReferenceLevel);
            RedAtm = Fmt(r.AtmosphericCorrected);
            RedFinal = Fmt(r.FinalDistance);
            RedProtocol = r.Protocol;
            RedStatus = r.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ClearRedukcje(ex.Message);
        }
    }

    private void ClearRedukcje(string msg)
    {
        RedHorizontal = RedAtRef = RedAtm = RedFinal = RedProtocol = "";
        RedStatus = LocalizationService.Translate(msg);
    }

    // ── Wcięcie przestrzenne ─────────────────────────────────────────────────
    private static readonly string[] WcieciePrzestrzenneModeKeys = ["Wcięcie (punkt)", "Stanowisko 3D"];
    public IReadOnlyList<string> WcieciePrzestrzenneModeOptions =>
        WcieciePrzestrzenneModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedWcieciePrzestrzenneMode = WcieciePrzestrzenneModeKeys[0];
    public string SelectedWcieciePrzestrzenneMode
    {
        get => LocalizationService.Translate(_selectedWcieciePrzestrzenneMode);
        set
        {
            string key = WcieciePrzestrzenneModeKeys.FirstOrDefault(m =>
                m == value || LocalizationService.Translate(m) == value) ?? WcieciePrzestrzenneModeKeys[0];
            SetProperty(ref _selectedWcieciePrzestrzenneMode, key);
        }
    }

    public ObservableCollection<SpatialIntersectionObsRow> SpatialIntersectionObservations { get; } = [];
    public ObservableCollection<string> SpatialIntersectionResidualLines { get; } = [];

    private string _wpResultNumber = ""; public string WpResultNumber { get => _wpResultNumber; set => SetProperty(ref _wpResultNumber, value); }
    private string _wpResultCode = "WP"; public string WpResultCode { get => _wpResultCode; set => SetProperty(ref _wpResultCode, value); }
    private string _wpResultX = ""; public string WpResultX { get => _wpResultX; private set => SetProperty(ref _wpResultX, value); }
    private string _wpResultY = ""; public string WpResultY { get => _wpResultY; private set => SetProperty(ref _wpResultY, value); }
    private string _wpResultH = ""; public string WpResultH { get => _wpResultH; private set => SetProperty(ref _wpResultH, value); }
    private string _wpSigma0 = ""; public string WpSigma0 { get => _wpSigma0; private set => SetProperty(ref _wpSigma0, value); }
    private string _wpOrientation = ""; public string WpOrientation { get => _wpOrientation; private set => SetProperty(ref _wpOrientation, value); }
    private string _wpPrecision = ""; public string WpPrecision { get => _wpPrecision; private set => SetProperty(ref _wpPrecision, value); }
    private string _wpProtocol = ""; public string WpProtocol { get => _wpProtocol; private set => SetProperty(ref _wpProtocol, value); }
    private string _wpStatus = ""; public string WpStatus { get => _wpStatus; private set => SetProperty(ref _wpStatus, value); }
    private bool _canSaveWp; public bool CanSaveWp { get => _canSaveWp; private set => SetProperty(ref _canSaveWp, value); }
    private SpatialIntersectionCalculator.Result? _lastWpResult;

    private void OnWcieciePrzestrzenneOpened()
    {
        if (SpatialIntersectionObservations.Count == 0)
        {
            AddSpatialIntersectionObservation();
            AddSpatialIntersectionObservation();
        }
        if (string.IsNullOrWhiteSpace(WpResultNumber))
            WpResultNumber = GetNextAvailablePointNumber();
        OnPropertyChanged(nameof(CalcPointChoices));
        OnPropertyChanged(nameof(WcieciePrzestrzenneModeOptions));
        WpStatus = LocalizationService.Translate(
            "Podaj punkty znane + kierunek (azymut / limbus), zenit i/lub odległość skośną. Tryb: wcięcie lub stanowisko 3D.");
    }

    public void AddSpatialIntersectionObservation()
    {
        SpatialIntersectionObservations.Add(new SpatialIntersectionObsRow
        {
            SigmaDir = UseGons ? "0.3" : "0.005",
            SigmaZenith = UseGons ? "0.3" : "0.005",
            SigmaSlope = "0.005",
            InstrumentHeight = "1.5",
            TargetHeight = "0"
        });
    }

    public void RemoveSpatialIntersectionObservation(SpatialIntersectionObsRow row) =>
        SpatialIntersectionObservations.Remove(row);

    public void FillSpatialIntersectionObsFromPoint(SpatialIntersectionObsRow row)
    {
        ApplyPointXYH(row.PointNumber, (x, y, h) =>
        {
            row.X = x;
            row.Y = y;
            if (!string.IsNullOrEmpty(h)) row.H = h;
            if (string.IsNullOrWhiteSpace(row.Name) && !string.IsNullOrWhiteSpace(row.PointNumber))
                row.Name = row.PointNumber!;
        });
    }

    public void FillAllSpatialIntersectionObsFromPoints()
    {
        foreach (SpatialIntersectionObsRow row in SpatialIntersectionObservations)
            FillSpatialIntersectionObsFromPoint(row);
        WpStatus = LocalizationService.Translate("Uzupełniono X/Y/H z numerów punktów projektu.");
    }

    public void RunWcieciePrzestrzenne()
    {
        try
        {
            var mode = _selectedWcieciePrzestrzenneMode == WcieciePrzestrzenneModeKeys[1]
                ? SpatialIntersectionCalculator.Mode.FreeStation3D
                : SpatialIntersectionCalculator.Mode.Intersection;

            var controls = new List<SpatialIntersectionCalculator.ControlPoint3D>();
            var observations = new List<SpatialIntersectionCalculator.SpatialObservation>();
            var nameSet = new HashSet<string>(StringComparer.Ordinal);

            foreach (SpatialIntersectionObsRow row in SpatialIntersectionObservations)
            {
                if (!string.IsNullOrWhiteSpace(row.PointNumber) &&
                    (string.IsNullOrWhiteSpace(row.X) || string.IsNullOrWhiteSpace(row.Y) || string.IsNullOrWhiteSpace(row.H)))
                    FillSpatialIntersectionObsFromPoint(row);

                string name = string.IsNullOrWhiteSpace(row.Name)
                    ? row.PointNumber?.Trim() ?? ""
                    : row.Name.Trim();
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                if (!TryReadCoordinate(row.X, out double x) ||
                    !TryReadCoordinate(row.Y, out double y) ||
                    !TryReadCoordinate(row.H, out double h))
                    throw new FormatException($"Punkt „{name}”: podaj X/Y/H.");

                bool hasDir = TryReadCoordinate(row.Direction, out double dirVal);
                bool hasZen = TryReadCoordinate(row.Zenith, out double zenVal);
                bool hasSlope = TryReadCoordinate(row.Slope, out double slopeVal);
                if (!hasDir && !hasZen && !hasSlope)
                    continue;

                if (!TryReadCoordinate(row.InstrumentHeight, out double ih)) ih = 0;
                if (!TryReadCoordinate(row.TargetHeight, out double th)) th = 0;

                double defAng = UseGons
                    ? IntersectionCalculator.ToRadians(0.3, true)
                    : IntersectionCalculator.ToRadians(0.005, false);
                double sigmaDir = TryReadCoordinate(row.SigmaDir, out double sd)
                    ? IntersectionCalculator.ToRadians(sd, UseGons) : defAng;
                double sigmaZen = TryReadCoordinate(row.SigmaZenith, out double sz)
                    ? IntersectionCalculator.ToRadians(sz, UseGons) : defAng;
                double sigmaSlope = TryReadCoordinate(row.SigmaSlope, out double ss) ? ss : 0.005;

                if (nameSet.Add(name))
                    controls.Add(new SpatialIntersectionCalculator.ControlPoint3D(name, x, y, h));

                observations.Add(new SpatialIntersectionCalculator.SpatialObservation(
                    name,
                    hasDir ? IntersectionCalculator.ToRadians(dirVal, UseGons) : null,
                    hasZen ? IntersectionCalculator.ToRadians(zenVal, UseGons) : null,
                    hasSlope ? slopeVal : null,
                    ih, th, sigmaDir, sigmaZen, sigmaSlope));
            }

            _lastWpResult = SpatialIntersectionCalculator.Adjust(mode, controls, observations);
            var r = _lastWpResult.Value;
            WpResultX = Fmt(r.X);
            WpResultY = Fmt(r.Y);
            WpResultH = Fmt(r.H);
            WpSigma0 = Fmt(r.Sigma0);
            WpOrientation = r.OrientationRadians is double oz
                ? Fmt(oz * (UseGons ? 200.0 / Math.PI : 180.0 / Math.PI))
                : "";
            WpPrecision = $"mX={r.Mx:F4} mY={r.My:F4} mH={r.Mh:F4} mP={r.Mp:F4}";
            WpProtocol = r.Protocol;
            SpatialIntersectionResidualLines.Clear();
            foreach (var res in r.Residuals)
            {
                string v = res.Kind == SpatialIntersectionCalculator.ObservationKind.SlopeDistance
                    ? $"v={res.Correction:F4} m"
                    : $"v={res.Correction * (UseGons ? 200.0 / Math.PI : 180.0 / Math.PI):F4}";
                SpatialIntersectionResidualLines.Add($"{res.Kind} → {res.ControlName}: {v}");
            }
            CanSaveWp = true;
            WpStatus = r.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            _lastWpResult = null;
            CanSaveWp = false;
            WpResultX = WpResultY = WpResultH = WpSigma0 = WpOrientation = WpPrecision = WpProtocol = "";
            SpatialIntersectionResidualLines.Clear();
            WpStatus = ex.Message;
        }
    }

    public void SaveWcieciePrzestrzenneResult()
    {
        if (!CanSaveWp || _lastWpResult is null)
        {
            WpStatus = LocalizationService.Translate("Brak poprawnego wyniku.");
            return;
        }

        var r = _lastWpResult.Value;
        if (!TryAddResultPoint(WpResultNumber, Fmt(r.X), Fmt(r.Y), Fmt(r.H), WpResultCode,
                "Wcięcie przestrzenne", r.Summary))
        {
            WpStatus = LocalizationService.Translate("Nie udało się zapisać punktu (numer zajęty lub błąd).");
            return;
        }

        WpStatus = LocalizationService.Translate("Zapisano punkt: ") + WpResultNumber;
        CloseWcieciePrzestrzenneWindow();
    }

    // ── Fotogrametryczne wcięcie przestrzenne ────────────────────────────────
    public ObservableCollection<PhotoSpaceRayRow> PhotoSpaceRays { get; } = [];
    public ObservableCollection<string> PhotoSpaceResidualLines { get; } = [];

    private string _fpResultNumber = ""; public string FpResultNumber { get => _fpResultNumber; set => SetProperty(ref _fpResultNumber, value); }
    private string _fpResultCode = "FP"; public string FpResultCode { get => _fpResultCode; set => SetProperty(ref _fpResultCode, value); }
    private string _fpResultX = ""; public string FpResultX { get => _fpResultX; private set => SetProperty(ref _fpResultX, value); }
    private string _fpResultY = ""; public string FpResultY { get => _fpResultY; private set => SetProperty(ref _fpResultY, value); }
    private string _fpResultZ = ""; public string FpResultZ { get => _fpResultZ; private set => SetProperty(ref _fpResultZ, value); }
    private string _fpSigma0 = ""; public string FpSigma0 { get => _fpSigma0; private set => SetProperty(ref _fpSigma0, value); }
    private string _fpRms = ""; public string FpRms { get => _fpRms; private set => SetProperty(ref _fpRms, value); }
    private string _fpPrecision = ""; public string FpPrecision { get => _fpPrecision; private set => SetProperty(ref _fpPrecision, value); }
    private string _fpProtocol = ""; public string FpProtocol { get => _fpProtocol; private set => SetProperty(ref _fpProtocol, value); }
    private string _fpStatus = ""; public string FpStatus { get => _fpStatus; private set => SetProperty(ref _fpStatus, value); }
    private bool _canSaveFp; public bool CanSaveFp { get => _canSaveFp; private set => SetProperty(ref _canSaveFp, value); }
    private PhotogrammetricSpaceIntersectionCalculator.Result? _lastFpResult;

    private void OnFotoWcieciePrzestrzenneOpened()
    {
        if (PhotoSpaceRays.Count == 0)
        {
            AddPhotoSpaceRay();
            AddPhotoSpaceRay();
        }
        if (string.IsNullOrWhiteSpace(FpResultNumber))
            FpResultNumber = GetNextAvailablePointNumber();
        FpStatus = LocalizationService.Translate(
            "Podaj ≥2 wiązki: środek kamery (X,Y,Z), ωφκ, f, punkt główny, współrzędne obrazu. Opcjonalnie K1–K3, P1–P2.");
    }

    public void AddPhotoSpaceRay()
    {
        PhotoSpaceRays.Add(new PhotoSpaceRayRow
        {
            Name = $"img{PhotoSpaceRays.Count + 1}",
            Omega = "0",
            Phi = "0",
            Kappa = "0",
            PrincipalX = "0",
            PrincipalY = "0",
            Weight = "1"
        });
    }

    public void RemovePhotoSpaceRay(PhotoSpaceRayRow row) => PhotoSpaceRays.Remove(row);

    public void RunFotoWcieciePrzestrzenne()
    {
        try
        {
            var rays = new List<PhotogrammetricSpaceIntersectionCalculator.ImageRay>();
            foreach (PhotoSpaceRayRow row in PhotoSpaceRays)
            {
                if (string.IsNullOrWhiteSpace(row.Name)) continue;
                if (!TryReadCoordinate(row.CameraX, out double cx) ||
                    !TryReadCoordinate(row.CameraY, out double cy) ||
                    !TryReadCoordinate(row.CameraZ, out double cz) ||
                    !TryReadCoordinate(row.Focal, out double f) ||
                    !TryReadCoordinate(row.ImageX, out double ix) ||
                    !TryReadCoordinate(row.ImageY, out double iy))
                    continue;

                if (!TryReadCoordinate(row.Omega, out double om)) om = 0;
                if (!TryReadCoordinate(row.Phi, out double ph)) ph = 0;
                if (!TryReadCoordinate(row.Kappa, out double ka)) ka = 0;
                if (!TryReadCoordinate(row.PrincipalX, out double px)) px = 0;
                if (!TryReadCoordinate(row.PrincipalY, out double py)) py = 0;
                if (!TryReadCoordinate(row.Weight, out double w) || !(w > 0)) w = 1;

                PhotogrammetricSpaceIntersectionCalculator.Distortion? dist = null;
                double k1 = 0, k2 = 0, k3 = 0, p1 = 0, p2 = 0;
                bool hasDist = false;
                if (TryReadCoordinate(row.K1, out k1)) hasDist = true;
                if (TryReadCoordinate(row.K2, out k2)) hasDist = true;
                if (TryReadCoordinate(row.K3, out k3)) hasDist = true;
                if (TryReadCoordinate(row.P1, out p1)) hasDist = true;
                if (TryReadCoordinate(row.P2, out p2)) hasDist = true;
                if (hasDist)
                    dist = new PhotogrammetricSpaceIntersectionCalculator.Distortion(k1, k2, k3, p1, p2);

                rays.Add(new PhotogrammetricSpaceIntersectionCalculator.ImageRay(
                    row.Name.Trim(),
                    cx, cy, cz,
                    IntersectionCalculator.ToRadians(om, UseGons),
                    IntersectionCalculator.ToRadians(ph, UseGons),
                    IntersectionCalculator.ToRadians(ka, UseGons),
                    f, px, py, ix, iy, dist, null, w));
            }

            _lastFpResult = PhotogrammetricSpaceIntersectionCalculator.Intersect(rays);
            var r = _lastFpResult.Value;
            FpResultX = Fmt(r.X);
            FpResultY = Fmt(r.Y);
            FpResultZ = Fmt(r.Z);
            FpSigma0 = Fmt(r.Sigma0);
            FpRms = Fmt(r.RmsPerpendicularMeters);
            FpPrecision = $"mX={r.Mx:F4} mY={r.My:F4} mZ={r.Mz:F4} mP={r.Mp:F4}";
            FpProtocol = r.Protocol;
            PhotoSpaceResidualLines.Clear();
            foreach (var res in r.Residuals)
                PhotoSpaceResidualLines.Add($"{res.Name}: ⊥={res.PerpendicularDistanceMeters:F5} m");
            CanSaveFp = true;
            FpStatus = r.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            _lastFpResult = null;
            CanSaveFp = false;
            FpResultX = FpResultY = FpResultZ = FpSigma0 = FpRms = FpPrecision = FpProtocol = "";
            PhotoSpaceResidualLines.Clear();
            FpStatus = ex.Message;
        }
    }

    public void SaveFotoWcieciePrzestrzenneResult()
    {
        if (!CanSaveFp || _lastFpResult is null)
        {
            FpStatus = LocalizationService.Translate("Brak poprawnego wyniku.");
            return;
        }

        var r = _lastFpResult.Value;
        if (!TryAddResultPoint(FpResultNumber, Fmt(r.X), Fmt(r.Y), Fmt(r.Z), FpResultCode,
                "Fotogrametryczne wcięcie przestrzenne", r.Summary))
        {
            FpStatus = LocalizationService.Translate("Nie udało się zapisać punktu (numer zajęty lub błąd).");
            return;
        }

        FpStatus = LocalizationService.Translate("Zapisano punkt: ") + FpResultNumber;
        CloseFotoWcieciePrzestrzenneWindow();
    }
}


