using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.Geoportale;
using GeoAPP.Services.Geoportale;

namespace GeoAPP.ViewModels;

/// <summary>
/// Moduł Geoportale — <b>Panel obsługi wykonawcy robót</b> (ścieżka główna).
/// WMS/WMTS = podkład mapowy (drugorzędny); zgłoszenia/materiały = Portal Geodety (bez fake REST).
/// </summary>
public partial class GeoportaleViewModel : ViewModelBase
{
    private readonly string _projectPath;

    public ObservableCollection<WykonawcaRobota> RobotyItems { get; } = new();
    public ObservableCollection<string> StatusFilterOptions { get; } = new();
    public ObservableCollection<PowiatGeoportalEntry> PortalItems { get; } = new();
    public ObservableCollection<string> DiscoveredTypeNames { get; } = new();
    public ObservableCollection<PowiatMapLayerInfo> DiscoveredMapLayers { get; } = new();
    public ObservableCollection<string> AuthModeOptions { get; } = new(
        ["Brak", "Klucz API", "Login / hasło"]);

    [ObservableProperty] private string _statusText =
        "Panel obsługi wykonawcy robót — lista/filtr robót, Portal Geodety, paczka zgłoszenia, materiały, ΔGML. WMS/WMTS = podkład.";
    [ObservableProperty] private string _robotyFilterText = "";
    [ObservableProperty] private string _selectedStatusFilterLabel = "Wszystkie statusy";
    [ObservableProperty] private WykonawcaRobota? _selectedRobota;
    [ObservableProperty] private string _filterText = "";
    [ObservableProperty] private PowiatGeoportalEntry? _selectedPortal;
    [ObservableProperty] private PowiatMapLayerInfo? _selectedMapLayer;
    [ObservableProperty] private string _connectSummary = "Podkład mapowy: brak połączenia WMS/WMTS";
    [ObservableProperty] private string _sessionSummary = "Sesja trybu chronionego: nieaktywna";
    [ObservableProperty] private string _portalGeodetySummary = "Portal Geodety: —";
    [ObservableProperty] private string _robotySummary = "Brak robót — dodaj pierwszą.";
    [ObservableProperty] private bool _isProtectedSessionActive;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _showMapBackdropPanel;

    [ObservableProperty] private string _credUsername = "";
    [ObservableProperty] private string _credPassword = "";
    [ObservableProperty] private string _credApiKey = "";

    [ObservableProperty] private string _editId = "";
    [ObservableProperty] private string _editName = "";
    [ObservableProperty] private string _editTeryt = "";
    [ObservableProperty] private string _editWoj = "";
    [ObservableProperty] private string _editCity = "";
    [ObservableProperty] private string _editPortalUrl = "";
    [ObservableProperty] private string _editPortalGeodetyUrl = "";
    [ObservableProperty] private string _editWfs = "";
    [ObservableProperty] private string _editWms = "";
    [ObservableProperty] private string _editWmts = "";
    [ObservableProperty] private string _editTypeNames = "dzialki";
    [ObservableProperty] private string _editDefaultWmsLayers = "";
    [ObservableProperty] private string _editRareOperatyApi = "";
    [ObservableProperty] private string _editRareZgloszenieApi = "";
    [ObservableProperty] private string _selectedAuthModeLabel = "Login / hasło";
    [ObservableProperty] private bool _editRequiresProtected = true;

    [ObservableProperty] private string _bboxMinX = "500000";
    [ObservableProperty] private string _bboxMinY = "200000";
    [ObservableProperty] private string _bboxMaxX = "501000";
    [ObservableProperty] private string _bboxMaxY = "201000";
    [ObservableProperty] private string _gmlTypeNames = "";
    [ObservableProperty] private string _workNoticeNumber = "";
    [ObservableProperty] private string _robotaTytul = "";
    [ObservableProperty] private string _zgloszenieObiekt = "";
    [ObservableProperty] private string _zgloszenieZakres = "Zgłoszenie / zmiana obszaru prac geodezyjnych";
    [ObservableProperty] private string _zgloszenieWykonawca = "";
    [ObservableProperty] private string _zgloszenieWkt = "";
    [ObservableProperty] private string _zgloszenieUwagi = "";
    [ObservableProperty] private string _selectedRobotaStatusLabel = "Szkic";
    [ObservableProperty] private string _lastOutputPath = "";
    [ObservableProperty] private string _lastDifferentialHook = "";
    [ObservableProperty] private string _gmlDiffWorkflowHint =
        "Po pobraniu GML (WFS) użyj w module Rysowanie przycisków ΔGML↓ / ΔGML↑ — import/eksport różnicowy BDOT/GESUT/EGiB.";
    [ObservableProperty] private string _actionLog = "";
    [ObservableProperty] private bool _hasProject;
    [ObservableProperty] private bool _openPortalGeodetyOnPackage = true;

    public ObservableCollection<string> RobotaStatusOptions { get; } = new();

    public GeoportaleViewModel(string? projectPath = null)
    {
        _projectPath = projectPath ?? "";
        HasProject = !string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath);
        StatusFilterOptions.Clear();
        StatusFilterOptions.Add("Wszystkie statusy");
        foreach (RobotyStatus s in Enum.GetValues<RobotyStatus>())
            StatusFilterOptions.Add(WykonawcaRobota.StatusToPolish(s));
        RobotaStatusOptions.Clear();
        foreach (RobotyStatus s in Enum.GetValues<RobotyStatus>())
            RobotaStatusOptions.Add(WykonawcaRobota.StatusToPolish(s));
        ReloadCatalog();
        ReloadRoboty();
    }

    partial void OnRobotyFilterTextChanged(string value) => ReloadRoboty();
    partial void OnSelectedStatusFilterLabelChanged(string value) => ReloadRoboty();
    partial void OnFilterTextChanged(string value) => ReloadCatalog();

    partial void OnSelectedRobotaChanged(WykonawcaRobota? value)
    {
        if (value is null) return;
        RobotaTytul = value.Tytul;
        WorkNoticeNumber = value.NumerZgloszenia;
        ZgloszenieObiekt = value.Obiekt;
        ZgloszenieZakres = string.IsNullOrWhiteSpace(value.ZakresPrac)
            ? ZgloszenieZakres
            : value.ZakresPrac;
        ZgloszenieWykonawca = value.Wykonawca;
        ZgloszenieWkt = value.BboxOrPolygonWkt;
        ZgloszenieUwagi = value.Uwagi;
        SelectedRobotaStatusLabel = value.StatusLabel;
        LastOutputPath = value.LastPackagePath
                         ?? value.LastMaterialsGuidePath
                         ?? value.LastGmlPath
                         ?? "";
        LastDifferentialHook = value.DifferentialGmlHookHint ?? "";
        if (!string.IsNullOrWhiteSpace(value.PortalId))
        {
            var portal = PortalItems.FirstOrDefault(p =>
                             p.Id.Equals(value.PortalId, StringComparison.OrdinalIgnoreCase))
                         ?? PowiatGeoportalCatalog.Find(value.PortalId);
            if (portal is not null && (SelectedPortal is null
                                       || !SelectedPortal.Id.Equals(portal.Id, StringComparison.OrdinalIgnoreCase)))
                SelectedPortal = portal;
        }
        RefreshRobotySummary();
    }

    partial void OnSelectedPortalChanged(PowiatGeoportalEntry? value)
    {
        if (value is null) return;
        FillEditFrom(value);
        LoadCredentials(value.Id);
        GmlTypeNames = value.DefaultWfsTypeNames;
        IsProtectedSessionActive = PowiatProtectedSessionService.IsActiveFor(value.Id);
        RefreshSessionSummary();
        RefreshPortalGeodetySummary(value);
        ConnectSummary = "Powiat: " + value.Name
                         + (string.IsNullOrWhiteSpace(value.Notes) ? "" : " — " + value.Notes);
        DiscoveredMapLayers.Clear();
        DiscoveredTypeNames.Clear();
        SelectedMapLayer = null;
    }

    [RelayCommand]
    private void ReloadRoboty()
    {
        RobotyStatus? st = ParseStatusFilter(SelectedStatusFilterLabel);
        string? portalId = null;
        RobotyItems.Clear();
        foreach (var r in WykonawcaRobotyStore.Search(RobotyFilterText, st, portalId, ProjectPathOrNull()))
            RobotyItems.Add(r);
        RefreshRobotySummary();
        StatusText = $"Roboty: {RobotyItems.Count} · filtr={(string.IsNullOrWhiteSpace(RobotyFilterText) ? "—" : RobotyFilterText)}"
                     + $" · status={SelectedStatusFilterLabel}";
    }

    [RelayCommand]
    private void ReloadCatalog()
    {
        PowiatGeoportalCatalog.ReloadUserCatalog();
        PortalItems.Clear();
        foreach (var e in PowiatGeoportalCatalog.Search(FilterText))
            PortalItems.Add(e);
    }

    [RelayCommand]
    private void AddRobota()
    {
        if (SelectedPortal is null)
        {
            StatusText = "Wybierz powiat / Portal Geodety z katalogu, potem dodaj robotę.";
            return;
        }
        var r = new WykonawcaRobota
        {
            Tytul = string.IsNullOrWhiteSpace(RobotaTytul)
                ? (string.IsNullOrWhiteSpace(ZgloszenieObiekt) ? "Nowa robota" : ZgloszenieObiekt.Trim())
                : RobotaTytul.Trim(),
            NumerZgloszenia = WorkNoticeNumber?.Trim() ?? "",
            PortalId = SelectedPortal.Id,
            PortalName = SelectedPortal.Name,
            TerytPowiat = SelectedPortal.TerytPowiat,
            Status = RobotyStatus.Szkic,
            Obiekt = ZgloszenieObiekt?.Trim() ?? "",
            ZakresPrac = ZgloszenieZakres?.Trim() ?? "",
            Wykonawca = ZgloszenieWykonawca?.Trim() ?? "",
            BboxOrPolygonWkt = ResolveWkt(),
            Uwagi = ZgloszenieUwagi?.Trim() ?? ""
        };
        var saved = WykonawcaRobotyStore.Upsert(r, ProjectPathOrNull());
        ReloadRoboty();
        SelectedRobota = RobotyItems.FirstOrDefault(x => x.Id == saved.Id);
        StatusText = $"Dodano robotę: {saved}";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void SaveRobota()
    {
        if (SelectedRobota is null)
        {
            StatusText = "Wybierz robotę z listy lub dodaj nową.";
            return;
        }
        if (SelectedPortal is null)
        {
            StatusText = "Wybierz portal powiatowy powiązany z robotą.";
            return;
        }
        SelectedRobota.Tytul = string.IsNullOrWhiteSpace(RobotaTytul)
            ? SelectedRobota.Tytul
            : RobotaTytul.Trim();
        SelectedRobota.NumerZgloszenia = WorkNoticeNumber?.Trim() ?? "";
        SelectedRobota.PortalId = SelectedPortal.Id;
        SelectedRobota.PortalName = SelectedPortal.Name;
        SelectedRobota.TerytPowiat = SelectedPortal.TerytPowiat;
        SelectedRobota.Obiekt = ZgloszenieObiekt?.Trim() ?? "";
        SelectedRobota.ZakresPrac = ZgloszenieZakres?.Trim() ?? "";
        SelectedRobota.Wykonawca = ZgloszenieWykonawca?.Trim() ?? "";
        SelectedRobota.BboxOrPolygonWkt = ResolveWkt();
        SelectedRobota.Uwagi = ZgloszenieUwagi?.Trim() ?? "";
        SelectedRobota.Status = ParseStatusLabel(SelectedRobotaStatusLabel) ?? SelectedRobota.Status;
        var saved = WykonawcaRobotyStore.Upsert(SelectedRobota, ProjectPathOrNull());
        ReloadRoboty();
        SelectedRobota = RobotyItems.FirstOrDefault(x => x.Id == saved.Id);
        StatusText = $"Zapisano robotę: {saved}";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void RemoveRobota()
    {
        if (SelectedRobota is null)
        {
            StatusText = "Wybierz robotę do usunięcia.";
            return;
        }
        string id = SelectedRobota.Id;
        string label = SelectedRobota.ToString();
        if (!WykonawcaRobotyStore.Remove(id, ProjectPathOrNull()))
        {
            StatusText = "Nie usunięto roboty.";
            return;
        }
        SelectedRobota = null;
        ReloadRoboty();
        StatusText = "Usunięto: " + label;
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void ApplyRobotaStatus()
    {
        if (SelectedRobota is null)
        {
            StatusText = "Wybierz robotę.";
            return;
        }
        var st = ParseStatusLabel(SelectedRobotaStatusLabel);
        if (st is null)
        {
            StatusText = "Nieznany status.";
            return;
        }
        var saved = WykonawcaRobotyStore.SetStatus(SelectedRobota.Id, st.Value, ProjectPathOrNull());
        ReloadRoboty();
        SelectedRobota = RobotyItems.FirstOrDefault(x => x.Id == saved.Id);
        StatusText = $"Status → {saved.StatusLabel}: {saved}";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private void SaveCredentials()
    {
        if (SelectedPortal is null)
        {
            StatusText = "Wybierz portal, aby zapisać poświadczenia.";
            return;
        }
        PowiatGeoportalCredentialStore.Save(new PowiatPortalCredential
        {
            PortalId = SelectedPortal.Id,
            Username = CredUsername?.Trim() ?? "",
            PasswordOrToken = CredPassword ?? "",
            ApiKey = CredApiKey?.Trim() ?? ""
        });
        StatusText = "Poświadczenia lokalne zapisane (WMS chronione / wskazówka loginu Portalu Geodety).";
    }

    [RelayCommand]
    private void SaveUserPortal()
    {
        if (string.IsNullOrWhiteSpace(EditId) || string.IsNullOrWhiteSpace(EditName))
        {
            StatusText = "Id i nazwa portalu są wymagane.";
            return;
        }
        var entry = new PowiatGeoportalEntry
        {
            Id = EditId.Trim(),
            Name = EditName.Trim(),
            TerytPowiat = EditTeryt?.Trim() ?? "",
            Wojewodztwo = EditWoj?.Trim() ?? "",
            City = EditCity?.Trim() ?? "",
            PortalUrl = EditPortalUrl?.Trim() ?? "",
            PortalGeodetyUrl = EditPortalGeodetyUrl?.Trim() ?? "",
            PortalGeodetyVendor = PortalGeodetyService.DetectVendor(EditPortalGeodetyUrl),
            WfsEndpoint = EditWfs?.Trim() ?? "",
            WmsEndpoint = EditWms?.Trim() ?? "",
            WmtsEndpoint = EditWmts?.Trim() ?? "",
            DefaultWfsTypeNames = string.IsNullOrWhiteSpace(EditTypeNames) ? "dzialki" : EditTypeNames.Trim(),
            DefaultWmsLayers = EditDefaultWmsLayers?.Trim() ?? "",
            Crs = "EPSG:2180",
            AuthMode = ParseAuthMode(SelectedAuthModeLabel),
            RequiresProtectedMode = EditRequiresProtected,
            SupportsGmlDownload = true,
            SupportsOperatyLive = !string.IsNullOrWhiteSpace(EditRareOperatyApi),
            SupportsZgloszenieLive = !string.IsNullOrWhiteSpace(EditRareZgloszenieApi),
            OperatyApiUrl = string.IsNullOrWhiteSpace(EditRareOperatyApi) ? null : EditRareOperatyApi.Trim(),
            ZgloszenieApiUrl = string.IsNullOrWhiteSpace(EditRareZgloszenieApi) ? null : EditRareZgloszenieApi.Trim(),
            Notes = "Wpis użytkownika",
            IsUserDefined = true
        };
        PowiatGeoportalCatalog.SaveUserEntry(entry);
        ReloadCatalog();
        SelectedPortal = PortalItems.FirstOrDefault(p => p.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase));
        StatusText = $"Zapisano portal użytkownika: {entry.Name}";
    }

    [RelayCommand]
    private void RemoveUserPortal()
    {
        if (SelectedPortal is null || !SelectedPortal.IsUserDefined)
        {
            StatusText = "Można usunąć tylko wpisy użytkownika (nie wbudowane).";
            return;
        }
        string id = SelectedPortal.Id;
        if (PowiatGeoportalCatalog.RemoveUserEntry(id))
        {
            SelectedPortal = null;
            ReloadCatalog();
            StatusText = $"Usunięto wpis użytkownika: {id}";
        }
    }

    [RelayCommand]
    private async Task ConnectAsync()
    {
        if (SelectedPortal is null)
        {
            StatusText = "Wybierz geoportal z katalogu.";
            return;
        }
        IsBusy = true;
        StatusText = "Discover podkładu WMS/WMTS (+ WFS / Portal Geodety)…";
        try
        {
            SaveCredentialsIfFilled();
            PowiatConnectResult result = await PowiatGeoportalClient
                .ConnectAndDiscoverAsync(SelectedPortal).ConfigureAwait(true);
            ConnectSummary = result.Message;
            DiscoveredTypeNames.Clear();
            foreach (string t in result.WfsTypeNames)
                DiscoveredTypeNames.Add(t);
            DiscoveredMapLayers.Clear();
            foreach (var layer in result.MapLayers)
                DiscoveredMapLayers.Add(layer);
            SelectedMapLayer = DiscoveredMapLayers.FirstOrDefault();
            if (result.WfsTypeNames.Count > 0 && string.IsNullOrWhiteSpace(GmlTypeNames))
                GmlTypeNames = string.Join(",", result.WfsTypeNames.Take(3));
            PortalGeodetySummary = result.PortalGeodetyProbeMessage
                                   ?? (string.IsNullOrWhiteSpace(SelectedPortal.PortalGeodetyUrl)
                                       ? "Portal Geodety: brak URL"
                                       : "Portal Geodety: " + SelectedPortal.PortalGeodetyUrl);
            StatusText = result.Success
                ? $"OK · {result.Status}: {result.Message}"
                : $"Błąd · {result.Status}: {result.Message}";
            AppendLog(StatusText);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void AddSelectedLayerToDrawing()
    {
        if (SelectedPortal is null || SelectedMapLayer is null)
        {
            StatusText = "Wybierz portal i warstwę WMS/WMTS (sekcja podkładu) po Połącz.";
            return;
        }
        PowiatActionResult result = PowiatGeoportalClient.ApplyMapLayerToDrawing(
            _projectPath, SelectedPortal, SelectedMapLayer);
        ApplyActionResult(result);
    }

    [RelayCommand]
    private void StartProtectedSession()
    {
        if (SelectedPortal is null)
        {
            StatusText = "Wybierz powiat / portal.";
            return;
        }
        SaveCredentialsIfFilled();
        var session = PowiatProtectedSessionService.Start(SelectedPortal);
        IsProtectedSessionActive = session.IsActive;
        RefreshSessionSummary();
        StatusText = session.StatusMessage;
        AppendLog(session.StatusMessage);
    }

    [RelayCommand]
    private void EndProtectedSession()
    {
        PowiatProtectedSessionService.End();
        IsProtectedSessionActive = false;
        RefreshSessionSummary();
        StatusText = "Sesja trybu chronionego zakończona.";
        AppendLog(StatusText);
    }

    [RelayCommand]
    private async Task DownloadGmlAsync()
    {
        if (SelectedPortal is null) { StatusText = "Wybierz portal."; return; }
        if (!TryParseBbox(out double minX, out double minY, out double maxX, out double maxY))
        {
            StatusText = "BBOX: podaj poprawne liczby (PL-2000 / EPSG:2180).";
            return;
        }
        IsBusy = true;
        try
        {
            string? outDir = ResolveProjectOutDir("geoportale_gml");
            PowiatActionResult result = await PowiatGeoportalClient.DownloadGmlAsync(
                SelectedPortal, minX, minY, maxX, maxY,
                string.IsNullOrWhiteSpace(GmlTypeNames) ? null : GmlTypeNames,
                outDir).ConfigureAwait(true);
            ApplyActionResult(result);
            if (result.Success && SelectedRobota is not null)
            {
                string robId = SelectedRobota.Id;
                SelectedRobota.LastGmlPath = result.OutputPath;
                SelectedRobota.DifferentialGmlHookHint = result.DifferentialGmlHookHint;
                if (SelectedRobota.Status is RobotyStatus.Przyjeta
                    or RobotyStatus.MaterialyDostepne
                    or RobotyStatus.PaczkaPrzygotowana
                    or RobotyStatus.OczekujacaWPortalu)
                    SelectedRobota.Status = RobotyStatus.GmlWToku;
                SelectedRobotaStatusLabel = SelectedRobota.StatusLabel;
                WykonawcaRobotyStore.Upsert(SelectedRobota, ProjectPathOrNull());
                ReloadRoboty();
                SelectedRobota = RobotyItems.FirstOrDefault(x =>
                    x.Id.Equals(robId, StringComparison.OrdinalIgnoreCase));
            }
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private async Task DownloadOperatyAsync()
    {
        if (SelectedPortal is null) { StatusText = "Wybierz portal."; return; }
        IsBusy = true;
        try
        {
            PersistFormFieldsOntoSelectedRobota();
            string? outDir = ResolveProjectOutDir("geoportale_operaty");
            PowiatActionResult result = await PowiatGeoportalClient.DownloadOperatPackageAsync(
                SelectedPortal, WorkNoticeNumber, outDir).ConfigureAwait(true);
            ApplyActionResult(result);
            if (result.Success && SelectedRobota is not null)
            {
                string robId = SelectedRobota.Id;
                SelectedRobota.LastMaterialsGuidePath = result.OutputPath;
                if (SelectedRobota.Status is RobotyStatus.Przyjeta
                    or RobotyStatus.OczekujacaWPortalu
                    or RobotyStatus.PaczkaPrzygotowana)
                    SelectedRobota.Status = RobotyStatus.MaterialyDostepne;
                SelectedRobotaStatusLabel = SelectedRobota.StatusLabel;
                WykonawcaRobotyStore.Upsert(SelectedRobota, ProjectPathOrNull());
                ReloadRoboty();
                SelectedRobota = RobotyItems.FirstOrDefault(x =>
                    x.Id.Equals(robId, StringComparison.OrdinalIgnoreCase));
            }
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void OpenPortalGeodety()
    {
        if (SelectedPortal is null) { StatusText = "Wybierz portal."; return; }
        PowiatActionResult result = PortalGeodetyService.OpenInBrowser(SelectedPortal);
        ApplyActionResult(result);
        if (result.Success && SelectedRobota is not null
            && SelectedRobota.Status is RobotyStatus.Szkic or RobotyStatus.PaczkaPrzygotowana)
        {
            string robId = SelectedRobota.Id;
            SelectedRobota.Status = RobotyStatus.OczekujacaWPortalu;
            SelectedRobotaStatusLabel = SelectedRobota.StatusLabel;
            WykonawcaRobotyStore.Upsert(SelectedRobota, ProjectPathOrNull());
            ReloadRoboty();
            SelectedRobota = RobotyItems.FirstOrDefault(x =>
                x.Id.Equals(robId, StringComparison.OrdinalIgnoreCase));
        }
    }

    [RelayCommand]
    private async Task SubmitZgloszenieAsync()
    {
        if (SelectedPortal is null) { StatusText = "Wybierz portal."; return; }
        IsBusy = true;
        try
        {
            PersistFormFieldsOntoSelectedRobota();
            var draft = new ZgloszenieZmianyObszaruDraft
            {
                NumerZgloszenia = WorkNoticeNumber?.Trim() ?? "",
                Obiekt = ZgloszenieObiekt?.Trim() ?? "",
                ZakresPrac = ZgloszenieZakres?.Trim() ?? "",
                BboxOrPolygonWkt = ResolveWkt(),
                Wykonawca = ZgloszenieWykonawca?.Trim() ?? "",
                Uwagi = ZgloszenieUwagi?.Trim() ?? ""
            };
            string? outDir = ResolveProjectOutDir("geoportale_zgloszenia");
            PowiatActionResult result = await PowiatGeoportalClient
                .SubmitZgloszenieZmianyObszaruAsync(
                    SelectedPortal, draft, outDir, openPortalGeodety: OpenPortalGeodetyOnPackage)
                .ConfigureAwait(true);
            ApplyActionResult(result);
            if (result.Success)
            {
                if (SelectedRobota is null)
                    AddRobota();
                if (SelectedRobota is not null)
                {
                    string robId = SelectedRobota.Id;
                    SelectedRobota.LastPackagePath = result.OutputPath;
                    SelectedRobota.Status = OpenPortalGeodetyOnPackage
                        ? RobotyStatus.OczekujacaWPortalu
                        : RobotyStatus.PaczkaPrzygotowana;
                    SelectedRobotaStatusLabel = SelectedRobota.StatusLabel;
                    WykonawcaRobotyStore.Upsert(SelectedRobota, ProjectPathOrNull());
                    ReloadRoboty();
                    SelectedRobota = RobotyItems.FirstOrDefault(x =>
                        x.Id.Equals(robId, StringComparison.OrdinalIgnoreCase));
                }
            }
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void ToggleMapBackdropPanel()
    {
        ShowMapBackdropPanel = !ShowMapBackdropPanel;
        StatusText = ShowMapBackdropPanel
            ? "Pokazano sekcję podkładu WMS/WMTS (drugorzędną)."
            : "Ukryto podkład WMS/WMTS — wróć do panelu robót.";
    }

    [RelayCommand]
    private void ShowGmlDiffHint()
    {
        StatusText = GmlDiffWorkflowHint;
        AppendLog(GmlDiffWorkflowHint);
        if (!string.IsNullOrWhiteSpace(LastDifferentialHook))
            AppendLog("Hook: " + LastDifferentialHook);
    }

    private void PersistFormFieldsOntoSelectedRobota()
    {
        if (SelectedRobota is null || SelectedPortal is null) return;
        SelectedRobota.Tytul = string.IsNullOrWhiteSpace(RobotaTytul) ? SelectedRobota.Tytul : RobotaTytul.Trim();
        SelectedRobota.NumerZgloszenia = WorkNoticeNumber?.Trim() ?? "";
        SelectedRobota.PortalId = SelectedPortal.Id;
        SelectedRobota.PortalName = SelectedPortal.Name;
        SelectedRobota.TerytPowiat = SelectedPortal.TerytPowiat;
        SelectedRobota.Obiekt = ZgloszenieObiekt?.Trim() ?? "";
        SelectedRobota.ZakresPrac = ZgloszenieZakres?.Trim() ?? "";
        SelectedRobota.Wykonawca = ZgloszenieWykonawca?.Trim() ?? "";
        SelectedRobota.BboxOrPolygonWkt = ResolveWkt();
        SelectedRobota.Uwagi = ZgloszenieUwagi?.Trim() ?? "";
        WykonawcaRobotyStore.Upsert(SelectedRobota, ProjectPathOrNull());
    }

    private void ApplyActionResult(PowiatActionResult result)
    {
        LastOutputPath = result.OutputPath ?? "";
        LastDifferentialHook = result.DifferentialGmlHookHint ?? "";
        string tag = result.Channel?.ToString()
                     ?? (result.IsStub ? "STUB" : "OK");
        StatusText = $"[{tag}] {result.Message}"
                     + (string.IsNullOrEmpty(LastOutputPath) ? "" : $" → {LastOutputPath}");
        AppendLog(StatusText);
        if (!string.IsNullOrEmpty(LastDifferentialHook))
            AppendLog("Hook GML różnicowy: " + LastDifferentialHook);
    }

    private void AppendLog(string line)
    {
        string stamp = DateTime.Now.ToString("HH:mm:ss");
        ActionLog = string.IsNullOrWhiteSpace(ActionLog)
            ? $"[{stamp}] {line}"
            : $"[{stamp}] {line}\n{ActionLog}";
        if (ActionLog.Length > 4000)
            ActionLog = ActionLog[..4000] + "…";
    }

    private void RefreshSessionSummary()
    {
        var s = PowiatProtectedSessionService.Current;
        if (s is { IsActive: true })
        {
            SessionSummary =
                $"Sesja chroniona: {s.PortalName} · od {s.StartedAt:HH:mm} · do {(s.ExpiresAt?.ToString("HH:mm") ?? "—")} · auth={(s.AuthConfigured ? "OK" : "brak")}";
            IsProtectedSessionActive = true;
        }
        else
        {
            SessionSummary = "Sesja trybu chronionego: nieaktywna";
            IsProtectedSessionActive = false;
        }
    }

    private void RefreshPortalGeodetySummary(PowiatGeoportalEntry e)
    {
        if (string.IsNullOrWhiteSpace(e.PortalGeodetyUrl))
        {
            PortalGeodetySummary = "Portal Geodety: brak URL — uzupełnij (np. …/e-uslugi/portal-geodety). WMS nie składa zgłoszeń.";
            return;
        }
        var vendor = e.PortalGeodetyVendor != PortalGeodetyVendor.Unknown
            ? e.PortalGeodetyVendor
            : PortalGeodetyService.DetectVendor(e.PortalGeodetyUrl);
        PortalGeodetySummary = $"Portal Geodety ({vendor}): {e.PortalGeodetyUrl}";
    }

    private void RefreshRobotySummary()
    {
        if (RobotyItems.Count == 0)
        {
            RobotySummary = "Brak robót — dodaj pierwszą (powiat + tytuł / obiekt).";
            return;
        }
        var groups = RobotyItems.GroupBy(r => r.StatusLabel)
            .Select(g => $"{g.Key}: {g.Count()}")
            .ToList();
        string sel = SelectedRobota is null ? "brak zaznaczenia" : SelectedRobota.ToString();
        RobotySummary = $"Łącznie {RobotyItems.Count} · {string.Join(" · ", groups)} · wybrane: {sel}";
    }

    private void FillEditFrom(PowiatGeoportalEntry e)
    {
        EditId = e.Id;
        EditName = e.Name;
        EditTeryt = e.TerytPowiat;
        EditWoj = e.Wojewodztwo;
        EditCity = e.City;
        EditPortalUrl = e.PortalUrl;
        EditPortalGeodetyUrl = e.PortalGeodetyUrl;
        EditWfs = e.WfsEndpoint;
        EditWms = e.WmsEndpoint;
        EditWmts = e.WmtsEndpoint;
        EditTypeNames = e.DefaultWfsTypeNames;
        EditDefaultWmsLayers = e.DefaultWmsLayers;
        EditRareOperatyApi = e.OperatyApiUrl ?? "";
        EditRareZgloszenieApi = e.ZgloszenieApiUrl ?? "";
        EditRequiresProtected = e.RequiresProtectedMode;
        SelectedAuthModeLabel = e.AuthMode switch
        {
            PowiatAuthMode.None => "Brak",
            PowiatAuthMode.ApiKey => "Klucz API",
            _ => "Login / hasło"
        };
    }

    private void LoadCredentials(string portalId)
    {
        var c = PowiatGeoportalCredentialStore.Get(portalId);
        CredUsername = c.Username;
        CredPassword = c.PasswordOrToken;
        CredApiKey = c.ApiKey;
    }

    private void SaveCredentialsIfFilled()
    {
        if (SelectedPortal is null) return;
        if (string.IsNullOrWhiteSpace(CredUsername)
            && string.IsNullOrWhiteSpace(CredPassword)
            && string.IsNullOrWhiteSpace(CredApiKey))
            return;
        PowiatGeoportalCredentialStore.Save(new PowiatPortalCredential
        {
            PortalId = SelectedPortal.Id,
            Username = CredUsername?.Trim() ?? "",
            PasswordOrToken = CredPassword ?? "",
            ApiKey = CredApiKey?.Trim() ?? ""
        });
    }

    private string ResolveWkt()
    {
        if (!string.IsNullOrWhiteSpace(ZgloszenieWkt))
            return ZgloszenieWkt.Trim();
        return $"BBOX({BboxMinX} {BboxMinY},{BboxMaxX} {BboxMaxY})";
    }

    private bool TryParseBbox(out double minX, out double minY, out double maxX, out double maxY)
    {
        minX = minY = maxX = maxY = 0;
        return double.TryParse(BboxMinX.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out minX)
               && double.TryParse(BboxMinY.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out minY)
               && double.TryParse(BboxMaxX.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out maxX)
               && double.TryParse(BboxMaxY.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out maxY)
               && maxX > minX && maxY > minY;
    }

    private string? ResolveProjectOutDir(string sub)
    {
        if (!HasProject) return null;
        string root = Path.Combine(Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath(),
            Path.GetFileNameWithoutExtension(_projectPath) + "_data", "geoportale", sub);
        Directory.CreateDirectory(root);
        return root;
    }

    private string? ProjectPathOrNull() => HasProject ? _projectPath : null;

    private static RobotyStatus? ParseStatusFilter(string? label)
    {
        if (string.IsNullOrWhiteSpace(label) || label.StartsWith("Wszystkie", StringComparison.OrdinalIgnoreCase))
            return null;
        return ParseStatusLabel(label);
    }

    private static RobotyStatus? ParseStatusLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        foreach (RobotyStatus s in Enum.GetValues<RobotyStatus>())
        {
            if (WykonawcaRobota.StatusToPolish(s).Equals(label, StringComparison.OrdinalIgnoreCase))
                return s;
        }
        return null;
    }

    private static PowiatAuthMode ParseAuthMode(string? label) => label switch
    {
        "Brak" => PowiatAuthMode.None,
        "Klucz API" => PowiatAuthMode.ApiKey,
        _ => PowiatAuthMode.BasicLogin
    };
}
