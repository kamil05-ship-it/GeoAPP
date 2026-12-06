using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Threading;
using GeoAPP.Models;
using GeoAPP.Services;

namespace GeoAPP.ViewModels;

public partial class MenuGlowneViewModel : ViewModelBase
{
    private readonly record struct ParsedWindowResolution(double Width, double Height);

    private static readonly string[] WindowResolutionPresets =
    [
        "640 x 480",
        "1024 x 768",
        "1200 x 800",
        "1280 x 720",
        "1280 x 800",
        "1366 x 768",
        "1600 x 900",
        "1920 x 1080",
        "2560 x 1440"
    ];

    private readonly AppSettings _settings;
    private readonly DispatcherTimer _settingsSaveTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(400)
    };

    public Action<string>? OnProjectStarted { get; set; }
public Action? OnMenuClosed { get; set; }
    public Action<bool>? OnFullScreenChanged { get; set; }
public Action<double, double>? OnWindowResolutionChanged { get; set; }
    public Action<string>? OnMonitorChanged { get; set; }
public ObservableCollection<string> WindowResolutionOptions { get; } = new(WindowResolutionPresets);
    public ObservableCollection<MonitorOption> MonitorOptions { get; } = new();
private static readonly string[] LanguageKeys = ["Polski", "English"];
public IReadOnlyList<string> LanguageOptions => LanguageKeys.Select(LocalizationService.Translate).ToArray();
public IReadOnlyList<string> DecimalSeparatorOptions { get; } = [",", "."];

private string _selectedLanguage = "Polski";
public string SelectedLanguage
{
    get => LocalizationService.Translate(_selectedLanguage);
    set
    {
        string key = LanguageKeys.FirstOrDefault(language =>
            language == value || LocalizationService.Translate(language) == value) ?? "";
        if (key.Length == 0 || !SetProperty(ref _selectedLanguage, key)) return;

        _settings.LanguageCode = key == "Polski" ? "pl-PL" : "en-US";
        _settings.DecimalSeparator = key == "Polski" ? "," : ".";
        SetProperty(ref _selectedDecimalSeparator, _settings.DecimalSeparator, nameof(SelectedDecimalSeparator));
        ConfigureLanguage();
    }
}

private string _selectedDecimalSeparator = ",";
public string SelectedDecimalSeparator
{
    get => _selectedDecimalSeparator;
    set
    {
        if (value is not ("," or ".") || !SetProperty(ref _selectedDecimalSeparator, value)) return;

        _settings.DecimalSeparator = value;
        ConfigureLanguage();
    }
}

private void ConfigureLanguage()
{
    try
    {
        LocalizationService.Configure(_settings.LanguageCode, _settings.DecimalSeparator);
        QueueSettingsSave();
    }
    catch (IOException ex)
    {
        SettingsStatus = $"Nie udało się wczytać pliku językowego: {ex.Message}";
    }
    catch (UnauthorizedAccessException ex)
    {
        SettingsStatus = $"Brak uprawnień do odczytu pliku językowego: {ex.Message}";
    }
    catch (JsonException ex)
    {
        SettingsStatus = $"Plik językowy jest nieprawidłowy: {ex.Message}";
    }
    catch (InvalidDataException ex)
    {
        SettingsStatus = ex.Message;
    }
}

public void RefreshLocalizationOptions()
{
    OnPropertyChanged(nameof(LanguageOptions));
    OnPropertyChanged(nameof(SelectedLanguage));
}

public double WindowWidth => _settings.WindowWidth;
public double WindowHeight => _settings.WindowHeight;

private string _windowResolution = "1024 x 768";
public string WindowResolution
{
    get => _windowResolution;
    set => SelectWindowResolution(value);
}

public void SelectWindowResolution(string? value)
{
    if (!TryParseResolution(value, out var resolution)) return;

    SetProperty(ref _windowResolution, value!);
    _settings.WindowWidth = resolution.Width;
    _settings.WindowHeight = resolution.Height;

    if (_settings.IsFullScreen)
    {
        _settings.IsFullScreen = false;
        OnPropertyChanged(nameof(IsFullScreen));
        OnFullScreenChanged?.Invoke(false);
    }

    OnWindowResolutionChanged?.Invoke(resolution.Width, resolution.Height);
    QueueSettingsSave();
}

    private string _selectedMonitorId = "";
    public string SelectedMonitorId
    {
        get => _selectedMonitorId;
        set
        {
            if (string.IsNullOrWhiteSpace(value) ||
                !MonitorOptions.Any(monitor => monitor.Id == value) ||
                !SetProperty(ref _selectedMonitorId, value))
            {
                return;
            }

            _settings.SelectedMonitorId = value;
            OnMonitorChanged?.Invoke(value);
            QueueSettingsSave();
        }
    }

    public void UpdateMonitors(IEnumerable<MonitorOption> monitors)
    {
        MonitorOptions.Clear();
        foreach (var monitor in monitors)
        {
            MonitorOptions.Add(monitor);
        }

        if (MonitorOptions.Count == 0) return;

        string monitorId = MonitorOptions.Any(monitor => monitor.Id == _settings.SelectedMonitorId)
            ? _settings.SelectedMonitorId
            : MonitorOptions.FirstOrDefault(monitor => monitor.IsPrimary)?.Id ?? MonitorOptions[0].Id;

        if (_selectedMonitorId == monitorId)
        {
            OnMonitorChanged?.Invoke(monitorId);
            return;
        }

        SelectedMonitorId = monitorId;
    }

    public void SelectMonitorFromWindow(string monitorId)
    {
        if (!MonitorOptions.Any(monitor => monitor.Id == monitorId) ||
            !SetProperty(ref _selectedMonitorId, monitorId, nameof(SelectedMonitorId)))
        {
            return;
        }

        _settings.SelectedMonitorId = monitorId;
        QueueSettingsSave();
    }

    private static bool TryParseResolution(string? value, out ParsedWindowResolution resolution)
    {
        resolution = default;
        if (string.IsNullOrWhiteSpace(value)) return false;

        string[] dimensions = value.Split('x', StringSplitOptions.TrimEntries);
        if (dimensions.Length != 2 ||
            !double.TryParse(dimensions[0], System.Globalization.CultureInfo.InvariantCulture, out double width) ||
            !double.TryParse(dimensions[1], System.Globalization.CultureInfo.InvariantCulture, out double height))
        {
            return false;
        }

        resolution = new ParsedWindowResolution(width, height);
        return true;
    }

    public int CpuLimitPercent
    {
        get => _settings.CpuLimitPercent;
        set
        {
            int normalizedValue = Math.Clamp(value, 1, 100);
            if (_settings.CpuLimitPercent == normalizedValue) return;
            _settings.CpuLimitPercent = normalizedValue;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CpuLimitDescription));
            QueueSettingsSave();
        }
    }

    public string CpuLimitDescription =>
        CpuLimitPercent == 100 ? LocalizationService.Translate("Bez limitu") : $"{CpuLimitPercent}%";

    public int RamLimitGb
    {
        get => _settings.RamLimitGb;
        set
        {
            int normalizedValue = Math.Clamp(value, 0, RamLimitMaxGb);
            if (_settings.RamLimitGb == normalizedValue) return;
            _settings.RamLimitGb = normalizedValue;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RamLimitDescription));
            QueueSettingsSave();
        }
    }

    public int RamLimitMaxGb => Math.Max(1, (int)Math.Ceiling(
        GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1024d / 1024d / 1024d));

    public string RamLimitDescription =>
        RamLimitGb == 0 ? LocalizationService.Translate("Bez limitu") : $"{RamLimitGb} GB";

    public int GpuComputeLimitPercent
    {
        get => _settings.GpuComputeLimitPercent;
        set
        {
            int normalizedValue = Math.Clamp(value, 0, 100);
            if (_settings.GpuComputeLimitPercent == normalizedValue) return;
            _settings.GpuComputeLimitPercent = normalizedValue;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GpuComputeLimitDescription));
            QueueSettingsSave();
        }
    }

    public string GpuComputeLimitDescription =>
        GpuComputeLimitPercent == 0
            ? LocalizationService.Translate("GPU compute wyłączony (CPU)")
            : GpuComputeLimitPercent == 100
                ? LocalizationService.Translate("Bez limitu")
                : $"{GpuComputeLimitPercent}%";

    public ObservableCollection<ComputeModeOption> ComputeBackendOptions { get; } = new()
    {
        new()
        {
            Id = "native",
            Label = "Natywny (OpenCL)",
            Description = "Domyślny: OpenCL na AMD APP / Qualcomm Adreno (Snapdragon Windows iGPU) / innych GPU z OpenCL. Zwycięzca A/B vs CPU/DX12 na RX 6700 XT."
        },
        new()
        {
            Id = "emu",
            Label = "Emulacja (DX12)",
            Description = "Przenośna ścieżka ComputeSharp DX12 (Adreno/AMD/Intel/NVIDIA; WARP gdy brak GPU). Fallback gdy OpenCL niedostępne."
        }
    };

    public ComputeModeOption? SelectedComputeBackend
    {
        get
        {
            string id = GeoAPP.Services.PointCloud.ComputeResourceBudget.NormalizeMode(_settings.ComputeBackend);
            return ComputeBackendOptions.FirstOrDefault(o => o.Id == id) ?? ComputeBackendOptions[0];
        }
        set
        {
            if (value is null) return;
            string id = GeoAPP.Services.PointCloud.ComputeResourceBudget.NormalizeMode(value.Id);
            if (_settings.ComputeBackend == id) return;
            _settings.ComputeBackend = id;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ComputeBackendHint));
            QueueSettingsSave();
        }
    }

    public string ComputeBackendHint =>
        SelectedComputeBackend?.Description
        ?? "Wybierz Natywny (OpenCL) lub Emulację (DX12).";

    /// <summary>Po detekcji karty: którą wersję HIP SDK zainstalować (opcjonalnie / ZLUDA).</summary>
    public string DetectedGpuHipHint =>
        GeoAPP.Services.PointCloud.PointCloudCompute.HipInstallAdvice.UserMessage
        + Environment.NewLine
        + GeoAPP.Services.Platform.PlatformCapabilities.UserFacingPlatformNote();

    public int GpuMaxFps
    {
        get => _settings.GpuMaxFps;
        set
        {
            int normalizedValue = Math.Clamp(value, 1, 500);
            if (_settings.GpuMaxFps == normalizedValue) return;
            _settings.GpuMaxFps = normalizedValue;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GpuFpsLimitDescription));
            QueueSettingsSave();
        }
    }

    public bool IsGpuFpsLimitEnabled
    {
        get => _settings.IsGpuFpsLimitEnabled;
        set
        {
            if (_settings.IsGpuFpsLimitEnabled == value) return;
            _settings.IsGpuFpsLimitEnabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsGpuFpsLimitDisabled));
            OnPropertyChanged(nameof(GpuFpsLimitDescription));
            QueueSettingsSave();
        }
    }

    public bool IsGpuFpsLimitDisabled
    {
        get => !IsGpuFpsLimitEnabled;
        set => IsGpuFpsLimitEnabled = !value;
    }

    public string GpuFpsLimitDescription =>
        IsGpuFpsLimitEnabled ? $"{GpuMaxFps} FPS" : LocalizationService.Translate("Bez limitu");

    public bool IsVSyncEnabled
    {
        get => _settings.IsVSyncEnabled;
        set
        {
            if (_settings.IsVSyncEnabled == value) return;
            _settings.IsVSyncEnabled = value;
            OnPropertyChanged();
            QueueSettingsSave();
        }
    }

    public bool IsFullScreen
    {
        get => _settings.IsFullScreen;
        set
        {
            if (_settings.IsFullScreen == value) return;
            _settings.IsFullScreen = value;
            OnPropertyChanged();
            OnFullScreenChanged?.Invoke(value);
            QueueSettingsSave();
        }
    }

    private string _settingsStatus = "";
    public string SettingsStatus
    {
        get => _settingsStatus;
        private set => SetProperty(ref _settingsStatus, value);
    }

    public void ZamknijMenu()
    {
        OnMenuClosed?.Invoke();
    }
  private string _appVersion = "Wersja Nieznana";
    public string AppVersion
    {
        get => _appVersion;
        set => SetProperty(ref _appVersion, value);
    }
    public string OpisProgramu => LocalizationService.Translate(
        "GeoAPP to profesjonalne oprogramowanie geodezyjne wspierające obliczenia, rysowanie CAD oraz analizę danych przestrzennych i modeli 3D. "
        + "Od 0.8.0: Windows ARM64 (Snapdragon) + iGPU (OpenCL Adreno / DX12) dla mapy, viewportu 3D i skanowania.");

    private string _changelog = "";
    public string Changelog
    {
        get => _changelog;
        set => SetProperty(ref _changelog, value);
    }
   private bool _pokazujeProjekty = true;
    public bool PokazujeProjekty 
    { 
        get => _pokazujeProjekty; 
        set => SetProperty(ref _pokazujeProjekty, value); 
    }
   

    private bool _pokazujeUstawienia = false;
    public bool PokazujeUstawienia 
    {
        get => _pokazujeUstawienia; 
        set => SetProperty(ref _pokazujeUstawienia, value);
    }

    private bool _pokazujeOProgramie = false;
    public bool PokazujeOProgramie 
    { 
        get => _pokazujeOProgramie; 
        set => SetProperty(ref _pokazujeOProgramie, value); 
    }

    public ObservableCollection<RecentProject> OstatnieProjekty { get; set; } = new();

    private string _projectStatus = "";
    public string ProjectStatus
    {
        get => _projectStatus;
        private set
        {
            value = LocalizationService.Translate(value);
            if (!SetProperty(ref _projectStatus, value)) return;
            OnPropertyChanged(nameof(HasProjectStatus));
        }
    }
    public bool HasProjectStatus => !string.IsNullOrEmpty(ProjectStatus);

    public void PokazStart()
    {
        PokazujeProjekty = true;
        PokazujeUstawienia = false;
        PokazujeOProgramie = false;
    }

    // Delegat wywołujący zapis w głównym oknie
    public Action? OnZapiszProjektRequested { get; set; }

    // Komenda podpięta pod nasz nowy przycisk
    public void ZapiszProjekt()
    {
        OnZapiszProjektRequested?.Invoke();
    }
    public void PokazUstawienia()
    {
        PokazujeProjekty = false;
        PokazujeUstawienia = true;
        PokazujeOProgramie = false;
    }

    public void PokazOProgramie()
    {
        PokazujeProjekty = false;
        PokazujeUstawienia = false;
        PokazujeOProgramie = true;
    }

// Dodaliśmy 'string' w środku na ścieżkę pliku: Action<Nazwa, Sciezka, Indeks>
// Dodaliśmy 'string' w środku na ścieżkę pliku: Action<Nazwa, Sciezka, Indeks>
    public Action<string, string, int>? OnProjectStartedWithModule { get; set; }

    public void OtworzIstniejacyProjekt(string sciezka)
    {
        try
        {
            ProjectData project = ProjectArchiveStore.Open(sciezka);
            string projectPath = Path.GetExtension(sciezka).Equals(".txt", StringComparison.OrdinalIgnoreCase)
                ? Path.ChangeExtension(sciezka, ".prj")
                : sciezka;
            string nazwa = project.State.Name;
            DodajDoOstatnich(nazwa, projectPath);
            ProjectStatus = "";
            OnProjectStartedWithModule?.Invoke(nazwa, projectPath, project.State.CurrentModuleIndex);
        }
        catch (Exception ex)
        {
            ProjectStatus = $"Nie udało się otworzyć projektu: {ex.Message}";
        }
    }

    public bool UtworzNowyProjektZPliku(string sciezka)
    {
        try
        {
            string projectPath = Path.GetExtension(sciezka).Equals(".prj", StringComparison.OrdinalIgnoreCase)
                ? sciezka
                : Path.ChangeExtension(sciezka, ".prj");
            string nazwa = Path.GetFileNameWithoutExtension(projectPath);
            ProjectArchiveStore.Create(projectPath, nazwa);
            DodajDoOstatnich(nazwa, projectPath);
            ProjectStatus = "";
            OnProjectStartedWithModule?.Invoke(nazwa, projectPath, 0);
            return true;
        }
        catch (Exception ex)
        {
            ProjectStatus = $"Nie udało się utworzyć projektu: {ex.Message}";
            return false;
        }
    }

    public void OtworzZListy(string sciezka)
    {
        OtworzIstniejacyProjekt(sciezka);
    }

    private void DodajDoOstatnich(string nazwa, string sciezka)
    {
        var istniejacyProjekt = OstatnieProjekty.FirstOrDefault(projekt => projekt.FilePath == sciezka);
        if (istniejacyProjekt != null)
        {
            OstatnieProjekty.Remove(istniejacyProjekt);
        }
        OstatnieProjekty.Insert(0, new RecentProject(nazwa, sciezka));

        // Limit do 13, bo 2 miejsca na siatce (max 15) zajmują przyciski Przeglądaj i Nowy
        if (OstatnieProjekty.Count > 13)
        {
            OstatnieProjekty.RemoveAt(OstatnieProjekty.Count - 1);
        }
    }
   public MenuGlowneViewModel()
    {
        _settingsSaveTimer.Tick += (_, _) =>
        {
            _settingsSaveTimer.Stop();
            SaveSettings();
        };
        _settings = SettingsManager.LoadSettings();
        _settings.LanguageCode = _settings.LanguageCode == "en-US" ? "en-US" : "pl-PL";
        _selectedLanguage = _settings.LanguageCode == "en-US" ? "English" : "Polski";
        _settings.DecimalSeparator = _settings.DecimalSeparator is "," or "."
            ? _settings.DecimalSeparator
            : _settings.LanguageCode == "pl-PL" ? "," : ".";
        _selectedDecimalSeparator = _settings.DecimalSeparator;
        try
        {
            LocalizationService.Configure(_settings.LanguageCode, _settings.DecimalSeparator);
        }
        catch (IOException ex)
        {
            SettingsStatus = $"Nie udało się wczytać pliku językowego: {ex.Message}";
        }
        catch (UnauthorizedAccessException ex)
        {
            SettingsStatus = $"Brak uprawnień do odczytu pliku językowego: {ex.Message}";
        }
        catch (JsonException ex)
        {
            SettingsStatus = $"Plik językowy jest nieprawidłowy: {ex.Message}";
        }
        catch (InvalidDataException ex)
        {
            SettingsStatus = ex.Message;
        }
        _settings.CpuLimitPercent = Math.Clamp(_settings.CpuLimitPercent, 1, 100);
        _settings.RamLimitGb = Math.Clamp(_settings.RamLimitGb, 0, RamLimitMaxGb);
        _settings.GpuComputeLimitPercent = Math.Clamp(_settings.GpuComputeLimitPercent, 0, 100);
        _settings.ComputeBackend = GeoAPP.Services.PointCloud.ComputeResourceBudget.NormalizeMode(_settings.ComputeBackend);
        _settings.GpuMaxFps = Math.Clamp(_settings.GpuMaxFps, 1, 500);
        try { GeoAPP.Services.PointCloud.ComputeResourceBudget.ApplyFromSettings(_settings); } catch { /* ignore */ }
        OnPropertyChanged(nameof(SelectedComputeBackend));
        OnPropertyChanged(nameof(ComputeBackendHint));
        _windowResolution = $"{_settings.WindowWidth:0} x {_settings.WindowHeight:0}";
        if (!WindowResolutionPresets.Contains(_windowResolution))
        {
            WindowResolutionOptions.Add(_windowResolution);
        }
        WczytajChangelog();
    }

    private void SaveSettings()
    {
        try
        {
            SettingsManager.SaveSettings(_settings);
            SettingsStatus = "Ustawienia zapisane";
        }
        catch (IOException ex)
        {
            SettingsStatus = $"Nie udało się zapisać ustawień: {ex.Message}";
        }
        catch (UnauthorizedAccessException ex)
        {
            SettingsStatus = $"Brak uprawnień do zapisu ustawień: {ex.Message}";
        }
    }

    private void QueueSettingsSave()
    {
        _settingsSaveTimer.Stop();
        _settingsSaveTimer.Start();
    }

    public void FlushSettings()
    {
        _settingsSaveTimer.Stop();
        SaveSettings();
    }

    private void WczytajChangelog()
    {
        // Wersja z assembly (csproj) — niezależnie od kolejności sekcji w Changelog.txt
        Version? asm = typeof(MenuGlowneViewModel).Assembly.GetName().Version;
        AppVersion = asm is null || asm.Major == 0 && asm.Minor == 0 && asm.Build == 0
            ? "Wersja nieznana"
            : $"Wersja {asm.Major}.{asm.Minor}.{asm.Build}";

        string sciezka = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Changelog.txt");
        if (File.Exists(sciezka))
        {
            // Pełna historia wersji (wszystkie nagłówki „Nowości w wersji …”) — źródło About
            Changelog = File.ReadAllText(sciezka).Trim();
            if (string.IsNullOrWhiteSpace(Changelog))
            {
                Changelog = "Plik Changelog.txt jest pusty.";
            }
        }
        else
        {
            Changelog = "Brak pliku Changelog.txt. Utwórz go w głównym folderze programu.";
        }
    }
}

public sealed record RecentProject(string Name, string FilePath);
public sealed record MonitorOption(string Id, string Name, bool IsPrimary);