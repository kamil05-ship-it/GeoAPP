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
    // ── Trasowanie ───────────────────────────────────────────────────────────
    private static readonly string[] TrasowanieModeKeys =
        ["Pikietaż", "Skrzyżowania osi", "Łuk trasowania", "Profil podłużny"];
    public IReadOnlyList<string> TrasowanieModeOptions =>
        TrasowanieModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedTrasowanieMode = TrasowanieModeKeys[0];
    public string SelectedTrasowanieMode
    {
        get => LocalizationService.Translate(_selectedTrasowanieMode);
        set
        {
            string key = TrasowanieModeKeys.FirstOrDefault(m =>
                m == value || LocalizationService.Translate(m) == value) ?? TrasowanieModeKeys[0];
            if (SetProperty(ref _selectedTrasowanieMode, key))
            {
                OnPropertyChanged(nameof(IsTrasowaniePikietaz));
                OnPropertyChanged(nameof(IsTrasowanieSkryzowania));
                OnPropertyChanged(nameof(IsTrasowanieLuk));
                OnPropertyChanged(nameof(IsTrasowanieProfil));
            }
        }
    }
    public bool IsTrasowaniePikietaz => _selectedTrasowanieMode == TrasowanieModeKeys[0];
    public bool IsTrasowanieSkryzowania => _selectedTrasowanieMode == TrasowanieModeKeys[1];
    public bool IsTrasowanieLuk => _selectedTrasowanieMode == TrasowanieModeKeys[2];
    public bool IsTrasowanieProfil => _selectedTrasowanieMode == TrasowanieModeKeys[3];

    public ObservableCollection<AxisVertexRow> TrasowanieAxisA { get; } = [];
    public ObservableCollection<AxisVertexRow> TrasowanieAxisB { get; } = [];
    public ObservableCollection<AxisVertexRow> TrasowanieSidePoints { get; } = [];
    public ObservableCollection<ProfileSampleRow> TrasowanieProfileRows { get; } = [];

    private string _trStartKm = "0"; public string TrStartKm { get => _trStartKm; set => SetProperty(ref _trStartKm, value); }
    private string _trStartKmB = "0"; public string TrStartKmB { get => _trStartKmB; set => SetProperty(ref _trStartKmB, value); }
    private string _trArcR = ""; public string TrArcR { get => _trArcR; set => SetProperty(ref _trArcR, value); }
    private string _trArcAlpha = ""; public string TrArcAlpha { get => _trArcAlpha; set => SetProperty(ref _trArcAlpha, value); }
    private string _trArcPcX = ""; public string TrArcPcX { get => _trArcPcX; set => SetProperty(ref _trArcPcX, value); }
    private string _trArcPcY = ""; public string TrArcPcY { get => _trArcPcY; set => SetProperty(ref _trArcPcY, value); }
    private string _trArcPiX = ""; public string TrArcPiX { get => _trArcPiX; set => SetProperty(ref _trArcPiX, value); }
    private string _trArcPiY = ""; public string TrArcPiY { get => _trArcPiY; set => SetProperty(ref _trArcPiY, value); }
    private string _trArcPtX = ""; public string TrArcPtX { get => _trArcPtX; set => SetProperty(ref _trArcPtX, value); }
    private string _trArcPtY = ""; public string TrArcPtY { get => _trArcPtY; set => SetProperty(ref _trArcPtY, value); }
    private string _trCircleX = ""; public string TrCircleX { get => _trCircleX; set => SetProperty(ref _trCircleX, value); }
    private string _trCircleY = ""; public string TrCircleY { get => _trCircleY; set => SetProperty(ref _trCircleY, value); }
    private string _trCircleR = ""; public string TrCircleR { get => _trCircleR; set => SetProperty(ref _trCircleR, value); }
    private bool _trIntersectWithArc; public bool TrIntersectWithArc { get => _trIntersectWithArc; set => SetProperty(ref _trIntersectWithArc, value); }
    private string _trProtocol = ""; public string TrProtocol { get => _trProtocol; private set => SetProperty(ref _trProtocol, value); }
    private string _trStatus = ""; public string TrStatus { get => _trStatus; private set => SetProperty(ref _trStatus, value); }
    private string _trResultX = ""; public string TrResultX { get => _trResultX; private set => SetProperty(ref _trResultX, value); }
    private string _trResultY = ""; public string TrResultY { get => _trResultY; private set => SetProperty(ref _trResultY, value); }
    private bool _canSaveTr; public bool CanSaveTr { get => _canSaveTr; private set => SetProperty(ref _canSaveTr, value); }
    private string _trSaveNumber = ""; public string TrSaveNumber { get => _trSaveNumber; set => SetProperty(ref _trSaveNumber, value); }

    private void OnTrasowanieOpened()
    {
        if (TrasowanieAxisA.Count == 0) { TrasowanieAxisA.Add(new AxisVertexRow()); TrasowanieAxisA.Add(new AxisVertexRow()); }
        if (TrasowanieAxisB.Count == 0) { TrasowanieAxisB.Add(new AxisVertexRow()); TrasowanieAxisB.Add(new AxisVertexRow()); }
        if (TrasowanieProfileRows.Count == 0) TrasowanieProfileRows.Add(new ProfileSampleRow());
        OnPropertyChanged(nameof(CalcPointChoices));
        TrStatus = LocalizationService.Translate("Wybierz tryb: pikietaż, skrzyżowania, łuk lub profil.");
        CanSaveTr = false;
    }

    public void AddTrasowanieAxisA() => TrasowanieAxisA.Add(new AxisVertexRow());
    public void AddTrasowanieAxisB() => TrasowanieAxisB.Add(new AxisVertexRow());
    public void AddTrasowanieSidePoint() => TrasowanieSidePoints.Add(new AxisVertexRow());
    public void AddTrasowanieProfileRow() => TrasowanieProfileRows.Add(new ProfileSampleRow());
    public void RemoveTrasowanieAxisA(AxisVertexRow row) => TrasowanieAxisA.Remove(row);
    public void RemoveTrasowanieAxisB(AxisVertexRow row) => TrasowanieAxisB.Remove(row);
    public void RemoveTrasowanieSidePoint(AxisVertexRow row) => TrasowanieSidePoints.Remove(row);
    public void RemoveTrasowanieProfileRow(ProfileSampleRow row) => TrasowanieProfileRows.Remove(row);

    public void FillTrasowanieRowFromPoint(AxisVertexRow row)
    {
        ApplyPointXYH(row.PointNumber, (x, y, h) =>
        {
            row.X = x; row.Y = y; row.H = h;
            if (string.IsNullOrWhiteSpace(row.Name) && !string.IsNullOrWhiteSpace(row.PointNumber))
                row.Name = row.PointNumber!;
        });
    }

    public void FillAllTrasowanieFromPoints()
    {
        foreach (var r in TrasowanieAxisA) FillTrasowanieRowFromPoint(r);
        foreach (var r in TrasowanieAxisB) FillTrasowanieRowFromPoint(r);
        foreach (var r in TrasowanieSidePoints) FillTrasowanieRowFromPoint(r);
        TrStatus = LocalizationService.Translate("Uzupełniono współrzędne z numerów punktów.");
    }

    public void RunTrasowanie()
    {
        try
        {
            CanSaveTr = false;
            TrResultX = TrResultY = "";
            if (IsTrasowaniePikietaz)
            {
                var axis = ReadAxis(TrasowanieAxisA, "Oś");
                TryReadCoordinate(TrStartKm, out double startKm);
                var sides = new List<(string, double, double)>();
                foreach (var r in TrasowanieSidePoints)
                {
                    if (string.IsNullOrWhiteSpace(r.X) && !string.IsNullOrWhiteSpace(r.PointNumber))
                        FillTrasowanieRowFromPoint(r);
                    if (!TryReadCoordinate(r.X, out double x) || !TryReadCoordinate(r.Y, out double y)) continue;
                    sides.Add((string.IsNullOrWhiteSpace(r.Name) ? r.PointNumber ?? "?" : r.Name.Trim(), x, y));
                }
                var result = AlignmentCalculator.ComputeChainage(axis, startKm, sides.Count > 0 ? sides : null);
                foreach (var s in result.Stations)
                {
                    AxisVertexRow? row = TrasowanieAxisA.FirstOrDefault(a =>
                        string.Equals(a.Name, s.Name, StringComparison.Ordinal) ||
                        string.Equals(a.PointNumber, s.Name, StringComparison.Ordinal));
                    row ??= TrasowanieSidePoints.FirstOrDefault(a =>
                        string.Equals(a.Name, s.Name, StringComparison.Ordinal) ||
                        string.Equals(a.PointNumber, s.Name, StringComparison.Ordinal));
                    if (row is not null) row.Station = Fmt(s.StationMeters);
                }
                TrProtocol = result.Protocol;
                TrStatus = result.Summary;
            }
            else if (IsTrasowanieSkryzowania)
            {
                var axisA = ReadAxis(TrasowanieAxisA, "Oś A");
                TryReadCoordinate(TrStartKm, out double startA);
                TryReadCoordinate(TrStartKmB, out double startB);
                IReadOnlyList<AlignmentCalculator.AxisIntersection> hits;
                if (TrIntersectWithArc)
                {
                    if (!TryReadCoordinate(TrCircleX, out double cx) ||
                        !TryReadCoordinate(TrCircleY, out double cy) ||
                        !TryReadCoordinate(TrCircleR, out double cr))
                        throw new FormatException("Podaj środek i R łuku.");
                    hits = AlignmentCalculator.IntersectAxisWithArc(axisA, cx, cy, cr, startA);
                }
                else
                {
                    var axisB = ReadAxis(TrasowanieAxisB, "Oś B");
                    hits = AlignmentCalculator.IntersectAxes(axisA, axisB, startA, startB);
                }
                if (hits.Count == 0)
                    throw new InvalidOperationException("Brak przecięć osi.");
                var sb = new StringBuilder();
                sb.AppendLine("Skrzyżowania osi / przecięcia tras");
                foreach (var h in hits)
                {
                    sb.AppendLine(
                        $"{h.Kind}: X={h.X:F4} Y={h.Y:F4}  kmA={h.StationA:F3}" +
                        (double.IsNaN(h.StationB) ? "" : $"  kmB={h.StationB:F3}"));
                }
                TrProtocol = sb.ToString();
                TrResultX = Fmt(hits[0].X);
                TrResultY = Fmt(hits[0].Y);
                if (string.IsNullOrWhiteSpace(TrSaveNumber))
                    TrSaveNumber = GetNextAvailablePointNumber();
                CanSaveTr = true;
                TrStatus = $"Znaleziono {hits.Count} przecięć — zapisuje pierwsze.";
            }
            else if (IsTrasowanieLuk)
            {
                AlignmentCalculator.ArcParams arc;
                if (TryReadCoordinate(TrArcPcX, out double pcx) &&
                    TryReadCoordinate(TrArcPcY, out double pcy) &&
                    TryReadCoordinate(TrArcPiX, out double pix) &&
                    TryReadCoordinate(TrArcPiY, out double piy) &&
                    TryReadCoordinate(TrArcPtX, out double ptx) &&
                    TryReadCoordinate(TrArcPtY, out double pty))
                {
                    arc = AlignmentCalculator.ComputeArc(null, null,
                        new AlignmentCalculator.Point2(pcx, pcy),
                        new AlignmentCalculator.Point2(pix, piy),
                        new AlignmentCalculator.Point2(ptx, pty));
                }
                else
                {
                    if (!TryReadCoordinate(TrArcR, out double r))
                        throw new FormatException("Podaj R lub punkty PC/PI/PT.");
                    if (!TryReadCoordinate(TrArcAlpha, out double alpha))
                        throw new FormatException("Podaj kąt środkowy α.");
                    arc = AlignmentCalculator.ComputeArc(r,
                        IntersectionCalculator.ToRadians(alpha, UseGons));
                }
                TrProtocol = arc.Protocol;
                TrStatus = arc.Summary;
            }
            else
            {
                var samples = new List<(string, double, double)>();
                foreach (var r in TrasowanieProfileRows)
                {
                    if (!TryReadCoordinate(r.Station, out double st) || !TryReadCoordinate(r.H, out double h))
                        continue;
                    samples.Add((string.IsNullOrWhiteSpace(r.Label) ? "?" : r.Label.Trim(), st, h));
                }
                var profile = AlignmentCalculator.BuildProfile(samples);
                TrProtocol = profile.Protocol;
                TrStatus = profile.Summary;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            TrProtocol = "";
            TrStatus = ex.Message;
            CanSaveTr = false;
        }
    }

    public void SaveTrasowanieIntersection()
    {
        if (!CanSaveTr || string.IsNullOrWhiteSpace(TrResultX)) return;
        if (TryAddResultPoint(TrSaveNumber, TrResultX, TrResultY, "", "TR",
                "Skrzyżowanie osi", $"Przecięcie tras {TrSaveNumber}"))
        {
            TrStatus = LocalizationService.Translate("Zapisano punkt przecięcia.");
            CanSaveTr = false;
        }
        else TrStatus = LocalizationService.Translate("Nie udało się zapisać (numer zajęty?).");
    }

    private List<AlignmentCalculator.Point2> ReadAxis(ObservableCollection<AxisVertexRow> rows, string label)
    {
        var pts = new List<AlignmentCalculator.Point2>();
        foreach (var r in rows)
        {
            if (string.IsNullOrWhiteSpace(r.X) && !string.IsNullOrWhiteSpace(r.PointNumber))
                FillTrasowanieRowFromPoint(r);
            if (!TryReadCoordinate(r.X, out double x) || !TryReadCoordinate(r.Y, out double y))
                continue;
            pts.Add(new AlignmentCalculator.Point2(x, y));
        }
        if (pts.Count < 2)
            throw new FormatException($"{label}: potrzeba ≥2 punktów z X/Y.");
        return pts;
    }

    // ── Porównanie zbiorów ───────────────────────────────────────────────────
    private static readonly string[] PorownanieMatchKeys = ["Po nazwie", "Po nazwie + odległości"];
    public IReadOnlyList<string> PorownanieMatchOptions =>
        PorownanieMatchKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedPorownanieMatch = PorownanieMatchKeys[1];
    public string SelectedPorownanieMatch
    {
        get => LocalizationService.Translate(_selectedPorownanieMatch);
        set
        {
            string key = PorownanieMatchKeys.FirstOrDefault(m =>
                m == value || LocalizationService.Translate(m) == value) ?? PorownanieMatchKeys[0];
            SetProperty(ref _selectedPorownanieMatch, key);
        }
    }

    public ObservableCollection<SetPointRow> PorownanieSetA { get; } = [];
    public ObservableCollection<SetPointRow> PorownanieSetB { get; } = [];
    public ObservableCollection<SetPointRow> PorownanieEpochs { get; } = [];

    private string _porMatchDist = "0.5"; public string PorMatchDist { get => _porMatchDist; set => SetProperty(ref _porMatchDist, value); }
    private string _porOutlier = "0.15"; public string PorOutlier { get => _porOutlier; set => SetProperty(ref _porOutlier, value); }
    private string _porControlTol = "0.05"; public string PorControlTol { get => _porControlTol; set => SetProperty(ref _porControlTol, value); }
    private string _porRejectSigma = "3"; public string PorRejectSigma { get => _porRejectSigma; set => SetProperty(ref _porRejectSigma, value); }
    private string _porProtocol = ""; public string PorProtocol { get => _porProtocol; private set => SetProperty(ref _porProtocol, value); }
    private string _porStatus = ""; public string PorStatus { get => _porStatus; private set => SetProperty(ref _porStatus, value); }
    private bool _canSavePorAvg; public bool CanSavePorAvg { get => _canSavePorAvg; private set => SetProperty(ref _canSavePorAvg, value); }
    private CoordinateSetComparer.AverageResult? _lastPorAvg;

    private void OnPorownanieZbiorowOpened()
    {
        if (PorownanieSetA.Count == 0) LoadPorownanieFromProject(PorownanieSetA);
        if (PorownanieSetB.Count == 0) PorownanieSetB.Add(new SetPointRow());
        PorStatus = LocalizationService.Translate(
            "Zbiór A domyślnie = punkty projektu. Wklej / uzupełnij zbiór B (lub osnowę).");
        CanSavePorAvg = false;
    }

    public void AddPorownanieSetA() => PorownanieSetA.Add(new SetPointRow());
    public void AddPorownanieSetB() => PorownanieSetB.Add(new SetPointRow());
    public void AddPorownanieEpoch() => PorownanieEpochs.Add(new SetPointRow { Epoch = "1" });
    public void RemovePorownanieSetA(SetPointRow r) => PorownanieSetA.Remove(r);
    public void RemovePorownanieSetB(SetPointRow r) => PorownanieSetB.Remove(r);
    public void RemovePorownanieEpoch(SetPointRow r) => PorownanieEpochs.Remove(r);

    public void LoadPorownanieFromProject(ObservableCollection<SetPointRow> target)
    {
        target.Clear();
        foreach (var p in Points)
        {
            target.Add(new SetPointRow
            {
                Number = p.Number,
                X = LocalizationService.FormatCoordinate(p.X),
                Y = LocalizationService.FormatCoordinate(p.Y),
                H = string.IsNullOrWhiteSpace(p.H) ? "" : LocalizationService.FormatCoordinate(p.H)
            });
        }
    }

    public void LoadPorownanieAFromProject() => LoadPorownanieFromProject(PorownanieSetA);
    public void LoadPorownanieBFromProject() => LoadPorownanieFromProject(PorownanieSetB);

    public void RunPorownanieZbiorow()
    {
        try
        {
            CanSavePorAvg = false;
            var a = ReadSet(PorownanieSetA);
            var b = ReadSet(PorownanieSetB);
            TryReadCoordinate(PorMatchDist, out double md);
            TryReadCoordinate(PorOutlier, out double ot);
            bool byNameOnly = _selectedPorownanieMatch == PorownanieMatchKeys[0];
            var result = CoordinateSetComparer.Compare(a, b, matchByName: true,
                matchDistanceMeters: byNameOnly ? 0 : Math.Max(0, md),
                outlierThresholdMeters: Math.Max(0, ot));
            PorProtocol = result.Protocol;
            PorStatus = result.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            PorProtocol = "";
            PorStatus = ex.Message;
        }
    }

    public void RunKontrolaOsnowy()
    {
        try
        {
            var measured = ReadSet(PorownanieSetA);
            var control = ReadSet(PorownanieSetB);
            TryReadCoordinate(PorControlTol, out double tol);
            var result = CoordinateSetComparer.CheckAgainstControl(measured, control, Math.Max(0.001, tol));
            PorProtocol = result.Protocol;
            PorStatus = result.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            PorProtocol = "";
            PorStatus = ex.Message;
        }
    }

    public void RunUśrednianieEpok()
    {
        try
        {
            var obs = new List<(string, CoordinateSetComparer.Point)>();
            foreach (var r in PorownanieEpochs)
            {
                if (!TryReadCoordinate(r.X, out double x) || !TryReadCoordinate(r.Y, out double y))
                    continue;
                double? h = TryReadCoordinate(r.H, out double hv) ? hv : null;
                string epoch = string.IsNullOrWhiteSpace(r.Epoch) ? "?" : r.Epoch.Trim();
                string nr = string.IsNullOrWhiteSpace(r.Number) ? "?" : r.Number.Trim();
                obs.Add((epoch, new CoordinateSetComparer.Point(nr, x, y, h)));
            }
            TryReadCoordinate(PorRejectSigma, out double k);
            _lastPorAvg = CoordinateSetComparer.AverageEpochs(obs, rejectSigmaFactor: Math.Max(1, k));
            PorProtocol = _lastPorAvg.Value.Protocol;
            PorStatus = _lastPorAvg.Value.Summary;
            CanSavePorAvg = _lastPorAvg.Value.Points.Count > 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _lastPorAvg = null;
            CanSavePorAvg = false;
            PorProtocol = "";
            PorStatus = ex.Message;
        }
    }

    public void SaveUśrednioneEpoki()
    {
        if (_lastPorAvg is null || !CanSavePorAvg) return;
        int n = 0;
        foreach (var p in _lastPorAvg.Value.Points)
        {
            string h = p.H is double hv ? Fmt(hv) : "";
            string nr = p.Number;
            if (Points.Any(x => string.Equals(x.Number, nr, StringComparison.Ordinal)))
                nr = GetNextAvailablePointNumber();
            if (TryAddResultPoint(nr, Fmt(p.X), Fmt(p.Y), h, "AVG",
                    "Uśrednianie wieloepokowe", $"Średnia {p.Number}: n={p.UsedEpochs}"))
                n++;
        }
        PorStatus = LocalizationService.TranslateFormat("Zapisano {0} punktów uśrednionych.", n);
        CanSavePorAvg = false;
    }

    private List<CoordinateSetComparer.Point> ReadSet(ObservableCollection<SetPointRow> rows)
    {
        var list = new List<CoordinateSetComparer.Point>();
        foreach (var r in rows)
        {
            if (string.IsNullOrWhiteSpace(r.Number)) continue;
            if (!TryReadCoordinate(r.X, out double x) || !TryReadCoordinate(r.Y, out double y))
                continue;
            double? h = TryReadCoordinate(r.H, out double hv) ? hv : null;
            list.Add(new CoordinateSetComparer.Point(r.Number.Trim(), x, y, h));
        }
        if (list.Count == 0)
            throw new ArgumentException("Zbiór jest pusty — dodaj punkty z X/Y.");
        return list;
    }

    // ── Raporty i operaty ────────────────────────────────────────────────────
    private static readonly string[] RaportyOperatyModeKeys =
        ["G-7", "Protokół stanowiska", "Protokół ciągu", "Zestawienie CSV/XLSX"];
    public IReadOnlyList<string> RaportyOperatyModeOptions =>
        RaportyOperatyModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedRaportyOperatyMode = RaportyOperatyModeKeys[0];
    public string SelectedRaportyOperatyMode
    {
        get => LocalizationService.Translate(_selectedRaportyOperatyMode);
        set
        {
            string key = RaportyOperatyModeKeys.FirstOrDefault(m =>
                m == value || LocalizationService.Translate(m) == value) ?? RaportyOperatyModeKeys[0];
            SetProperty(ref _selectedRaportyOperatyMode, key);
        }
    }

    private static readonly string[] RaportyExportFormatKeys = ["TXT", "RTF", "DOCX", "PDF"];
    public IReadOnlyList<string> RaportyExportFormatOptions => RaportyExportFormatKeys;
    private string _selectedRaportyExportFormat = "TXT";
    public string SelectedRaportyExportFormat
    {
        get => _selectedRaportyExportFormat;
        set => SetProperty(ref _selectedRaportyExportFormat, value ?? "TXT");
    }

    public ObservableCollection<SheetRow> RaportySheetRows { get; } = [];

    private string _roProject = "GeoAPP"; public string RoProject { get => _roProject; set => SetProperty(ref _roProject, value); }
    private string _roOperator = ""; public string RoOperator { get => _roOperator; set => SetProperty(ref _roOperator, value); }
    private string _roInstrument = ""; public string RoInstrument { get => _roInstrument; set => SetProperty(ref _roInstrument, value); }
    private string _roNotes = ""; public string RoNotes { get => _roNotes; set => SetProperty(ref _roNotes, value); }
    private string _roStation = ""; public string RoStation { get => _roStation; set => SetProperty(ref _roStation, value); }
    private string _roTraverse = "Ciąg 1"; public string RoTraverse { get => _roTraverse; set => SetProperty(ref _roTraverse, value); }
    private string _roAngleMisc = "0"; public string RoAngleMisc { get => _roAngleMisc; set => SetProperty(ref _roAngleMisc, value); }
    private string _roLinearMisc = "0"; public string RoLinearMisc { get => _roLinearMisc; set => SetProperty(ref _roLinearMisc, value); }
    private string _roLength = "0"; public string RoLength { get => _roLength; set => SetProperty(ref _roLength, value); }
    private string _roProtocol = ""; public string RoProtocol { get => _roProtocol; private set => SetProperty(ref _roProtocol, value); }
    private string _roStatus = ""; public string RoStatus { get => _roStatus; set => SetProperty(ref _roStatus, value); }
    public string LastGeneratedProtocol => RoProtocol;

    private void OnRaportyOperatyOpened()
    {
        if (RaportySheetRows.Count == 0)
        {
            foreach (var p in Points.Take(50))
            {
                RaportySheetRows.Add(new SheetRow
                {
                    Station = "",
                    Target = p.Number,
                    Kind = "punkt",
                    Value = $"{p.X};{p.Y}",
                    Result = p.H
                });
            }
        }
        RoStatus = LocalizationService.Translate("Wygeneruj protokół G-7 / stanowiska / ciągu lub zestawienie.");
    }

    public void AddRaportySheetRow() => RaportySheetRows.Add(new SheetRow());
    public void RemoveRaportySheetRow(SheetRow r) => RaportySheetRows.Remove(r);

    public void GenerateRaportyOperaty()
    {
        try
        {
            if (_selectedRaportyOperatyMode == RaportyOperatyModeKeys[0])
            {
                RoProtocol = ProtocolDocumentExporter.BuildG7Protocol(
                    RoProject, RoOperator, RoInstrument, Points.ToList(), RoNotes);
            }
            else if (_selectedRaportyOperatyMode == RaportyOperatyModeKeys[1])
            {
                string st = string.IsNullOrWhiteSpace(RoStation) ? "S1" : RoStation.Trim();
                SurveyPoint? sp = Points.FirstOrDefault(p =>
                    string.Equals(p.Number, st, StringComparison.OrdinalIgnoreCase));
                double? sx = sp is not null && TryReadCoordinate(sp.X, out double x) ? x : null;
                double? sy = sp is not null && TryReadCoordinate(sp.Y, out double y) ? y : null;
                var obs = RaportySheetRows
                    .Where(r => !string.IsNullOrWhiteSpace(r.Target))
                    .Select(r =>
                    {
                        TryReadCoordinate(r.Value, out double v);
                        return (r.Target, r.Kind, v, (double?)null);
                    }).ToList();
                RoProtocol = ProtocolDocumentExporter.BuildStationProtocolTemplate(st, sx, sy, null, obs);
            }
            else if (_selectedRaportyOperatyMode == RaportyOperatyModeKeys[2])
            {
                TryReadCoordinate(RoAngleMisc, out double am);
                TryReadCoordinate(RoLinearMisc, out double lm);
                TryReadCoordinate(RoLength, out double len);
                var stations = Points.Select(p =>
                {
                    TryReadCoordinate(p.X, out double x);
                    TryReadCoordinate(p.Y, out double y);
                    return (p.Number, x, y);
                }).ToList();
                RoProtocol = ProtocolDocumentExporter.BuildTraverseProtocolTemplate(
                    RoTraverse, am, lm, len, stations);
            }
            else
            {
                RoProtocol = "Zestawienie gotowe do eksportu CSV/XLSX (użyj przycisku Eksport arkusza).";
            }
            RoStatus = LocalizationService.Translate("Protokół wygenerowany.");
        }
        catch (Exception ex)
        {
            RoProtocol = "";
            RoStatus = ex.Message;
        }
    }

    public void ExportRaportyOperatyToFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(RoProtocol))
            throw new InvalidOperationException("Najpierw wygeneruj protokół.");
        ProtocolDocumentExporter.ExportText(filePath, RoProtocol, SelectedRaportyExportFormat);
        RoStatus = LocalizationService.TranslateFormat("Zapisano: {0}", filePath);
    }

    public void ExportRaportySheetToFile(string filePath, bool xlsx)
    {
        var rows = RaportySheetRows.Select(r => (r.Station, r.Target, r.Kind, r.Value, r.Result)).ToList();
        if (xlsx) ProtocolDocumentExporter.ExportObservationSheetXlsx(filePath, rows);
        else ProtocolDocumentExporter.ExportObservationSheetCsv(filePath, rows);
        RoStatus = LocalizationService.TranslateFormat("Zapisano arkusz: {0}", filePath);
    }

    // ── Formaty wymienne ─────────────────────────────────────────────────────
    private static readonly string[] FormatyWymienneModeKeys =
        ["GeoLab", "LandXML lite", "TXT/CSV konfigurowalny", "Wyniki MNW"];
    public IReadOnlyList<string> FormatyWymienneModeOptions =>
        FormatyWymienneModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedFormatyWymienneMode = FormatyWymienneModeKeys[0];
    public string SelectedFormatyWymienneMode
    {
        get => LocalizationService.Translate(_selectedFormatyWymienneMode);
        set
        {
            string key = FormatyWymienneModeKeys.FirstOrDefault(m =>
                m == value || LocalizationService.Translate(m) == value) ?? FormatyWymienneModeKeys[0];
            if (SetProperty(ref _selectedFormatyWymienneMode, key))
            {
                OnPropertyChanged(nameof(IsFormatyGeoLab));
                OnPropertyChanged(nameof(IsFormatyLandXml));
                OnPropertyChanged(nameof(IsFormatyConfigurable));
                OnPropertyChanged(nameof(IsFormatyMnw));
            }
        }
    }
    public bool IsFormatyGeoLab => _selectedFormatyWymienneMode == FormatyWymienneModeKeys[0];
    public bool IsFormatyLandXml => _selectedFormatyWymienneMode == FormatyWymienneModeKeys[1];
    public bool IsFormatyConfigurable => _selectedFormatyWymienneMode == FormatyWymienneModeKeys[2];
    public bool IsFormatyMnw => _selectedFormatyWymienneMode == FormatyWymienneModeKeys[3];

    private string _fwColumns = "NR;X;Y;H;Kod"; public string FwColumns { get => _fwColumns; set => SetProperty(ref _fwColumns, value); }
    private string _fwSeparator = ";"; public string FwSeparator { get => _fwSeparator; set => SetProperty(ref _fwSeparator, value); }
    private bool _fwHeader = true; public bool FwHeader { get => _fwHeader; set => SetProperty(ref _fwHeader, value); }
    private bool _fwDecimalComma; public bool FwDecimalComma { get => _fwDecimalComma; set => SetProperty(ref _fwDecimalComma, value); }
    private string _fwColNr = "0"; public string FwColNr { get => _fwColNr; set => SetProperty(ref _fwColNr, value); }
    private string _fwColX = "1"; public string FwColX { get => _fwColX; set => SetProperty(ref _fwColX, value); }
    private string _fwColY = "2"; public string FwColY { get => _fwColY; set => SetProperty(ref _fwColY, value); }
    private string _fwColH = "3"; public string FwColH { get => _fwColH; set => SetProperty(ref _fwColH, value); }
    private string _fwColCode = "4"; public string FwColCode { get => _fwColCode; set => SetProperty(ref _fwColCode, value); }
    private string _fwStatus = ""; public string FwStatus { get => _fwStatus; set => SetProperty(ref _fwStatus, value); }

    private void OnFormatyWymienneOpened()
    {
        FwStatus = LocalizationService.Translate("Wybierz format i eksportuj / importuj plik.");
    }

    public void ExportFormatyWymienne(string filePath)
    {
        if (Points.Count == 0)
            throw new InvalidOperationException("Brak punktów w projekcie.");

        if (IsFormatyGeoLab)
        {
            SurveyFormatExchange.ExportGeoLab(filePath, Points.ToList());
        }
        else if (IsFormatyLandXml)
        {
            List<(string Number, IReadOnlyList<(double X, double Y)> Ring)>? parcels = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(_projectPath))
                {
                    var drawing = Services.Drawing.DrawingDocumentStore.LoadFromProject(_projectPath);
                    parcels = drawing.Parcels
                        .Where(p => p.Vertices.Count >= 3)
                        .Select(p => (
                            p.Number ?? "",
                            (IReadOnlyList<(double X, double Y)>)p.Vertices
                                .Select(v => (v.X, v.Y)).ToList()))
                        .ToList();
                    if (parcels.Count == 0) parcels = null;
                }
            }
            catch
            {
                parcels = null;
            }

            SurveyFormatExchange.ExportLandXmlLite(filePath, Points.ToList(), parcels: parcels);
        }
        else if (IsFormatyConfigurable)
        {
            char sep = string.IsNullOrEmpty(FwSeparator) ? ';' : FwSeparator[0];
            var cols = FwColumns.Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            SurveyFormatExchange.ExportConfigurableText(filePath, Points.ToList(), cols, sep, FwHeader, FwDecimalComma);
        }
        else
        {
            if (!TryBuildAdjustmentInput(out var pts, out var obs, out string? error))
                throw new InvalidOperationException(error ?? "Brak danych MNW.");
            var adj = NetworkLeastSquaresAdjuster.Adjust(pts, obs);
            var adjusted = pts.Select(p =>
            {
                var a = adj.Points.First(x => x.Number == p.Number);
                return new NetworkLeastSquaresAdjuster.Point(p.Number, a.X, a.Y, p.IsFixed);
            }).ToList();
            var report = ClassicalReportBuilder.BuildFromAdjustment(adj, adjusted, obs);
            SurveyFormatExchange.ExportMnwResults(filePath, adj, report.Ellipses);
        }
        FwStatus = LocalizationService.TranslateFormat("Wyeksportowano: {0}", filePath);
    }

    public void ImportFormatyConfigurable(string filePath)
    {
        char sep = string.IsNullOrEmpty(FwSeparator) ? ';' : FwSeparator[0];
        int.TryParse(FwColNr, out int cNr);
        int.TryParse(FwColX, out int cX);
        int.TryParse(FwColY, out int cY);
        int? cH = int.TryParse(FwColH, out int h) ? h : null;
        int? cCode = int.TryParse(FwColCode, out int c) ? c : null;
        var imported = SurveyFormatExchange.ImportConfigurableText(
            filePath, sep, FwHeader, cNr, cX, cY, cH, cCode, FwDecimalComma);
        int added = 0;
        foreach (var p in imported)
        {
            string nr = p.Number;
            if (Points.Any(x => string.Equals(x.Number, nr, StringComparison.Ordinal)))
                nr = GetNextAvailablePointNumber();
            if (TryAddResultPoint(nr, p.X, p.Y, p.H, p.Code, "Import TXT/CSV", $"Import {nr}"))
                added++;
        }
        FwStatus = LocalizationService.TranslateFormat("Zaimportowano {0} punktów.", added);
    }

    // ── Transformacje CRS ────────────────────────────────────────────────────
    private string _trfStatus = ""; public string TrfStatus { get => _trfStatus; private set => SetProperty(ref _trfStatus, value); }
    private string _trfPreview = ""; public string TrfPreview { get => _trfPreview; private set => SetProperty(ref _trfPreview, value); }
    private CoordinateSystemOption? _trfSource;
    public CoordinateSystemOption? TrfSource
    {
        get => _trfSource ??= AvailableCoordinateSystems.FirstOrDefault();
        set => SetProperty(ref _trfSource, value);
    }
    private CoordinateSystemOption? _trfTarget;
    public CoordinateSystemOption? TrfTarget
    {
        get => _trfTarget ??= AvailableCoordinateSystems.Skip(1).FirstOrDefault() ?? AvailableCoordinateSystems.FirstOrDefault();
        set => SetProperty(ref _trfTarget, value);
    }

    private void OnTransformacjeCrsOpened()
    {
        OnPropertyChanged(nameof(TrfSource));
        OnPropertyChanged(nameof(TrfTarget));
        TrfStatus = LocalizationService.Translate(
            "Transformacja między układami (EPSG) — jak w układy współrzędnych, poza Helmertem lokalnym.");
    }

    public void PreviewTransformacjeCrs()
    {
        try
        {
            if (TrfSource is null || TrfTarget is null)
                throw new InvalidOperationException("Wybierz układ źródłowy i docelowy.");
            var sb = new StringBuilder();
            sb.AppendLine($"Źródło: {TrfSource.DisplayName} → Cel: {TrfTarget.DisplayName}");
            int n = 0;
            foreach (var p in Points.Take(20))
            {
                if (!TryReadCoordinate(p.X, out double x) || !TryReadCoordinate(p.Y, out double y))
                    continue;
                var (nx, ny, geo) = CoordinateTransformService.Transform(x, y, TrfSource.Epsg, TrfTarget.Epsg);
                var (fx, fy) = CoordinateTransformService.FormatTransformed(nx, ny, geo);
                sb.AppendLine($"{p.Number}: ({x:F3}; {y:F3}) → ({fx}; {fy})");
                n++;
            }
            TrfPreview = sb.ToString();
            TrfStatus = LocalizationService.TranslateFormat("Podgląd {0} punktów.", n);
        }
        catch (Exception ex)
        {
            TrfPreview = "";
            TrfStatus = ex.Message;
        }
    }

    public void ApplyTransformacjeCrs()
    {
        try
        {
            if (TrfSource is null || TrfTarget is null)
                throw new InvalidOperationException("Wybierz układ źródłowy i docelowy.");
            if (Points.Count == 0)
                throw new InvalidOperationException("Brak punktów.");

            var updated = new List<SurveyPoint>();
            foreach (var p in Points)
            {
                if (!TryReadCoordinate(p.X, out double x) || !TryReadCoordinate(p.Y, out double y))
                {
                    updated.Add(p with { CrsCode = TrfTarget.Code });
                    continue;
                }
                var (nx, ny, geo) = CoordinateTransformService.Transform(x, y, TrfSource.Epsg, TrfTarget.Epsg);
                var (fx, fy) = CoordinateTransformService.FormatTransformed(nx, ny, geo);
                updated.Add(p with
                {
                    X = fx,
                    Y = fy,
                    CrsCode = TrfTarget.Code
                });
            }
            Points.Clear();
            foreach (var p in updated) Points.Add(p);
            if (!SavePoints(CreateOperationHistoryEntry(
                    "Transformacja układów",
                    $"{TrfSource.DisplayName} → {TrfTarget.DisplayName}",
                    new { Count = updated.Count })))
            {
                TrfStatus = LocalizationService.Translate("Zapis nieudany.");
                return;
            }
            RefreshPointCoordinateDisplays();
            TrfStatus = LocalizationService.TranslateFormat(
                "Przeliczono {0} punktów do {1}.", updated.Count, TrfTarget.DisplayName);
            PreviewTransformacjeCrs();
        }
        catch (Exception ex)
        {
            TrfStatus = ex.Message;
        }
    }

    // ── Działki ──────────────────────────────────────────────────────────────
    public ObservableCollection<AxisVertexRow> DzialkiMarkers { get; } = [];
    private string _dzParcelId = "1"; public string DzParcelId { get => _dzParcelId; set => SetProperty(ref _dzParcelId, value); }
    private string _dzProtocol = ""; public string DzProtocol { get => _dzProtocol; private set => SetProperty(ref _dzProtocol, value); }
    private string _dzStatus = ""; public string DzStatus { get => _dzStatus; private set => SetProperty(ref _dzStatus, value); }
    private string _dzArea = ""; public string DzArea { get => _dzArea; private set => SetProperty(ref _dzArea, value); }

    private void OnDzialkiOpened()
    {
        if (DzialkiMarkers.Count == 0)
        {
            DzialkiMarkers.Add(new AxisVertexRow());
            DzialkiMarkers.Add(new AxisVertexRow());
            DzialkiMarkers.Add(new AxisVertexRow());
        }
        OnPropertyChanged(nameof(CalcPointChoices));
        DzStatus = LocalizationService.Translate("Podaj graniczniki w kolejności obwodnicy działki.");
    }

    public void AddDzialkiMarker() => DzialkiMarkers.Add(new AxisVertexRow());
    public void RemoveDzialkiMarker(AxisVertexRow r) => DzialkiMarkers.Remove(r);
    public void FillDzialkiFromPoints()
    {
        foreach (var r in DzialkiMarkers) FillTrasowanieRowFromPoint(r);
        DzStatus = LocalizationService.Translate("Uzupełniono X/Y z numerów.");
    }

    public void RunDzialki()
    {
        try
        {
            var markers = new List<ParcelCalculator.BoundaryMarker>();
            foreach (var r in DzialkiMarkers)
            {
                if (string.IsNullOrWhiteSpace(r.X) && !string.IsNullOrWhiteSpace(r.PointNumber))
                    FillTrasowanieRowFromPoint(r);
                if (!TryReadCoordinate(r.X, out double x) || !TryReadCoordinate(r.Y, out double y))
                    continue;
                string nr = string.IsNullOrWhiteSpace(r.Name)
                    ? (r.PointNumber ?? $"G{markers.Count + 1}")
                    : r.Name.Trim();
                markers.Add(new ParcelCalculator.BoundaryMarker(nr, x, y));
            }
            var result = ParcelCalculator.Compute(DzParcelId.Trim(), markers);
            DzProtocol = result.Protocol;
            DzArea = Fmt(result.AreaSquareMeters);
            DzStatus = result.Summary;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            DzProtocol = DzArea = "";
            DzStatus = ex.Message;
        }
    }

    // ── Sieć niwelacyjna ─────────────────────────────────────────────────────
    public ObservableCollection<FixedHeightRow> SiecFixedHeights { get; } = [];
    public ObservableCollection<LevelingNetworkObsRow> SiecObservations { get; } = [];
    private string _siecProtocol = ""; public string SiecProtocol { get => _siecProtocol; private set => SetProperty(ref _siecProtocol, value); }
    private string _siecStatus = ""; public string SiecStatus { get => _siecStatus; private set => SetProperty(ref _siecStatus, value); }
    private string _siecSigma0 = ""; public string SiecSigma0 { get => _siecSigma0; private set => SetProperty(ref _siecSigma0, value); }
    private bool _canSaveSiec; public bool CanSaveSiec { get => _canSaveSiec; private set => SetProperty(ref _canSaveSiec, value); }
    private LevelingNetworkAdjuster.Result? _lastSiec;

    private void OnSiecNiwelacyjnaOpened()
    {
        if (SiecFixedHeights.Count == 0) SiecFixedHeights.Add(new FixedHeightRow());
        if (SiecObservations.Count == 0)
        {
            SiecObservations.Add(new LevelingNetworkObsRow());
            SiecObservations.Add(new LevelingNetworkObsRow());
        }
        OnPropertyChanged(nameof(CalcPointChoices));
        SiecStatus = LocalizationService.Translate(
            "Sieć niwelacyjna MNW: punkty stałe H + ΔH. Po wyrównaniu: błędy grube (czerwone) i systematyczne (żółte) na residuach/m₀.");
        CanSaveSiec = false;
    }

    public void AddSiecFixed() => SiecFixedHeights.Add(new FixedHeightRow());
    public void AddSiecObs() => SiecObservations.Add(new LevelingNetworkObsRow());
    public void RemoveSiecFixed(FixedHeightRow r) => SiecFixedHeights.Remove(r);
    public void RemoveSiecObs(LevelingNetworkObsRow r) => SiecObservations.Remove(r);

    public void FillSiecFixedFromPoint(FixedHeightRow row)
    {
        if (string.IsNullOrWhiteSpace(row.PointNumber)) return;
        SurveyPoint? p = Points.FirstOrDefault(c => string.Equals(c.Number, row.PointNumber, StringComparison.Ordinal));
        if (p is null) return;
        row.Name = p.Number;
        if (!string.IsNullOrWhiteSpace(p.H))
            row.Height = LocalizationService.FormatCoordinate(p.H);
    }

    public void RunSiecNiwelacyjna()
    {
        try
        {
            var fixedPts = new List<LevelingNetworkAdjuster.FixedHeight>();
            foreach (var r in SiecFixedHeights)
            {
                string name = string.IsNullOrWhiteSpace(r.Name) ? r.PointNumber?.Trim() ?? "" : r.Name.Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (!TryReadCoordinate(r.Height, out double h))
                    throw new FormatException($"Punkt stały {name}: podaj H.");
                fixedPts.Add(new LevelingNetworkAdjuster.FixedHeight(name, h));
            }
            var obs = new List<LevelingNetworkAdjuster.Observation>();
            foreach (var r in SiecObservations)
            {
                if (string.IsNullOrWhiteSpace(r.From) || string.IsNullOrWhiteSpace(r.To)) continue;
                if (!TryReadCoordinate(r.DeltaH, out double dh))
                    throw new FormatException($"{r.From}→{r.To}: podaj ΔH.");
                TryReadCoordinate(r.Distance, out double dist);
                double? sig = TryReadCoordinate(r.Sigma, out double s) ? s : null;
                if (!(dist > 0) && sig is null) dist = 100;
                obs.Add(new LevelingNetworkAdjuster.Observation(r.From.Trim(), r.To.Trim(), dh, Math.Max(dist, 0.1), sig));
            }
            _lastSiec = LevelingNetworkAdjuster.Adjust(fixedPts, obs);
            SiecSigma0 = Fmt(_lastSiec.Value.Sigma0);
            ApplySiecErrorDiagnostics(_lastSiec.Value);
            CanSaveSiec = true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            _lastSiec = null;
            CanSaveSiec = false;
            SiecProtocol = SiecSigma0 = "";
            SiecErrorFlags.Clear();
            SiecStatus = ex.Message;
        }
    }

    public void SaveSiecNiwelacyjna()
    {
        if (_lastSiec is null || !CanSaveSiec) return;
        int n = 0;
        foreach (var h in _lastSiec.Value.Heights.Where(h => !h.IsFixed))
        {
            SurveyPoint? existing = Points.FirstOrDefault(p =>
                string.Equals(p.Number, h.Point, StringComparison.Ordinal));
            if (existing is null) continue;
            var updated = existing with { H = h.Height.ToString("R", CultureInfo.InvariantCulture) };
            int idx = Points.IndexOf(existing);
            Points[idx] = updated;
            n++;
        }
        if (n == 0)
        {
            SiecStatus = LocalizationService.Translate(
                "Brak punktów projektu do aktualizacji H (dodaj punkty o tych numerach).");
            return;
        }
        SavePoints(CreateOperationHistoryEntry("Sieć niwelacyjna", SiecStatus, new { Count = n }));
        RefreshPointCoordinateDisplays();
        SiecStatus = LocalizationService.TranslateFormat("Zaktualizowano wysokości: {0}.", n);
        CanSaveSiec = false;
    }

    // ── Kalkulator geodezyjny ────────────────────────────────────────────────
    private static readonly string[] KalkulatorGeoModeKeys =
        ["Zadanie odwrotne", "Zadanie wprost", "Zasłona / offset"];
    public IReadOnlyList<string> KalkulatorGeoModeOptions =>
        KalkulatorGeoModeKeys.Select(LocalizationService.Translate).ToArray();
    private string _selectedKalkulatorGeoMode = KalkulatorGeoModeKeys[0];
    public string SelectedKalkulatorGeoMode
    {
        get => LocalizationService.Translate(_selectedKalkulatorGeoMode);
        set
        {
            string key = KalkulatorGeoModeKeys.FirstOrDefault(m =>
                m == value || LocalizationService.Translate(m) == value) ?? KalkulatorGeoModeKeys[0];
            if (SetProperty(ref _selectedKalkulatorGeoMode, key))
            {
                OnPropertyChanged(nameof(IsKalkOdwrotne));
                OnPropertyChanged(nameof(IsKalkWprost));
                OnPropertyChanged(nameof(IsKalkZaslona));
            }
        }
    }
    public bool IsKalkOdwrotne => _selectedKalkulatorGeoMode == KalkulatorGeoModeKeys[0];
    public bool IsKalkWprost => _selectedKalkulatorGeoMode == KalkulatorGeoModeKeys[1];
    public bool IsKalkZaslona => _selectedKalkulatorGeoMode == KalkulatorGeoModeKeys[2];

    private string? _kgPointA; public string? KgPointA { get => _kgPointA; set { if (SetProperty(ref _kgPointA, value)) ApplyPointXY(value, (x, y) => { KgAx = x; KgAy = y; }); } }
    private string? _kgPointB; public string? KgPointB { get => _kgPointB; set { if (SetProperty(ref _kgPointB, value)) ApplyPointXY(value, (x, y) => { KgBx = x; KgBy = y; }); } }
    private string _kgAx = ""; public string KgAx { get => _kgAx; set { if (SetProperty(ref _kgAx, value)) RecalculateKalkulatorGeo(); } }
    private string _kgAy = ""; public string KgAy { get => _kgAy; set { if (SetProperty(ref _kgAy, value)) RecalculateKalkulatorGeo(); } }
    private string _kgBx = ""; public string KgBx { get => _kgBx; set { if (SetProperty(ref _kgBx, value)) RecalculateKalkulatorGeo(); } }
    private string _kgBy = ""; public string KgBy { get => _kgBy; set { if (SetProperty(ref _kgBy, value)) RecalculateKalkulatorGeo(); } }
    private string _kgAzimuth = ""; public string KgAzimuth { get => _kgAzimuth; set { if (SetProperty(ref _kgAzimuth, value)) RecalculateKalkulatorGeo(); } }
    private string _kgDistance = ""; public string KgDistance { get => _kgDistance; set { if (SetProperty(ref _kgDistance, value)) RecalculateKalkulatorGeo(); } }
    private string _kgAlong = ""; public string KgAlong { get => _kgAlong; set { if (SetProperty(ref _kgAlong, value)) RecalculateKalkulatorGeo(); } }
    private string _kgOffset = ""; public string KgOffset { get => _kgOffset; set { if (SetProperty(ref _kgOffset, value)) RecalculateKalkulatorGeo(); } }
    private string _kgOutX = ""; public string KgOutX { get => _kgOutX; private set => SetProperty(ref _kgOutX, value); }
    private string _kgOutY = ""; public string KgOutY { get => _kgOutY; private set => SetProperty(ref _kgOutY, value); }
    private string _kgOutDist = ""; public string KgOutDist { get => _kgOutDist; private set => SetProperty(ref _kgOutDist, value); }
    private string _kgOutAz = ""; public string KgOutAz { get => _kgOutAz; private set => SetProperty(ref _kgOutAz, value); }
    private string _kgProtocol = ""; public string KgProtocol { get => _kgProtocol; private set => SetProperty(ref _kgProtocol, value); }
    private string _kgStatus = ""; public string KgStatus { get => _kgStatus; private set => SetProperty(ref _kgStatus, value); }
    private bool _canSaveKg; public bool CanSaveKg { get => _canSaveKg; private set => SetProperty(ref _canSaveKg, value); }
    private string _kgSaveNumber = ""; public string KgSaveNumber { get => _kgSaveNumber; set => SetProperty(ref _kgSaveNumber, value); }

    private void OnKalkulatorGeoOpened()
    {
        OnPropertyChanged(nameof(CalcPointChoices));
        KgStatus = LocalizationService.Translate("Azymut, długość, zadanie odwrotne / wprost, zasłona.");
        RecalculateKalkulatorGeo();
    }

    private void RecalculateKalkulatorGeo()
    {
        try
        {
            CanSaveKg = false;
            if (IsKalkOdwrotne)
            {
                if (!TryReadCoordinate(KgAx, out double ax) || !TryReadCoordinate(KgAy, out double ay) ||
                    !TryReadCoordinate(KgBx, out double bx) || !TryReadCoordinate(KgBy, out double by))
                {
                    ClearKg("Podaj A i B.");
                    return;
                }
                var r = GeodeticQuickCalculator.Inverse(ax, ay, bx, by);
                KgOutDist = Fmt(r.Distance);
                KgOutAz = GeodeticQuickCalculator.FormatAngle(r.AzimuthRadians, UseGons);
                KgOutX = KgOutY = "";
                KgProtocol = r.Protocol;
                KgStatus = r.Summary;
            }
            else if (IsKalkWprost)
            {
                if (!TryReadCoordinate(KgAx, out double ax) || !TryReadCoordinate(KgAy, out double ay) ||
                    !TryReadCoordinate(KgAzimuth, out double az) || !TryReadCoordinate(KgDistance, out double d))
                {
                    ClearKg("Podaj A, azymut i odległość.");
                    return;
                }
                var r = GeodeticQuickCalculator.Forward(ax, ay,
                    IntersectionCalculator.ToRadians(az, UseGons), d);
                KgOutX = Fmt(r.X);
                KgOutY = Fmt(r.Y);
                KgOutDist = KgOutAz = "";
                KgProtocol = r.Protocol;
                KgStatus = r.Summary;
                CanSaveKg = true;
                if (string.IsNullOrWhiteSpace(KgSaveNumber))
                    KgSaveNumber = GetNextAvailablePointNumber();
            }
            else
            {
                if (!TryReadCoordinate(KgAx, out double ax) || !TryReadCoordinate(KgAy, out double ay) ||
                    !TryReadCoordinate(KgBx, out double bx) || !TryReadCoordinate(KgBy, out double by) ||
                    !TryReadCoordinate(KgAlong, out double along) || !TryReadCoordinate(KgOffset, out double off))
                {
                    ClearKg("Podaj A, B, odległość wzdłuż i offset.");
                    return;
                }
                var r = GeodeticQuickCalculator.OffsetAlong(ax, ay, bx, by, along, off);
                KgOutX = Fmt(r.X);
                KgOutY = Fmt(r.Y);
                KgProtocol = r.Protocol;
                KgStatus = r.Summary;
                CanSaveKg = true;
                if (string.IsNullOrWhiteSpace(KgSaveNumber))
                    KgSaveNumber = GetNextAvailablePointNumber();
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ClearKg(ex.Message);
        }
    }

    private void ClearKg(string msg)
    {
        KgOutX = KgOutY = KgOutDist = KgOutAz = KgProtocol = "";
        KgStatus = LocalizationService.Translate(msg);
        CanSaveKg = false;
    }

    public void SaveKalkulatorGeoPoint()
    {
        if (!CanSaveKg || string.IsNullOrWhiteSpace(KgOutX)) return;
        if (TryAddResultPoint(KgSaveNumber, KgOutX, KgOutY, "", "KG",
                "Kalkulator geodezyjny", KgStatus))
        {
            KgStatus = LocalizationService.Translate("Zapisano punkt.");
            CanSaveKg = false;
        }
        else KgStatus = LocalizationService.Translate("Nie udało się zapisać (numer zajęty?).");
    }
}
