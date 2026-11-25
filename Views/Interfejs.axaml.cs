using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GeoAPP.Services;
using GeoAPP.ViewModels;

namespace GeoAPP.Views;

public partial class Interfejs : Window
{
    private sealed record PendingWindowSize(double Width, double Height, string MonitorId);

    private DateTime _ignoreFullscreenSnapUntil;
    private Screen? _pendingFullscreenScreen;
    private PendingWindowSize? _pendingWindowSize;
    private int _windowSizeAttempts;
    private bool _localizationUpdateQueued;
    private readonly DispatcherTimer _fullscreenTransitionTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(250)
    };
    private readonly DispatcherTimer _windowSizeTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(150)
    };

    public Interfejs()
    {
        InitializeComponent();
        Loaded += (_, _) => QueueLocalizationUpdate();
        LocalizationService.LanguageChanged += QueueLocalizationUpdate;
        _windowSizeTimer.Tick += (_, _) => ApplyPendingWindowSize();
        _fullscreenTransitionTimer.Tick += (_, _) =>
        {
            _fullscreenTransitionTimer.Stop();
            if (_pendingFullscreenScreen is not { } targetScreen)
            {
                return;
            }

            _pendingFullscreenScreen = null;
            Position = targetScreen.Bounds.Position;
            ApplyWindowCornerRadius(isFullScreen: true);
            WindowState = WindowState.FullScreen;
            _ignoreFullscreenSnapUntil = DateTime.UtcNow.AddMilliseconds(500);
        };

        // Tworzymy główny ViewModel dla okna
        var vm = new InterfejsViewModel();
        DataContext = vm;
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(InterfejsViewModel.CurrentView))
                QueueLocalizationUpdate();
        };
        vm.OnFullScreenChanged = SetFullScreen;
        vm.OnWindowResolutionChanged = SetWindowResolution;
        vm.OnMonitorChanged = ApplyMonitor;
        PositionChanged += (_, _) => OnWindowPositionChanged(vm);
        Opened += (_, _) =>
        {
            vm.UpdateMonitors(GetMonitorOptions());
            if (vm.IsFullScreen)
            {
                SetFullScreen(true);
            }
            else
            {
                SetWindowResolution(vm.WindowWidth, vm.WindowHeight);
            }
        };
        Closing += (_, _) => vm.SaveSettings();

        // Podpinamy się pod sygnał z ViewModelu: jeśli użytkownik kliknie moduł jako "Niezapisany projekt", otwiera się okno zapisu
        vm.WymusZapisAkcja = async () =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Zapisz projekt przed kontynuowaniem",
                DefaultExtension = "prj",
                SuggestedFileName = "MójProjekt",
                FileTypeChoices =
                [
                    new FilePickerFileType("Projekt GeoAPP")
                    {
                        Patterns = ["*.prj"]
                    }
                ]
            });

            if (file != null && vm.UtworzNowyProjekt(file.Path.LocalPath))
            {
                vm.ZapiszProjektZMenu();
            }
        };
    }

    private void QueueLocalizationUpdate()
    {
        if (_localizationUpdateQueued) return;
        _localizationUpdateQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _localizationUpdateQueued = false;
            LocalizationService.Apply(this);
        });
    }

    private void SetFullScreen(bool isFullScreen)
    {
        var screen = GetSelectedScreen();
        if (isFullScreen)
        {
            ApplyWindowCornerRadius(isFullScreen: true);
            if (screen is null)
            {
                WindowState = WindowState.FullScreen;
                return;
            }

            BeginFullscreenTransition(screen);
            return;
        }

        _fullscreenTransitionTimer.Stop();
        _pendingFullscreenScreen = null;
        ApplyWindowCornerRadius(isFullScreen: false);
        WindowState = WindowState.Normal;
        if (DataContext is InterfejsViewModel vm)
        {
            SetWindowResolution(vm.WindowWidth, vm.WindowHeight, screen);
        }
    }

    private void ApplyWindowCornerRadius(bool isFullScreen)
    {
        MainWindowBorder.CornerRadius = new CornerRadius(isFullScreen ? 0 : 12);
    }

    private void SetWindowResolution(double width, double height)
    {
        SetWindowResolution(width, height, GetSelectedScreen());
    }

    private void SetWindowResolution(double width, double height, Screen? screen)
    {
        if (WindowState == WindowState.FullScreen || WindowState == WindowState.Minimized) return;

        screen ??= Screens.Primary;
        if (screen is null)
        {
            Width = width;
            Height = height;
            return;
        }

        _pendingWindowSize = new PendingWindowSize(width, height, GetMonitorId(screen));
        _windowSizeTimer.Stop();
        WindowState = WindowState.Normal;

        var currentScreen = Screens.ScreenFromWindow(this);
        if (currentScreen is null || GetMonitorId(currentScreen) != GetMonitorId(screen))
        {
            double currentScaling = currentScreen is null ? DesktopScaling : GetWindowSizingScale(currentScreen);
            int currentWidth = (int)(Bounds.Width * currentScaling);
            int currentHeight = (int)(Bounds.Height * currentScaling);
            Position = new PixelPoint(
                screen.WorkingArea.X + (screen.WorkingArea.Width - currentWidth) / 2,
                screen.WorkingArea.Y + (screen.WorkingArea.Height - currentHeight) / 2);
        }

        _windowSizeAttempts = 0;
        _windowSizeTimer.Start();
    }

    private void ApplyPendingWindowSize()
    {
        if (_pendingWindowSize is not { } pending || WindowState != WindowState.Normal)
        {
            _windowSizeTimer.Stop();
            return;
        }

        var currentScreen = Screens.ScreenFromWindow(this);
        if (currentScreen is null || GetMonitorId(currentScreen) != pending.MonitorId)
        {
            if (_windowSizeAttempts++ < 10)
            {
                _windowSizeTimer.Start();
                return;
            }
        }

        _windowSizeTimer.Stop();
        _pendingWindowSize = null;
        var screen = FindScreen(pending.MonitorId) ?? currentScreen ?? Screens.Primary;
        if (screen is null)
        {
            Width = pending.Width;
            Height = pending.Height;
            return;
        }

        double windowScaling = GetWindowSizingScale(screen);
        SetMinimumWindowSize(windowScaling);
        double maxWidth = screen.WorkingArea.Width / windowScaling;
        double maxHeight = screen.WorkingArea.Height / windowScaling;
        Width = Math.Min(Math.Max(pending.Width / windowScaling, MinWidth), maxWidth);
        Height = Math.Min(Math.Max(pending.Height / windowScaling, MinHeight), maxHeight);

        Position = new PixelPoint(
            screen.WorkingArea.X + (int)((screen.WorkingArea.Width - Width * windowScaling) / 2),
            screen.WorkingArea.Y + (int)((screen.WorkingArea.Height - Height * windowScaling) / 2));
    }

    private void SetMinimumWindowSize(double scaling)
    {
        scaling = Math.Max(scaling, 1);
        MinWidth = 640 / scaling;
        MinHeight = 480 / scaling;
    }

    private static double GetScreenScaling(Screen screen)
    {
        if (OperatingSystem.IsLinux() && !screen.IsPrimary)
        {
            return 1;
        }

        return Math.Max(screen.Scaling, 1);
    }

    private static double GetWindowSizingScale(Screen screen)
    {
        return Math.Max(screen.Scaling, 1);
    }

    private void ApplyMonitor(string monitorId)
    {
        var targetScreen = FindScreen(monitorId);
        bool isFullScreenOrTransitioning =
            WindowState == WindowState.FullScreen || _pendingFullscreenScreen is not null;
        if (targetScreen is null)
        {
            return;
        }

        if (isFullScreenOrTransitioning)
        {
            BeginFullscreenTransition(targetScreen);
            return;
        }

        if (DataContext is InterfejsViewModel vm)
        {
            SetWindowResolution(vm.WindowWidth, vm.WindowHeight, targetScreen);
        }
    }

    private void BeginFullscreenTransition(Screen targetScreen)
    {
        var currentScreen = Screens.ScreenFromWindow(this);
        if (_pendingFullscreenScreen is null &&
            currentScreen is not null &&
            GetMonitorId(currentScreen) == GetMonitorId(targetScreen))
        {
            _fullscreenTransitionTimer.Stop();
            ApplyWindowCornerRadius(isFullScreen: true);
            WindowState = WindowState.FullScreen;
            _ignoreFullscreenSnapUntil = DateTime.UtcNow.AddMilliseconds(500);
            return;
        }

        _fullscreenTransitionTimer.Stop();
        _pendingFullscreenScreen = targetScreen;
        _ignoreFullscreenSnapUntil = DateTime.UtcNow.AddMilliseconds(1000);
        WindowState = WindowState.Normal;
        Position = targetScreen.Bounds.Position;
        _fullscreenTransitionTimer.Start();
    }

    private void SnapToFullscreenAtMonitorTop(InterfejsViewModel vm)
    {
        if (WindowState != WindowState.Normal || DateTime.UtcNow < _ignoreFullscreenSnapUntil)
        {
            return;
        }

        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is null || Position.Y > screen.Bounds.Y + 2)
        {
            return;
        }

        vm.IsFullScreen = true;
    }

    private void OnWindowPositionChanged(InterfejsViewModel vm)
    {
        if (_pendingFullscreenScreen is not null ||
            _pendingWindowSize is not null ||
            WindowState == WindowState.Minimized ||
            WindowState == WindowState.FullScreen)
        {
            return;
        }

        var screen = Screens.ScreenFromWindow(this);
        if (screen is null)
        {
            return;
        }

        bool monitorChanged = vm.SelectedMonitorId != GetMonitorId(screen);
        vm.SelectMonitorFromWindow(GetMonitorId(screen));
        if (monitorChanged)
        {
            SetMinimumWindowSize(GetWindowSizingScale(screen));
        }
        SnapToFullscreenAtMonitorTop(vm);
    }

    private Screen? GetSelectedScreen()
    {
        if (DataContext is InterfejsViewModel vm)
        {
            return FindScreen(vm.SelectedMonitorId);
        }

        return Screens.Primary;
    }

    private Screen? FindScreen(string monitorId)
    {
        int index = 0;
        foreach (var screen in Screens.All)
        {
            if (GetMonitorId(screen, index) == monitorId)
            {
                return screen;
            }
            index++;
        }

        return Screens.Primary;
    }

    private MonitorOption[] GetMonitorOptions()
    {
        return Screens.All.Select((screen, index) =>
        {
            string id = GetMonitorId(screen, index);
            string displayName = string.IsNullOrWhiteSpace(screen.DisplayName)
                ? $"Monitor {index + 1}"
                : screen.DisplayName;
            string primary = screen.IsPrimary ? " (główny)" : "";
            double scaling = GetScreenScaling(screen);
            int width = (int)Math.Round(screen.Bounds.Width / scaling);
            int height = (int)Math.Round(screen.Bounds.Height / scaling);
            (width, height) = SnapToCommonResolution(width, height);
            string name = $"{displayName} — {width} × {height}{primary}";
            return new MonitorOption(id, name, screen.IsPrimary);
        }).ToArray();
    }

    private static (int Width, int Height) SnapToCommonResolution(int width, int height)
    {
        (int Width, int Height)[] commonResolutions =
        [
            (640, 480),
            (1024, 768),
            (1280, 720),
            (1280, 800),
            (1366, 768),
            (1600, 900),
            (1920, 1080),
            (2560, 1440),
            (3440, 1440),
            (3840, 2160)
        ];

        var closest = commonResolutions
            .Select(resolution => new
            {
                Resolution = resolution,
                Error = Math.Max(
                    Math.Abs((double)width / resolution.Width - 1),
                    Math.Abs((double)height / resolution.Height - 1))
            })
            .OrderBy(candidate => candidate.Error)
            .First();

        return closest.Error <= 0.01 ? closest.Resolution : (width, height);
    }

    private string GetMonitorId(Screen screen)
    {
        int index = Screens.All.ToList().IndexOf(screen);
        return GetMonitorId(screen, Math.Max(index, 0));
    }

    private static string GetMonitorId(Screen screen, int index)
    {
        return string.IsNullOrWhiteSpace(screen.DisplayName)
            ? $"monitor-{index + 1}"
            : screen.DisplayName;
    }

    private void TopBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || IsInteractiveSource(e.Source))
        {
            return;
        }

        if (WindowState == WindowState.FullScreen && DataContext is InterfejsViewModel vm)
        {
            var pointerInWindow = e.GetPosition(this);
            var previousPosition = Position;
            var previousWidth = Bounds.Width;
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (screen is not null)
            {
                vm.SelectMonitorFromWindow(GetMonitorId(screen));
            }

            double scale = screen?.Scaling ?? 1;
            double pointerX = previousPosition.X + pointerInWindow.X * scale;
            double pointerY = previousPosition.Y + pointerInWindow.Y * scale;
            double horizontalRatio = previousWidth > 0 ? pointerInWindow.X / previousWidth : 0.5;

            vm.IsFullScreen = false;
            _ignoreFullscreenSnapUntil = DateTime.UtcNow.AddMilliseconds(350);

            Position = new PixelPoint(
                (int)(pointerX - Width * horizontalRatio * scale),
                (int)(pointerY - pointerInWindow.Y * scale));
        }

        BeginMoveDrag(e);
    }

    private static bool IsInteractiveSource(object? source)
    {
        var visual = source as Visual;
        while (visual is not null)
        {
            if (visual is Button or ComboBox)
            {
                return true;
            }

            visual = visual.GetVisualParent();
        }

        return false;
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InterfejsViewModel viewModel)
        {
            viewModel.IsFullScreen = !viewModel.IsFullScreen;
        }
    }
    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    // Krawędzie do powiększania
    private void ResizeRight_Pressed(object? sender, PointerPressedEventArgs e) 
    { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginResizeDrag(WindowEdge.East, e); }
    
    private void ResizeBottom_Pressed(object? sender, PointerPressedEventArgs e) 
    { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginResizeDrag(WindowEdge.South, e); }
    
    private void ResizeBottomRight_Pressed(object? sender, PointerPressedEventArgs e) 
    { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginResizeDrag(WindowEdge.SouthEast, e); }

    private void ResizeLeft_Pressed(object? sender, PointerPressedEventArgs e) 
    { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginResizeDrag(WindowEdge.West, e); }
    
    private void ResizeBottomLeft_Pressed(object? sender, PointerPressedEventArgs e) 
    { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginResizeDrag(WindowEdge.SouthWest, e); }

    private async void ComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is InterfejsViewModel vm)
        {
            // JEŚLI menu modułów jest ukryte (czyli jesteśmy w Menu Głównym), 
            // ignorujemy zmianę indeksu, żeby nie wywoływać zapisu na starcie.
            if (!vm.IsModuleMenuVisible) return;

            // Jeśli projekt jest niezapisany
            if (string.IsNullOrWhiteSpace(vm.NazwaProjektu) || vm.NazwaProjektu.Trim().Equals("Niezapisany projekt", System.StringComparison.OrdinalIgnoreCase))
            {
                int requestedModuleIndex = sender is ComboBox selectedModule
                    ? selectedModule.SelectedIndex
                    : -1;
                var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Zapisz projekt przed kontynuowaniem",
                    DefaultExtension = "prj",
                    SuggestedFileName = "MójProjekt",
                    FileTypeChoices =
                    [
                        new FilePickerFileType("Projekt GeoAPP")
                        {
                            Patterns = ["*.prj"]
                        }
                    ]
                });

                if (file != null && vm.UtworzNowyProjekt(file.Path.LocalPath))
                {
                    if (requestedModuleIndex != -1)
                    {
                        vm.SelectedModuleIndex = requestedModuleIndex;
                        vm.ChangeModule(requestedModuleIndex);
                    }
                    return;
                }

                if (file == null)
                {
                    vm.WrocDoMenu();
                }
                return;
            }

            // Wywołujemy zmianę modułu na podstawie wybranego indeksu
            if (sender is ComboBox cb && cb.SelectedIndex != -1)
            {
                vm.ChangeModule(cb.SelectedIndex);
            }
        }
    }

    private void OperationHistory_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InterfejsViewModel viewModel)
        {
            viewModel.OpenOperationHistory();
        }
    }

    private void CloseOperationHistory_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InterfejsViewModel viewModel)
        {
            viewModel.CloseOperationHistory();
        }
    }
}