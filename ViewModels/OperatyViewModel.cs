using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models;
using GeoAPP.Models.Drawing;
using GeoAPP.Models.Operaty;
using GeoAPP.Services;
using GeoAPP.Services.Operaty;

namespace GeoAPP.ViewModels;

public partial class OperatyViewModel : ViewModelBase
{
    private readonly string _projectPath;
    private OperatDocument? _current;

    public ObservableCollection<OperatListItem> OperatItems { get; } = new();
    public ObservableCollection<OperatSectionItem> SectionItems { get; } = new();
    public ObservableCollection<OperatAttachmentItem> AttachmentItems { get; } = new();
    public ObservableCollection<string> VersionLines { get; } = new();
    public ObservableCollection<OperatPdfPreviewPageItem> PdfPreviewPages { get; } = new();
    public ObservableCollection<string> TypeOptions { get; } = new(
        ["Osnowa", "Mapa sytuacyjna", "Inwentaryzacja", "Fotogrametria", "Mapa wywiadu"]);
    public ObservableCollection<string> StatusOptions { get; } = new(
        ["Szkic", "Do podpisu", "Archiwum"]);
    public ObservableCollection<string> ZakresOptions { get; } = new(
        ["Bez profilu PODGiK", "Zakres 1 — osnowa", "Zakres 2 — mapa sytuacyjno-wysokościowa", "Zakres 4 — inwentaryzacja powykonawcza"]);
    public ObservableCollection<string> PodgikOfficeOptions { get; } = new(
        PodgikOfficeCatalog.All.Select(o => o.Name));

    [ObservableProperty] private string _statusText = "Operaty — ośrodki PODGiK, ewidencja PL, tytuł/TOC/pieczątki, tyczenie, powykonawcza+szafury.";
    [ObservableProperty] private string _selectedPodgikOffice = PodgikOfficeCatalog.All.FirstOrDefault()?.Name ?? "";
    [ObservableProperty] private string _podgikDocumentsText = "";
    [ObservableProperty] private string _ewidencjaObreb = "";
    [ObservableProperty] private string _ewidencjaDzialka = "";
    [ObservableProperty] private string _ewidencjaKw = "";
    [ObservableProperty] private string _ewidencjaMiejscowosc = "";
    [ObservableProperty] private string _ewidencjaGmina = "";
    [ObservableProperty] private string _ewidencjaPowiat = "";
    [ObservableProperty] private string _previewText = "";
    [ObservableProperty] private string _pdfPreviewSummary = "Brak podglądu PDF eksportu";
    [ObservableProperty] private bool _showPdfExportPreview = true;
    [ObservableProperty] private string _newTitle = "Operat techniczny";
    [ObservableProperty] private string _newObjectName = "";
    [ObservableProperty] private string _newClient = "";
    [ObservableProperty] private string _newContractor = "";
    [ObservableProperty] private string _selectedType = "Osnowa";
    [ObservableProperty] private string _selectedStatus = "Szkic";
    [ObservableProperty] private string _selectedZakres = "Bez profilu PODGiK";
    [ObservableProperty] private string _workNoticeNumber = "";
    [ObservableProperty] private string _completenessText = "";
    [ObservableProperty] private string _metaCrs = "PL-2000";
    [ObservableProperty] private string _metaHeight = "PL-EVRF2007-NH";
    [ObservableProperty] private string _metaScale = "1:500";
    [ObservableProperty] private string _metaSurveyDate = DateTime.Now.ToString("yyyy-MM-dd");
    [ObservableProperty] private string _selectedSectionBody = "";
    [ObservableProperty] private string _selectedSectionTitle = "";
    [ObservableProperty] private OperatListItem? _selectedOperat;
    [ObservableProperty] private OperatSectionItem? _selectedSection;
    [ObservableProperty] private string _attachmentPath = "";
    [ObservableProperty] private string _attachmentCaption = "";
    [ObservableProperty] private string _customTemplateName = "";
    [ObservableProperty] private bool _hasProject;
    [ObservableProperty] private string _listSummary = "Brak operatów";

    public OperatyViewModel(string? projectPath = null)
    {
        _projectPath = projectPath ?? "";
        HasProject = !string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath);
        RefreshOfficeDocuments();
        if (HasProject)
            ReloadList();
        else
            StatusText = "Otwórz projekt (.prj), aby tworzyć i zapisywać operaty.";
    }

    partial void OnSelectedPodgikOfficeChanged(string value) => RefreshOfficeDocuments();

    partial void OnSelectedOperatChanged(OperatListItem? value)
    {
        if (value is null) return;
        LoadOperat(value.Id);
    }

    partial void OnSelectedSectionChanged(OperatSectionItem? value)
    {
        if (value is null)
        {
            SelectedSectionTitle = "";
            SelectedSectionBody = "";
            return;
        }
        SelectedSectionTitle = value.Title;
        SelectedSectionBody = value.Body;
    }

    [RelayCommand]
    private void CreateOperat()
    {
        if (!EnsureProject()) return;
        PodgikZakres zakres = ParseZakres(SelectedZakres);
        OperatDocument doc;
        if (zakres != PodgikZakres.None)
        {
            doc = OperatDocumentStore.CreateFromZakres(
                zakres, NewTitle, NewObjectName, NewClient, NewContractor, MetaCrs, MetaHeight);
        }
        else
        {
            OperatType type = ParseType(SelectedType);
            doc = OperatDocumentStore.CreateFromTemplate(
                type, NewTitle, NewObjectName, NewClient, NewContractor, MetaCrs, MetaHeight);
        }
        doc.SurveyDate = MetaSurveyDate;
        doc.MapScale = MetaScale;
        doc.WorkNoticeNumber = WorkNoticeNumber ?? "";
        ApplyProjectCrs(doc);
        OperatDocumentStore.SaveDocument(_projectPath, doc);
        AppendHistory("Utworzono operat: " + doc.Title);
        ReloadList();
        SelectedOperat = OperatItems.FirstOrDefault(i => i.Id == doc.Id);
        StatusText = zakres == PodgikZakres.None
            ? $"Utworzono operat „{doc.Title}” (v{doc.Version})."
            : $"Utworzono operat „{doc.Title}” · {OperatZakresCatalog.Label(zakres)} (v{doc.Version}).";
    }

    [RelayCommand]
    private void SaveCurrent()
    {
        if (_current is null || !EnsureProject()) return;
        ApplyMetaToCurrent();
        ApplySectionEdit();
        OperatComposer.BumpVersion(_current, "Zapis ręczny");
        OperatDocumentStore.SaveDocument(_projectPath, _current);
        AppendHistory($"Zapisano operat v{_current.Version}: {_current.Title}");
        ReloadList();
        SelectedOperat = OperatItems.FirstOrDefault(i => i.Id == _current.Id);
        RefreshPreview();
        StatusText = $"Zapisano v{_current.Version} · {OperatDocumentStore.StatusLabel(_current.Status)}";
    }

    [RelayCommand]
    private void SetStatus()
    {
        if (_current is null || !EnsureProject()) return;
        OperatStatus st = ParseStatus(SelectedStatus);
        ApplyMetaToCurrent();
        if (st == OperatStatus.DoPodpisu &&
            !OperatCompletenessValidator.CanSetDoPodpisu(_current, out OperatCompletenessReport report))
        {
            CompletenessText = report.Summary;
            StatusText = "Nie można ustawić „Do podpisu”: " + report.Summary;
            return;
        }
        OperatComposer.BumpVersion(_current, "Zmiana statusu → " + OperatDocumentStore.StatusLabel(st), st);
        OperatDocumentStore.SaveDocument(_projectPath, _current);
        ReloadList();
        SelectedOperat = OperatItems.FirstOrDefault(i => i.Id == _current.Id);
        BindVersionHistory();
        RefreshCompleteness();
        StatusText = $"Status: {OperatDocumentStore.StatusLabel(st)}";
    }

    [RelayCommand]
    private void ValidateCompleteness()
    {
        if (_current is null) { StatusText = "Brak wybranego operatu."; return; }
        ApplyMetaToCurrent();
        RefreshCompleteness();
        StatusText = CompletenessText;
    }

    [RelayCommand]
    private void GenerateFieldSketch()
    {
        if (_current is null || !EnsureProject()) return;
        try
        {
            ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
            DrawingDocument drawing = ProjectArchiveStore.ReadDrawing(_projectPath);
            string outDir = Path.Combine(Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath(), "operaty_export");
            var sketch = OperatFieldSketchGenerator.GenerateAndAttach(_current, data.Points, drawing, outDir);
            RefreshSections();
            BindAttachments();
            RefreshPreview();
            RefreshCompleteness();
            StatusText = $"Szkic polowy: {sketch.PointCount} pkt, {sketch.ParcelCount} działek → {Path.GetFileName(sketch.SvgPath)}";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd auto-szkicu: " + ex.Message;
        }
    }

    [RelayCommand]
    private void ComposeInterviewMap()
    {
        if (_current is null || !EnsureProject()) return;
        try
        {
            ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
            DrawingDocument drawing = ProjectArchiveStore.ReadDrawing(_projectPath);
            string outDir = Path.Combine(Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath(), "operaty_export");
            var map = OperatInterviewMapComposer.ComposeAndAttach(_current, drawing, data.Points, outDir);
            MetaScale = _current.MapScale;
            RefreshSections();
            BindAttachments();
            RefreshPreview();
            RefreshCompleteness();
            StatusText =
                $"Mapa wywiadu: istniejące={map.ExistingCount}, projektowane={map.DesignedCount}, kolizje={map.CollisionCount}";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd mapy wywiadu: " + ex.Message;
        }
    }

    [RelayCommand]
    private void ExportPodgikPackage()
    {
        if (_current is null || !EnsureProject()) return;
        try
        {
            ApplyMetaToCurrent();
            ApplySectionEdit();
            string outDir = Path.Combine(Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath(), "operaty_export");
            var result = OperatPackageExporter.Export(_current, outDir, createZip: true);
            CompletenessText = result.Completeness.Summary;
            StatusText = result.ZipPath is not null
                ? $"Paczka PODGiK: {result.FileCount} plików → {result.ZipPath}"
                : $"Paczka PODGiK: {result.FileCount} plików → {result.FolderPath}";
            if (!string.IsNullOrWhiteSpace(result.ZipPath) && File.Exists(result.ZipPath))
            {
                OperatComposer.AddAttachment(_current, result.ZipPath, "Paczka PODGiK (ZIP)");
                BindAttachments();
            }
        }
        catch (Exception ex)
        {
            StatusText = "Eksport paczki: " + ex.Message;
        }
    }

    [RelayCommand]
    private void ApplySelectedPodgikOffice()
    {
        if (_current is null) { StatusText = "Najpierw utwórz/wybierz operat."; return; }
        var office = PodgikOfficeCatalog.All.FirstOrDefault(o =>
            string.Equals(o.Name, SelectedPodgikOffice, StringComparison.OrdinalIgnoreCase));
        if (office is null)
        {
            StatusText = "Wybierz ośrodek PODGiK z listy.";
            return;
        }

        _current.PodgikOfficeId = office.Id;
        _current.PodgikOfficeName = office.Name;
        string list = PodgikOfficeCatalog.FormatDocumentList(office);
        PodgikDocumentsText = list;
        var section = _current.Sections.FirstOrDefault(s =>
            s.Title.Contains("ośrodek", StringComparison.OrdinalIgnoreCase) ||
            s.Title.Contains("PODGiK — dokumenty", StringComparison.OrdinalIgnoreCase));
        if (section is null)
        {
            _current.Sections.Insert(0, new OperatSection
            {
                Title = "PODGiK — dokumenty ośrodka",
                Body = list,
                Order = 0
            });
            OperatEwidencjaHelpers.Renumber(_current);
        }
        else section.Body = list;

        RefreshSections();
        RefreshPreview();
        StatusText = $"Ośrodek: {office.Name} · {office.Documents.Count} dokumentów";
    }

    /// <summary>Live GET WWW ośrodka + publiczne linki / bezpłatne dokumenty → folder projektu.</summary>
    [RelayCommand]
    private async Task LiveDownloadPodgikAsync()
    {
        var office = PodgikOfficeCatalog.All.FirstOrDefault(o =>
            string.Equals(o.Name, SelectedPodgikOffice, StringComparison.OrdinalIgnoreCase));
        if (office is null)
        {
            StatusText = "Wybierz ośrodek PODGiK.";
            return;
        }

        try
        {
            StatusText = $"Pobieranie live PODGiK: {office.Name}…";
            string root = HasProject
                ? Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath()
                : Path.GetTempPath();
            string outDir = Path.Combine(root, "operaty_export", "podgik_live", office.Id);
            var result = await PodgikLiveDownloadService.DownloadOfficeMaterialsAsync(office, outDir)
                .ConfigureAwait(true);
            if (_current is not null && result.Files.Count > 0)
            {
                string zipOrDir = result.OutputDirectory;
                OperatComposer.AddAttachment(_current, Path.Combine(zipOrDir, "podgik_live_manifest.txt"),
                    "PODGiK live — manifest");
                BindAttachments();
            }

            StatusText = result.Summary + " → " + result.OutputDirectory;
        }
        catch (Exception ex)
        {
            StatusText = "Live PODGiK: " + ex.Message;
        }
    }

    [RelayCommand]
    private void InsertEwidencjaFillIn()
    {
        if (_current is null) { StatusText = "Najpierw utwórz/wybierz operat."; return; }
        var ids = OperatEwidencjaHelpers.Normalize(new OperatEwidencjaIds
        {
            Powiat = EwidencjaPowiat,
            Gmina = EwidencjaGmina,
            ObrebName = EwidencjaObreb,
            NumerDzialki = EwidencjaDzialka,
            KwNumber = EwidencjaKw,
            Miejscowosc = EwidencjaMiejscowosc,
            Wojewodztwo = _current.Ewidencja.Wojewodztwo,
            JednostkaEwidencyjna = _current.Ewidencja.JednostkaEwidencyjna
        });
        if (string.IsNullOrWhiteSpace(ids.ObrebName) && string.IsNullOrWhiteSpace(ids.NumerDzialki))
            ids = OperatEwidencjaHelpers.CreateDemoIds();
        _current.Ewidencja = ids;
        OperatEwidencjaHelpers.InsertIntoOperat(_current, ids);
        EwidencjaObreb = ids.ObrebName;
        EwidencjaDzialka = ids.NumerDzialki;
        EwidencjaKw = ids.KwNumber;
        EwidencjaMiejscowosc = ids.Miejscowosc;
        EwidencjaGmina = ids.Gmina;
        EwidencjaPowiat = ids.Powiat;
        RefreshSections();
        RefreshPreview();
        StatusText = $"Ewidencja: {ids.IdentyfikatorDzialki} · KW {ids.KwNumber}";
    }

    [RelayCommand]
    private void ComposeTitlePageTocStamps()
    {
        if (_current is null || !EnsureProject()) return;
        try
        {
            string outDir = Path.Combine(Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath(), "operaty_export");
            var result = OperatTitlePageComposer.ComposeAndInsert(_current, outDir);
            RefreshSections();
            BindAttachments();
            RefreshPreview();
            StatusText = result.Summary;
        }
        catch (Exception ex)
        {
            StatusText = "Strona tytułowa: " + ex.Message;
        }
    }

    [RelayCommand]
    private void GenerateStakingSketch()
    {
        if (_current is null || !EnsureProject()) return;
        try
        {
            ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
            DrawingDocument drawing = ProjectArchiveStore.ReadDrawing(_projectPath);
            string outDir = Path.Combine(Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath(), "operaty_export");
            var result = OperatStakingSketchGenerator.GenerateAndAttach(_current, data.Points, drawing, outDir);
            RefreshSections();
            BindAttachments();
            RefreshPreview();
            StatusText = result.Summary;
        }
        catch (Exception ex)
        {
            StatusText = "Szkic tyczenia: " + ex.Message;
        }
    }

    [RelayCommand]
    private void ComposeAsBuiltMap()
    {
        if (_current is null || !EnsureProject()) return;
        try
        {
            ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
            DrawingDocument drawing = ProjectArchiveStore.ReadDrawing(_projectPath);
            string outDir = Path.Combine(Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath(), "operaty_export");
            var result = OperatAsBuiltMapComposer.ComposeAndAttach(
                _current, drawing, data.Points, outDir, SzafurPattern.Building);
            ProjectArchiveStore.SaveDrawing(_projectPath, drawing);
            RefreshSections();
            BindAttachments();
            RefreshPreview();
            StatusText = result.Summary;
        }
        catch (Exception ex)
        {
            StatusText = "Mapa powykonawcza: " + ex.Message;
        }
    }

    private void RefreshOfficeDocuments()
    {
        var office = PodgikOfficeCatalog.All.FirstOrDefault(o =>
            string.Equals(o.Name, SelectedPodgikOffice, StringComparison.OrdinalIgnoreCase));
        PodgikDocumentsText = office is null
            ? "Wybierz ośrodek PODGiK, aby zobaczyć listę dokumentów."
            : PodgikOfficeCatalog.FormatDocumentList(office);
    }

    [RelayCommand]
    private void InsertFromCalculations()
    {
        if (_current is null || !EnsureProject()) return;
        try
        {
            ProjectData data = ProjectArchiveStore.ReadArchive(_projectPath);
            OperatComposer.InsertCrsConsistencyNote(_current, data.Points);
            OperatComposer.InsertG7Protocol(_current, data.State.Name, data.Points);
            RefreshSections();
            RefreshPreview();
            StatusText = $"Wstawiono protokół G-7 i wykaz ({data.Points.Length} pkt).";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd wstawiania z Obliczeń: " + ex.Message;
        }
    }

    [RelayCommand]
    private void InsertFromDrawing()
    {
        if (_current is null || !EnsureProject()) return;
        try
        {
            DrawingDocument drawing = ProjectArchiveStore.ReadDrawing(_projectPath);
            OperatComposer.InsertMapCompositionNotes(_current, drawing);
            OperatComposer.InsertParcelTableFromDrawing(_current, drawing);
            if (!string.IsNullOrWhiteSpace(drawing.CrsCode))
                _current.CrsName = drawing.CrsCode;
            MetaCrs = _current.CrsName;
            MetaScale = _current.MapScale;
            RefreshSections();
            RefreshPreview();
            StatusText = "Wstawiono kompozycję mapy i tabelę działek z Rysowania.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd wstawiania z Rysowania: " + ex.Message;
        }
    }

    [RelayCommand]
    private void InsertAnalysisTables()
    {
        // Analizy: działki z rysunku + punkty (brak osobnego store wyników — reuse mapy/punktów)
        InsertFromDrawing();
        InsertFromCalculations();
        StatusText = "Wstawiono tabele Analiz (działki + punkty/protokół).";
    }

    [RelayCommand]
    private void AddAttachment()
    {
        if (_current is null) return;
        if (string.IsNullOrWhiteSpace(AttachmentPath))
        {
            StatusText = "Podaj ścieżkę załącznika.";
            return;
        }
        OperatAttachment att = OperatComposer.AddAttachment(_current, AttachmentPath.Trim(), AttachmentCaption);
        BindAttachments();
        StatusText = $"Dodano Zał. {att.Number}: {att.FileName}";
    }

    [RelayCommand]
    private void ApplySectionEdit()
    {
        if (_current is null || SelectedSection is null) return;
        OperatSection? s = _current.Sections.FirstOrDefault(x => x.Id == SelectedSection.Id);
        if (s is null) return;
        if (!string.IsNullOrWhiteSpace(SelectedSectionTitle))
            s.Title = SelectedSectionTitle.Trim();
        s.Body = SelectedSectionBody ?? "";
        SelectedSection.Title = s.Title;
        SelectedSection.Body = s.Body;
        RefreshPreview();
    }

    [RelayCommand]
    private void SaveAsCustomTemplate()
    {
        if (_current is null || !EnsureProject()) return;
        var clone = OperatDocumentStore.CloneAsCustomTemplate(_current, CustomTemplateName);
        OperatDocumentStore.SaveDocument(_projectPath, clone);
        ReloadList();
        StatusText = $"Zapisano własny szablon „{clone.Title}”.";
    }

    [RelayCommand]
    private void ExportPdf() => Export("PDF");

    [RelayCommand]
    private void ExportDocx() => Export("DOCX");

    [RelayCommand]
    private void ExportRtf() => Export("RTF");

    [RelayCommand]
    private void RefreshPreview()
    {
        if (_current is null)
        {
            PreviewText = "";
            ClearPdfPreview();
            return;
        }
        ApplyMetaToCurrent();
        // Tekst + współrzędne (raporty/listy) — bez zmian roli.
        PreviewText = OperatDocumentStore.ComposePlainText(_current);
        // Podgląd wyniku eksportu PDF (nie edytor dokumentu).
        RebuildPdfExportPreview(PreviewText);
    }

    private void RebuildPdfExportPreview(string plainText)
    {
        ClearPdfPreview();
        try
        {
            var pages = OperatPdfExportPreview.RenderExportPages(plainText, maxPages: 12);
            foreach (var page in pages)
            {
                using var ms = new MemoryStream(page.PngBytes);
                PdfPreviewPages.Add(new OperatPdfPreviewPageItem
                {
                    PageIndex = page.PageIndex,
                    Label = $"Strona {page.PageIndex + 1}/{pages.Count}",
                    Image = new Bitmap(ms)
                });
            }
            PdfPreviewSummary = PdfPreviewPages.Count == 0
                ? "Brak stron PDF"
                : $"Podgląd eksportu PDF · {PdfPreviewPages.Count} str. (układ = plik po Eksport PDF)";
        }
        catch (Exception ex)
        {
            PdfPreviewSummary = "Podgląd PDF nieudany: " + ex.Message;
        }
    }

    private void ClearPdfPreview()
    {
        foreach (var p in PdfPreviewPages)
            p.Image?.Dispose();
        PdfPreviewPages.Clear();
        PdfPreviewSummary = "Brak podglądu PDF eksportu";
    }

    public void SaveToProject()
    {
        if (_current is null || !HasProject) return;
        ApplyMetaToCurrent();
        ApplySectionEdit();
        OperatDocumentStore.SaveDocument(_projectPath, _current);
    }

    private void Export(string format)
    {
        if (_current is null)
        {
            StatusText = "Brak wybranego operatu.";
            return;
        }
        ApplyMetaToCurrent();
        ApplySectionEdit();
        string text = OperatDocumentStore.ComposePlainText(_current);
        string dir = HasProject
            ? Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath()
            : Path.GetTempPath();
        string safe = string.Join("_", (_current.Title ?? "operat").Split(Path.GetInvalidFileNameChars()));
        string ext = format.ToLowerInvariant();
        string path = Path.Combine(dir, $"{safe}_v{_current.Version}.{ext}");
        try
        {
            ProtocolDocumentExporter.ExportText(path, text, format);
            StatusText = $"Eksport {format}: {path}";
            if (HasProject)
            {
                OperatComposer.AddAttachment(_current, path, $"Eksport {format}");
                BindAttachments();
            }
        }
        catch (Exception ex)
        {
            StatusText = $"Eksport {format} nieudany: {ex.Message}";
        }
    }

    private void LoadOperat(string id)
    {
        if (!HasProject) return;
        _current = OperatDocumentStore.ReadDocument(_projectPath, id);
        if (_current is null)
        {
            StatusText = "Nie znaleziono operatu w archiwum.";
            return;
        }
        NewTitle = _current.Title;
        NewObjectName = _current.ObjectName;
        NewClient = _current.ClientName;
        NewContractor = _current.ContractorName;
        SelectedType = OperatDocumentStore.TypeLabel(_current.Type);
        SelectedStatus = OperatDocumentStore.StatusLabel(_current.Status);
        MetaCrs = _current.CrsName;
        MetaHeight = _current.HeightSystem;
        MetaScale = _current.MapScale;
        MetaSurveyDate = _current.SurveyDate;
        WorkNoticeNumber = _current.WorkNoticeNumber;
        SelectedZakres = ZakresLabel(_current.Zakres);
        if (!string.IsNullOrWhiteSpace(_current.PodgikOfficeName))
            SelectedPodgikOffice = _current.PodgikOfficeName;
        RefreshOfficeDocuments();
        var ew = _current.Ewidencja ?? new OperatEwidencjaIds();
        EwidencjaPowiat = ew.Powiat;
        EwidencjaGmina = ew.Gmina;
        EwidencjaObreb = ew.ObrebName;
        EwidencjaDzialka = ew.NumerDzialki;
        EwidencjaKw = ew.KwNumber;
        EwidencjaMiejscowosc = ew.Miejscowosc;
        RefreshSections();
        BindAttachments();
        BindVersionHistory();
        RefreshPreview();
        RefreshCompleteness();
        StatusText = $"Otwarto „{_current.Title}” v{_current.Version} · {OperatDocumentStore.StatusLabel(_current.Status)}";
    }

    private void ReloadList()
    {
        OperatItems.Clear();
        if (!HasProject) return;
        OperatIndex index = OperatDocumentStore.ReadIndex(_projectPath);
        foreach (OperatIndexEntry e in index.Items.OrderByDescending(x => x.UpdatedAt))
        {
            OperatItems.Add(new OperatListItem
            {
                Id = e.Id,
                Title = e.Title,
                TypeLabel = OperatDocumentStore.TypeLabel(e.Type),
                StatusLabel = OperatDocumentStore.StatusLabel(e.Status),
                Version = e.Version,
                Updated = e.UpdatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            });
        }
        ListSummary = OperatItems.Count == 0
            ? "Brak operatów w projekcie"
            : $"{OperatItems.Count} operat(ów) w archiwum";
    }

    private void RefreshSections()
    {
        SectionItems.Clear();
        if (_current is null) return;
        foreach (OperatSection s in _current.Sections.OrderBy(x => x.Order))
        {
            SectionItems.Add(new OperatSectionItem
            {
                Id = s.Id,
                Title = s.Title,
                Body = s.Body,
                HasTable = s.TableRows.Count > 0
            });
        }
        SelectedSection = SectionItems.FirstOrDefault();
    }

    private void BindAttachments()
    {
        AttachmentItems.Clear();
        if (_current is null) return;
        foreach (OperatAttachment a in _current.Attachments.OrderBy(x => x.Number))
        {
            AttachmentItems.Add(new OperatAttachmentItem
            {
                Number = a.Number,
                FileName = a.FileName,
                Caption = a.Caption,
                Kind = a.Kind
            });
        }
    }

    private void BindVersionHistory()
    {
        VersionLines.Clear();
        if (_current is null) return;
        foreach (OperatVersionEntry v in _current.VersionHistory.OrderByDescending(x => x.Version))
            VersionLines.Add($"v{v.Version} · {v.SavedAt:yyyy-MM-dd HH:mm} · {OperatDocumentStore.StatusLabel(v.Status)} · {v.Note}");
    }

    private void ApplyMetaToCurrent()
    {
        if (_current is null) return;
        _current.Title = string.IsNullOrWhiteSpace(NewTitle) ? _current.Title : NewTitle.Trim();
        _current.ObjectName = NewObjectName ?? "";
        _current.ClientName = NewClient ?? "";
        _current.ContractorName = NewContractor ?? "";
        _current.CrsName = MetaCrs ?? "";
        _current.HeightSystem = MetaHeight ?? "";
        _current.MapScale = MetaScale ?? "";
        _current.SurveyDate = MetaSurveyDate ?? "";
        _current.WorkNoticeNumber = WorkNoticeNumber ?? "";
        _current.Zakres = ParseZakres(SelectedZakres);
    }

    private void RefreshCompleteness()
    {
        if (_current is null)
        {
            CompletenessText = "";
            return;
        }
        OperatCompletenessReport report = OperatCompletenessValidator.Validate(_current);
        CompletenessText = report.Summary;
        if (report.MissingMandatory.Count > 0)
            CompletenessText += "\nBraki: " + string.Join("; ", report.MissingMandatory);
    }

    private void ApplyProjectCrs(OperatDocument doc)
    {
        try
        {
            DrawingDocument drawing = ProjectArchiveStore.ReadDrawing(_projectPath);
            if (!string.IsNullOrWhiteSpace(drawing.CrsCode))
                doc.CrsName = drawing.CrsCode;
        }
        catch
        {
            // ignore — CRS z formularza
        }
    }

    private bool EnsureProject()
    {
        if (HasProject) return true;
        StatusText = "Brak otwartego projektu (.prj).";
        return false;
    }

    private void AppendHistory(string summary)
    {
        try
        {
            ProjectArchiveStore.AppendOperationHistory(_projectPath, new OperationHistoryEntry(
                Guid.NewGuid().ToString("N"),
                DateTime.UtcNow,
                "Operaty",
                summary,
                ""));
        }
        catch
        {
            // historia nie blokuje zapisu operatu
        }
    }

    private static OperatType ParseType(string? s) => s switch
    {
        "Mapa sytuacyjna" => OperatType.MapaSytuacyjna,
        "Inwentaryzacja" => OperatType.Inwentaryzacja,
        "Fotogrametria" => OperatType.Fotogrametria,
        "Mapa wywiadu" => OperatType.Wywiad,
        _ => OperatType.Osnowa
    };

    private static OperatStatus ParseStatus(string? s) => s switch
    {
        "Do podpisu" => OperatStatus.DoPodpisu,
        "Archiwum" => OperatStatus.Archiwum,
        _ => OperatStatus.Szkic
    };

    private static PodgikZakres ParseZakres(string? s) => s switch
    {
        "Zakres 1 — osnowa" => PodgikZakres.Zakres1,
        "Zakres 2 — mapa sytuacyjno-wysokościowa" => PodgikZakres.Zakres2,
        "Zakres 4 — inwentaryzacja powykonawcza" => PodgikZakres.Zakres4,
        _ => PodgikZakres.None
    };

    private static string ZakresLabel(PodgikZakres z) => z switch
    {
        PodgikZakres.Zakres1 => "Zakres 1 — osnowa",
        PodgikZakres.Zakres2 => "Zakres 2 — mapa sytuacyjno-wysokościowa",
        PodgikZakres.Zakres4 => "Zakres 4 — inwentaryzacja powykonawcza",
        _ => "Bez profilu PODGiK"
    };
}

public sealed class OperatListItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string TypeLabel { get; set; } = "";
    public string StatusLabel { get; set; } = "";
    public int Version { get; set; }
    public string Updated { get; set; } = "";
    public string Display => $"{Title} · {TypeLabel} · {StatusLabel} · v{Version}";
}

public sealed class OperatSectionItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public bool HasTable { get; set; }
}

public sealed class OperatAttachmentItem
{
    public int Number { get; set; }
    public string FileName { get; set; } = "";
    public string Caption { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Display => $"Zał. {Number}. {FileName} ({Kind})";
}

public sealed class OperatPdfPreviewPageItem
{
    public int PageIndex { get; set; }
    public string Label { get; set; } = "";
    public Bitmap? Image { get; set; }
}
