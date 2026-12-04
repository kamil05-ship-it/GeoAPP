using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Ekw;
using GeoAPP.Services.Drawing;
using GeoAPP.Services.Ekw;

namespace GeoAPP.ViewModels;

public partial class GeoportaleViewModel
{
    public ObservableCollection<ParcelPrintRow> ParcelPrintItems { get; } = new();
    public ObservableCollection<EkwViewOption> EkwViewOptions { get; } = new(EkwBrowseService.AvailableViewOptions);
    public ObservableCollection<string> ParcelPrintLayoutOptions { get; } = new(
        ["Ciągły (wszystkie działki)", "Strony (jedna działka)"]);

    [ObservableProperty] private bool _isParcelPrintPanelVisible;
    [ObservableProperty] private bool _isEkwChooserVisible;
    [ObservableProperty] private bool _isEkwViewerVisible;
    [ObservableProperty] private ParcelPrintRow? _selectedParcelPrintRow;
    [ObservableProperty] private string _selectedParcelPrintLayoutLabel = "Ciągły (wszystkie działki)";
    [ObservableProperty] private EkwViewOption? _selectedEkwViewOption;
    [ObservableProperty] private string _parcelPrintSummary = "Brak listy działek — pobierz GML lub wczytaj z ostatniego pliku.";
    [ObservableProperty] private string _ekwViewerTitle = "e-KW";
    [ObservableProperty] private string _ekwViewerBody = "";
    [ObservableProperty] private string _ekwViewerNotes = "";
    [ObservableProperty] private string _ekwViewerStatus = "";
    [ObservableProperty] private EkwBrowseResult? _lastEkwSession;
    [ObservableProperty] private bool _canOpenEkwForSelected;

    partial void OnSelectedParcelPrintRowChanged(ParcelPrintRow? value)
    {
        CanOpenEkwForSelected = value?.CanBrowseEkw == true;
    }

    [RelayCommand]
    private void OpenParcelPrintPanel()
    {
        ReloadParcelPrintList();
        IsParcelPrintPanelVisible = true;
        IsEkwChooserVisible = false;
        IsEkwViewerVisible = false;
        StatusText = ParcelPrintSummary;
    }

    [RelayCommand]
    private void CloseParcelPrintPanel()
    {
        IsParcelPrintPanelVisible = false;
        IsEkwChooserVisible = false;
        IsEkwViewerVisible = false;
    }

    [RelayCommand]
    private void ReloadParcelPrintList()
    {
        ParcelPrintItems.Clear();
        SelectedParcelPrintRow = null;

        string? gmlPath = SelectedRobota?.LastGmlPath;
        if (string.IsNullOrWhiteSpace(gmlPath))
            gmlPath = LastOutputPath;

        string? resolvedGml = ResolveGmlPath(gmlPath);
        if (!string.IsNullOrWhiteSpace(resolvedGml) && File.Exists(resolvedGml))
        {
            try
            {
                var parcels = ParcelEkwHelpers.LoadParcelsFromGml(resolvedGml);
                foreach (ParcelPrintRow row in ParcelEkwHelpers.BuildPrintRows(parcels))
                    ParcelPrintItems.Add(row);
                LastOutputPath = resolvedGml;
            }
            catch (Exception ex)
            {
                ParcelPrintSummary = "Błąd odczytu GML działek: " + ex.Message;
                AppendLog(ParcelPrintSummary);
                return;
            }
        }
        else if (HasProject)
        {
            try
            {
                DrawingDocument doc = DrawingDocumentStore.LoadFromProject(_projectPath);
                foreach (ParcelPrintRow row in ParcelPrintService.FromDrawing(doc))
                    ParcelPrintItems.Add(row);
            }
            catch (Exception ex)
            {
                ParcelPrintSummary = "Nie udało się wczytać działek z rysunku: " + ex.Message;
                return;
            }
        }
        else
        {
            ParcelPrintSummary = "Brak pliku GML działek — najpierw pobierz GML dla obszaru zgłoszenia.";
            return;
        }

        int withKw = ParcelPrintItems.Count(r => r.CanBrowseEkw);
        int unreg = ParcelPrintItems.Count(r => r.LegalStatus == ParcelLegalStatus.Unregulated);
        ParcelPrintSummary =
            $"Działki: {ParcelPrintItems.Count} · z e-KW: {withKw} · nieuregulowany: {unreg}. " +
            "Wybierz działkę → wydruk ciągły/strony; przy KW użyj „e-KW”.";
        if (ParcelPrintItems.Count > 0)
            SelectedParcelPrintRow = ParcelPrintItems[0];
        AppendLog(ParcelPrintSummary);
    }

    [RelayCommand]
    private void PrintParcels()
    {
        if (ParcelPrintItems.Count == 0)
        {
            StatusText = "Brak działek do wydruku — wczytaj GML.";
            return;
        }

        ParcelPrintLayout layout = SelectedParcelPrintLayoutLabel.StartsWith("Strony", StringComparison.OrdinalIgnoreCase)
            ? ParcelPrintLayout.SinglePages
            : ParcelPrintLayout.Continuous;

        string? outDir = ResolveProjectOutDir("geoportale_wydruk_dzialek")
                         ?? Path.Combine(Path.GetTempPath(), "geoapp_wydruk_dzialek");
        Directory.CreateDirectory(outDir);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string path = Path.Combine(outDir, $"dzialki_{layout}_{stamp}.pdf");
        try
        {
            ParcelPrintService.ExportPdf(
                path,
                ParcelPrintItems.ToList(),
                layout,
                title: "GeoAPP — wydruk działek ewidencyjnych",
                noticeNumber: string.IsNullOrWhiteSpace(WorkNoticeNumber)
                    ? SelectedRobota?.NumerZgloszenia
                    : WorkNoticeNumber);
            LastOutputPath = path;
            StatusText = $"Wydruk działek ({layout}): {path}";
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Wydruk działek nieudany: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    [RelayCommand]
    private void OpenEkwChooser(ParcelPrintRow? row)
    {
        if (row is not null)
            SelectedParcelPrintRow = row;

        if (SelectedParcelPrintRow is null || !SelectedParcelPrintRow.CanBrowseEkw)
        {
            StatusText = SelectedParcelPrintRow?.LegalStatus == ParcelLegalStatus.Unregulated
                ? "Nieuregulowany stan prawny — brak e-KW dla tej działki."
                : "Brak numeru KW / podstawy dokumentowej — przycisk e-KW niedostępny.";
            return;
        }

        SelectedEkwViewOption ??= EkwViewOptions.FirstOrDefault();
        IsEkwChooserVisible = true;
        IsEkwViewerVisible = false;
    }

    [RelayCommand]
    private void CancelEkwChooser()
    {
        IsEkwChooserVisible = false;
    }

    [RelayCommand]
    private void ConfirmEkwView()
    {
        if (SelectedParcelPrintRow is null || SelectedEkwViewOption is null)
            return;

        EkwBrowseResult result = EkwBrowseService.OpenInBrowser(
            SelectedParcelPrintRow.KwNumber,
            SelectedEkwViewOption.Mode,
            SelectedParcelPrintRow.Number,
            openBrowser: true);

        LastEkwSession = result;
        IsEkwChooserVisible = false;
        EkwViewerTitle = $"e-KW · {result.KwNumber} · {EkwBrowseService.ViewModeLabel(result.ViewMode)}";
        EkwViewerBody = result.SessionSheetText;
        EkwViewerNotes = "";
        EkwViewerStatus = result.Message;
        IsEkwViewerVisible = true;
        StatusText = result.Message;
        AppendLog(result.Message);
    }

    [RelayCommand]
    private void CloseEkwViewer()
    {
        IsEkwViewerVisible = false;
    }

    [RelayCommand]
    private void ReopenEkwBrowser()
    {
        if (LastEkwSession is null) return;
        EkwBrowseResult again = EkwBrowseService.OpenInBrowser(
            LastEkwSession.KwNumber,
            LastEkwSession.ViewMode,
            SelectedParcelPrintRow?.Number,
            openBrowser: true);
        LastEkwSession = again;
        EkwViewerStatus = again.Message;
        StatusText = again.Message;
    }

    [RelayCommand]
    private void SaveEkwPdf()
    {
        if (LastEkwSession is null)
        {
            EkwViewerStatus = "Brak sesji e-KW do zapisu.";
            return;
        }

        string? outDir = ResolveProjectOutDir("geoportale_ekw")
                         ?? Path.Combine(Path.GetTempPath(), "geoapp_ekw");
        Directory.CreateDirectory(outDir);
        string safe = string.Join("_", LastEkwSession.KwNumber.Split(Path.GetInvalidFileNameChars()));
        string path = Path.Combine(outDir,
            $"ekw_{safe}_{LastEkwSession.ViewMode}_{DateTime.Now:yyyyMMdd_HHmmss}.pdf");
        try
        {
            EkwBrowseService.SaveSessionPdf(path, LastEkwSession, EkwViewerNotes);
            LastOutputPath = path;
            EkwViewerStatus = "Zapisano PDF: " + path;
            StatusText = EkwViewerStatus;
            AppendLog(EkwViewerStatus);
        }
        catch (Exception ex)
        {
            EkwViewerStatus = "Zapis PDF nieudany: " + ex.Message;
        }
    }

    private static string? ResolveGmlPath(string? pathOrDir)
    {
        if (string.IsNullOrWhiteSpace(pathOrDir)) return null;
        if (Directory.Exists(pathOrDir))
        {
            return Directory.EnumerateFiles(pathOrDir, "*.gml", SearchOption.AllDirectories)
                .FirstOrDefault();
        }

        if (File.Exists(pathOrDir) &&
            (pathOrDir.EndsWith(".gml", StringComparison.OrdinalIgnoreCase) ||
             pathOrDir.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            return pathOrDir;

        return null;
    }
}
