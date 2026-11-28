using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using GeoAPP.Models;
using GeoAPP.Services;

namespace GeoAPP.ViewModels;

public partial class ObliczeniaViewModel
{
    private bool _isStatykaWindowOpen;
    public bool IsStatykaWindowOpen
    {
        get => _isStatykaWindowOpen;
        private set
        {
            if (!SetProperty(ref _isStatykaWindowOpen, value)) return;
            NotifyStatykaWindowState();
        }
    }

    public bool IsStatykaWindowVisible => IsStatykaWindowOpen && !IsStatykaWindowMinimized;
    public bool IsStatykaTaskbarVisible => IsStatykaWindowOpen && IsStatykaWindowMinimized;

    private bool _isStatykaWindowMinimized;
    public bool IsStatykaWindowMinimized
    {
        get => _isStatykaWindowMinimized;
        set
        {
            if (!SetProperty(ref _isStatykaWindowMinimized, value)) return;
            OnPropertyChanged(nameof(IsStatykaWindowVisible));
            OnPropertyChanged(nameof(IsStatykaTaskbarVisible));
        }
    }

    private bool _isStatykaWindowMaximized;
    public bool IsStatykaWindowMaximized
    {
        get => _isStatykaWindowMaximized;
        set
        {
            if (!SetProperty(ref _isStatykaWindowMaximized, value)) return;
            OnPropertyChanged(nameof(IsStatykaResizeGripVisible));
        }
    }

    public bool IsStatykaResizeGripVisible => !IsStatykaWindowMaximized;

    public string StatykaWindowTitle => LocalizationService.Translate("Statyka");

    public bool IsStatykaTab
    {
        get => SelectedTab == "Statyka";
        set { if (value) SelectedTab = "Statyka"; }
    }

    public ObservableCollection<StaticEpochRow> StatykaEpochs { get; } = [];
    public ObservableCollection<StaticBaselineRow> StatykaBaselines { get; } = [];
    public ObservableCollection<StaticNetworkPointRow> StatykaPoints { get; } = [];
    public ObservableCollection<string> StatykaResidualLines { get; } = [];

    private string _statykaStatus = "";
    public string StatykaStatus
    {
        get => _statykaStatus;
        private set => SetProperty(ref _statykaStatus, value);
    }

    private string _statykaRoverInfo = "";
    public string StatykaRoverInfo
    {
        get => _statykaRoverInfo;
        private set => SetProperty(ref _statykaRoverInfo, value);
    }

    private string _statykaAsgInfo = "";
    public string StatykaAsgInfo
    {
        get => _statykaAsgInfo;
        private set => SetProperty(ref _statykaAsgInfo, value);
    }

    private string _statykaOverlapInfo = "";
    public string StatykaOverlapInfo
    {
        get => _statykaOverlapInfo;
        private set => SetProperty(ref _statykaOverlapInfo, value);
    }

    private string _statykaFormatsHint = StaticSurveyFileFormats.ExpectedFormatsDocument;
    public string StatykaFormatsHint
    {
        get => _statykaFormatsHint;
        private set => SetProperty(ref _statykaFormatsHint, value);
    }

    private string _statykaStats = "";
    public string StatykaStats
    {
        get => _statykaStats;
        private set => SetProperty(ref _statykaStats, value);
    }

    private bool _canRunStatykaAdjustment;
    public bool CanRunStatykaAdjustment
    {
        get => _canRunStatykaAdjustment;
        private set => SetProperty(ref _canRunStatykaAdjustment, value);
    }

    private bool _canSaveStatykaPoints;
    public bool CanSaveStatykaPoints
    {
        get => _canSaveStatykaPoints;
        private set => SetProperty(ref _canSaveStatykaPoints, value);
    }

    private string? _statykaRoverPath;
    private string? _statykaAsgPath;
    private RinexObservationReader.File? _statykaRoverFile;
    private RinexObservationReader.File? _statykaAsgFile;

    private void NotifyStatykaWindowState()
    {
        OnPropertyChanged(nameof(IsStatykaWindowVisible));
        OnPropertyChanged(nameof(IsStatykaTaskbarVisible));
    }

    public void OpenStatykaWindow()
    {
        IsStatykaWindowMinimized = false;
        IsStatykaWindowMaximized = false;
        IsStatykaWindowOpen = true;
        if (string.IsNullOrWhiteSpace(StatykaStatus))
        {
            StatykaStatus = LocalizationService.Translate(
                "Zaimportuj RINEX pomiaru statycznego, dane ASG-EUPOS oraz wektory bazowe, potem uruchom lokalne wyrównanie.");
        }
        RefreshStatykaReadiness();
    }

    public void CloseStatykaWindow()
    {
        IsStatykaWindowOpen = false;
        IsStatykaWindowMinimized = false;
        IsStatykaWindowMaximized = false;
    }

    public void MinimizeStatykaWindow()
    {
        if (!IsStatykaWindowOpen) return;
        IsStatykaWindowMinimized = true;
        IsStatykaWindowMaximized = false;
    }

    public void RestoreStatykaWindow()
    {
        if (!IsStatykaWindowOpen) return;
        IsStatykaWindowMinimized = false;
    }

    public void RefreshStatykaLocalization()
    {
        OnPropertyChanged(nameof(StatykaWindowTitle));
    }

    public void LoadStatykaRoverRinex(string path)
    {
        try
        {
            RinexObservationReader.File file = RinexObservationReader.Read(path);
            _statykaRoverPath = path;
            _statykaRoverFile = file;
            StatykaEpochs.Clear();
            foreach (RinexObservationReader.Epoch epoch in file.Epochs.Take(500))
            {
                StatykaEpochs.Add(new StaticEpochRow
                {
                    TimeUtc = epoch.Time.ToString("u", CultureInfo.InvariantCulture),
                    SatelliteCount = epoch.SatelliteCount,
                    Satellites = string.Join(" ", epoch.Satellites.Take(12))
                });
            }

            StatykaRoverInfo = LocalizationService.TranslateFormat(
                "Rover: {0} | marker {1} | epok {2} | RINEX {3}",
                Path.GetFileName(path),
                string.IsNullOrWhiteSpace(file.Header.MarkerName) ? "—" : file.Header.MarkerName,
                file.Epochs.Count.ToString(CultureInfo.InvariantCulture),
                file.Header.Version);

            EnsureStatykaPointFromRinex(file, Path.GetFileNameWithoutExtension(path), isFixed: false, source: "rover");
            UpdateStatykaOverlap();
            RefreshStatykaReadiness();
            StatykaStatus = LocalizationService.TranslateFormat(
                "Wczytano pomiar statyczny: {0} epok (podgląd max 500).",
                file.Epochs.Count.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            StatykaStatus = LocalizationService.TranslateFormat("Błąd RINEX (rover): {0}", ex.Message);
        }
    }

    public void LoadStatykaAsgRinex(string path)
    {
        try
        {
            RinexObservationReader.File file = RinexObservationReader.Read(path);
            _statykaAsgPath = path;
            _statykaAsgFile = file;

            string marker = string.IsNullOrWhiteSpace(file.Header.MarkerName)
                ? Path.GetFileNameWithoutExtension(path)
                : file.Header.MarkerName.Trim();

            StatykaAsgInfo = LocalizationService.TranslateFormat(
                "ASG-EUPOS: {0} | marker {1} | epok {2} | RINEX {3}",
                Path.GetFileName(path),
                marker,
                file.Epochs.Count.ToString(CultureInfo.InvariantCulture),
                file.Header.Version);

            EnsureStatykaPointFromRinex(file, marker, isFixed: true, source: "ASG-EUPOS");
            UpdateStatykaOverlap();
            RefreshStatykaReadiness();
            StatykaStatus = LocalizationService.Translate(
                "Wczytano plik ASG-EUPOS. Punkt referencyjny oznaczono jako stały.");
        }
        catch (Exception ex)
        {
            StatykaStatus = LocalizationService.TranslateFormat("Błąd RINEX (ASG-EUPOS): {0}", ex.Message);
        }
    }

    public void LoadStatykaBaselines(string path)
    {
        try
        {
            IReadOnlyList<StaticSurveyFileFormats.BaselineRow> rows = StaticSurveyFileFormats.ReadBaselineCsv(path);
            StatykaBaselines.Clear();
            foreach (StaticSurveyFileFormats.BaselineRow row in rows)
            {
                StatykaBaselines.Add(new StaticBaselineRow
                {
                    From = row.From,
                    To = row.To,
                    DeltaX = FormatStatykaNumber(row.DeltaX),
                    DeltaY = FormatStatykaNumber(row.DeltaY),
                    SigmaX = FormatStatykaNumber(row.SigmaX),
                    SigmaY = FormatStatykaNumber(row.SigmaY)
                });

                EnsureStatykaPointPlaceholder(row.From, isFixed: false, source: "wektor");
                EnsureStatykaPointPlaceholder(row.To, isFixed: false, source: "wektor");
            }

            RefreshStatykaReadiness();
            StatykaStatus = LocalizationService.TranslateFormat(
                "Wczytano wektorów bazowych: {0}.",
                rows.Count.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            StatykaStatus = LocalizationService.TranslateFormat("Błąd pliku wektorów: {0}", ex.Message);
        }
    }

    public void AddStatykaBaselineRow()
    {
        StatykaBaselines.Add(new StaticBaselineRow());
        RefreshStatykaReadiness();
    }

    public void RemoveStatykaBaselineRow(StaticBaselineRow? row)
    {
        if (row is null) return;
        StatykaBaselines.Remove(row);
        RefreshStatykaReadiness();
    }

    public void AddStatykaPointFromProject(string? number)
    {
        if (string.IsNullOrWhiteSpace(number))
        {
            StatykaStatus = LocalizationService.Translate("Wybierz punkt z projektu.");
            return;
        }

        SurveyPoint? point = Points.FirstOrDefault(p =>
            string.Equals(p.Number, number, StringComparison.Ordinal));
        if (point is null)
        {
            StatykaStatus = LocalizationService.Translate("Nie znaleziono punktu w projekcie.");
            return;
        }

        StaticNetworkPointRow? existing = StatykaPoints.FirstOrDefault(p =>
            string.Equals(p.Number, point.Number, StringComparison.Ordinal));
        if (existing is not null)
        {
            existing.ApproxX = point.X;
            existing.ApproxY = point.Y;
            existing.IsFixed = true;
            existing.Source = "projekt";
        }
        else
        {
            StatykaPoints.Add(new StaticNetworkPointRow
            {
                Number = point.Number,
                ApproxX = point.X,
                ApproxY = point.Y,
                IsFixed = true,
                Source = "projekt"
            });
        }

        RefreshStatykaReadiness();
        StatykaStatus = LocalizationService.TranslateFormat(
            "Dodano punkt stały {0} z projektu.",
            point.Number);
    }

    public void RunStatykaAdjustment()
    {
        StatykaResidualLines.Clear();
        CanSaveStatykaPoints = false;

        if (!TryBuildStatykaInput(out var points, out var baselines, out string? error))
        {
            StatykaStatus = error ?? LocalizationService.Translate("Nie można zbudować układu statyki.");
            return;
        }

        try
        {
            StaticBaselineAdjuster.Result result = StaticBaselineAdjuster.Adjust(points, baselines);

            foreach (var adj in result.Points)
            {
                StaticNetworkPointRow? row = StatykaPoints.FirstOrDefault(p =>
                    string.Equals(p.Number, adj.Number, StringComparison.Ordinal));
                if (row is null)
                {
                    row = new StaticNetworkPointRow
                    {
                        Number = adj.Number,
                        IsFixed = adj.IsFixed,
                        Source = "wyrównanie"
                    };
                    StatykaPoints.Add(row);
                }

                row.AdjustedX = FormatStatykaNumber(adj.X);
                row.AdjustedY = FormatStatykaNumber(adj.Y);
                if (!TryReadCoordinate(row.ApproxX, out _))
                    row.ApproxX = FormatStatykaNumber(adj.X - adj.Dx);
                if (!TryReadCoordinate(row.ApproxY, out _))
                    row.ApproxY = FormatStatykaNumber(adj.Y - adj.Dy);
                row.IsFixed = adj.IsFixed;
            }

            foreach (var residual in result.Residuals)
            {
                StatykaResidualLines.Add(
                    $"{residual.From}→{residual.To}: vX={residual.Vx:F4} m, vY={residual.Vy:F4} m");
            }

            StatykaStats = LocalizationService.TranslateFormat(
                "n = {0}  |  u = {1}  |  r = {2}  |  m₀ = {3}",
                result.ObservationCount.ToString(CultureInfo.InvariantCulture),
                result.UnknownCount.ToString(CultureInfo.InvariantCulture),
                result.Redundancy.ToString(CultureInfo.InvariantCulture),
                result.Sigma0.ToString("F4", CultureInfo.InvariantCulture));
            StatykaStatus = LocalizationService.Translate(result.Summary);
            CanSaveStatykaPoints = result.Points.Any(p => !p.IsFixed);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            StatykaStatus = ex.Message;
            CanSaveStatykaPoints = false;
        }
    }

    public void SaveStatykaAdjustedPoints()
    {
        if (!CanSaveStatykaPoints || StatykaPoints.Count == 0)
            return;

        var added = new List<SurveyPoint>();
        var updated = new List<string>();

        foreach (StaticNetworkPointRow row in StatykaPoints)
        {
            if (row.IsFixed) continue;
            if (!TryNormalizeCoordinate(row.AdjustedX, out string x) ||
                !TryNormalizeCoordinate(row.AdjustedY, out string y))
            {
                StatykaStatus = LocalizationService.Translate("Wynikowe współrzędne są nieprawidłowe.");
                return;
            }

            SurveyPoint? existing = Points.FirstOrDefault(p =>
                string.Equals(p.Number, row.Number, StringComparison.Ordinal));
            if (existing is not null)
            {
                int index = Points.IndexOf(existing);
                Points[index] = new SurveyPoint(row.Number, x, y, existing.H, existing.Code);
                updated.Add(row.Number);
            }
            else
            {
                var point = new SurveyPoint(row.Number, x, y, "", "STATYKA");
                Points.Add(point);
                added.Add(point);
            }
        }

        if (!SavePoints(CreateOperationHistoryEntry(
                "Statyka — wyrównanie lokalne",
                $"Zaktualizowano {updated.Count}, dodano {added.Count} pkt.",
                new { Updated = updated, Added = added.Select(p => p.Number) })))
        {
            return;
        }

        IsPointListOpen = true;
        IsPointListMinimized = false;
        StatykaStatus = LocalizationService.TranslateFormat(
            "Zapisano wyrównanie statyki: zaktualizowano {0}, dodano {1}.",
            updated.Count.ToString(CultureInfo.InvariantCulture),
            added.Count.ToString(CultureInfo.InvariantCulture));
    }

    private void EnsureStatykaPointFromRinex(
        RinexObservationReader.File file,
        string fallbackName,
        bool isFixed,
        string source)
    {
        string number = string.IsNullOrWhiteSpace(file.Header.MarkerName)
            ? fallbackName
            : file.Header.MarkerName.Trim();

        // Współrzędne ECEF z nagłówka nie są PL-1992 — zostawiamy puste Approx,
        // użytkownik podaje lokalne X/Y lub bierze z projektu. Dla ASG oznaczamy stały.
        EnsureStatykaPointPlaceholder(number, isFixed, source);

        StaticNetworkPointRow? row = StatykaPoints.FirstOrDefault(p =>
            string.Equals(p.Number, number, StringComparison.Ordinal));
        if (row is null) return;
        row.IsFixed = isFixed || row.IsFixed;
        row.Source = source;
        if (file.Header.ApproxX is double && file.Header.ApproxY is double)
        {
            // Podpowiedź ECEF w notatce statusu — nie mapujemy automatycznie do PL.
            StatykaStatus = LocalizationService.TranslateFormat(
                "Marker {0}: APPROX POSITION XYZ w RINEX (ECEF). Podaj X/Y w układzie projektu lub dodaj punkt z listy.",
                number);
        }
    }

    private void EnsureStatykaPointPlaceholder(string number, bool isFixed, string source)
    {
        if (string.IsNullOrWhiteSpace(number)) return;
        StaticNetworkPointRow? existing = StatykaPoints.FirstOrDefault(p =>
            string.Equals(p.Number, number, StringComparison.Ordinal));
        if (existing is not null)
        {
            if (isFixed) existing.IsFixed = true;
            if (string.IsNullOrWhiteSpace(existing.Source))
                existing.Source = source;
            return;
        }

        // Spróbuj współrzędnych z projektu
        SurveyPoint? project = Points.FirstOrDefault(p =>
            string.Equals(p.Number, number, StringComparison.Ordinal));
        StatykaPoints.Add(new StaticNetworkPointRow
        {
            Number = number.Trim(),
            ApproxX = project?.X ?? "",
            ApproxY = project?.Y ?? "",
            IsFixed = isFixed || project is not null && isFixed,
            Source = project is not null ? "projekt" : source
        });
    }

    private void UpdateStatykaOverlap()
    {
        if (_statykaRoverFile is null || _statykaAsgFile is null)
        {
            StatykaOverlapInfo = "";
            return;
        }

        StatykaOverlapInfo = StaticSurveyFileFormats.DescribeRinexOverlap(_statykaRoverFile, _statykaAsgFile);
    }

    private void RefreshStatykaReadiness()
    {
        CanRunStatykaAdjustment = TryBuildStatykaInput(out _, out _, out _);
        if (!CanRunStatykaAdjustment)
            CanSaveStatykaPoints = false;
    }

    private bool TryBuildStatykaInput(
        out List<StaticBaselineAdjuster.Point> points,
        out List<StaticBaselineAdjuster.Baseline> baselines,
        out string? error)
    {
        points = [];
        baselines = [];
        error = null;

        if (StatykaBaselines.Count == 0)
        {
            error = LocalizationService.Translate(
                "Dodaj wektory bazowe (CSV z post-processingu) przed wyrównaniem lokalnym.");
            return false;
        }

        if (StatykaPoints.Count < 2)
        {
            error = LocalizationService.Translate(
                "Potrzeba co najmniej dwóch punktów (ASG + rover / sieć).");
            return false;
        }

        foreach (StaticNetworkPointRow row in StatykaPoints)
        {
            if (!TryReadCoordinate(row.ApproxX, out double x) ||
                !TryReadCoordinate(row.ApproxY, out double y))
            {
                error = LocalizationService.TranslateFormat(
                    "Punkt {0}: podaj przybliżone X/Y (z projektu lub ręcznie).",
                    row.Number);
                return false;
            }

            points.Add(new StaticBaselineAdjuster.Point(row.Number.Trim(), x, y, row.IsFixed));
        }

        if (!points.Any(p => p.IsFixed))
        {
            error = LocalizationService.Translate(
                "Oznacz punkt stały (stacja ASG-EUPOS / GNSS) przed wyrównaniem.");
            return false;
        }

        foreach (StaticBaselineRow row in StatykaBaselines)
        {
            if (string.IsNullOrWhiteSpace(row.From) || string.IsNullOrWhiteSpace(row.To))
            {
                error = LocalizationService.Translate("Każdy wektor musi mieć punkty From i To.");
                return false;
            }

            if (!TryReadCoordinate(row.DeltaX, out double dx) ||
                !TryReadCoordinate(row.DeltaY, out double dy))
            {
                error = LocalizationService.Translate("Każdy wektor musi mieć dX i dY.");
                return false;
            }

            if (!TryReadCoordinate(row.SigmaX, out double sx) || !(sx > 0) ||
                !TryReadCoordinate(row.SigmaY, out double sy) || !(sy > 0))
            {
                error = LocalizationService.Translate("Każdy wektor musi mieć dodatnie σ.");
                return false;
            }

            baselines.Add(new StaticBaselineAdjuster.Baseline(
                row.From.Trim(), row.To.Trim(), dx, dy, sx, sy));
        }

        return true;
    }

    private static string FormatStatykaNumber(double value) =>
        LocalizationService.FormatCoordinate(value.ToString("R", CultureInfo.InvariantCulture));
}
