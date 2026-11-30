using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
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
    public ObservableCollection<string> TypeOptions { get; } = new(
        ["Osnowa", "Mapa sytuacyjna", "Inwentaryzacja", "Fotogrametria"]);
    public ObservableCollection<string> StatusOptions { get; } = new(
        ["Szkic", "Do podpisu", "Archiwum"]);

    [ObservableProperty] private string _statusText = "Operaty — dokumentacja techniczna + workflow automatyzacji (0.7.1).";
    [ObservableProperty] private string _previewText = "";
    [ObservableProperty] private string _newTitle = "Operat techniczny";
    [ObservableProperty] private string _newObjectName = "";
    [ObservableProperty] private string _newClient = "";
    [ObservableProperty] private string _newContractor = "";
    [ObservableProperty] private string _selectedType = "Osnowa";
    [ObservableProperty] private string _selectedStatus = "Szkic";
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
        if (HasProject)
            ReloadList();
        else
            StatusText = "Otwórz projekt (.prj), aby tworzyć i zapisywać operaty.";
    }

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
        OperatType type = ParseType(SelectedType);
        var doc = OperatDocumentStore.CreateFromTemplate(
            type, NewTitle, NewObjectName, NewClient, NewContractor, MetaCrs, MetaHeight);
        doc.SurveyDate = MetaSurveyDate;
        doc.MapScale = MetaScale;
        ApplyProjectCrs(doc);
        OperatDocumentStore.SaveDocument(_projectPath, doc);
        AppendHistory("Utworzono operat: " + doc.Title);
        ReloadList();
        SelectedOperat = OperatItems.FirstOrDefault(i => i.Id == doc.Id);
        StatusText = $"Utworzono operat „{doc.Title}” (v{doc.Version}).";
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
        OperatComposer.BumpVersion(_current, "Zmiana statusu → " + OperatDocumentStore.StatusLabel(st), st);
        OperatDocumentStore.SaveDocument(_projectPath, _current);
        ReloadList();
        SelectedOperat = OperatItems.FirstOrDefault(i => i.Id == _current.Id);
        BindVersionHistory();
        StatusText = $"Status: {OperatDocumentStore.StatusLabel(st)}";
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
            return;
        }
        ApplyMetaToCurrent();
        PreviewText = OperatDocumentStore.ComposePlainText(_current);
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
        RefreshSections();
        BindAttachments();
        BindVersionHistory();
        RefreshPreview();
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
        _ => OperatType.Osnowa
    };

    private static OperatStatus ParseStatus(string? s) => s switch
    {
        "Do podpisu" => OperatStatus.DoPodpisu,
        "Archiwum" => OperatStatus.Archiwum,
        _ => OperatStatus.Szkic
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
