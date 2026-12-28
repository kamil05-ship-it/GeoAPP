using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GeoAPP;
using GeoAPP.Services;
using GeoAPP.ViewModels;
using GeoAPP.Views;
using GeoAPP.Views.Controls;

static void Assert(bool cond, string msg)
{
    if (!cond) throw new Exception("FAIL: " + msg);
    Console.WriteLine("OK  " + msg);
}

static string FindAnalizyAxaml()
{
    string[] roots =
    [
        Directory.GetCurrentDirectory(),
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..")),
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")),
    ];
    foreach (string root in roots)
    {
        string cand = Path.Combine(root, "Views", "AnalizyPrzestrzenneView.axaml");
        if (File.Exists(cand)) return cand;
    }

    throw new FileNotFoundException("Nie znaleziono Views/AnalizyPrzestrzenneView.axaml (uruchom z katalogu repo).");
}

string axamlPath = FindAnalizyAxaml();
string axaml = File.ReadAllText(axamlPath);
MatchCollection sci = Regex.Matches(
    axaml,
    @"\b(Minimum|Maximum|Increment)=""[-+]?[0-9]*\.?[0-9]+[eE][-+]?[0-9]+""");
Assert(sci.Count == 0,
    $"Analizy AXAML bez notacji naukowej w NumericUpDown (było: {sci.Count})");
Assert(axaml.Contains("MaxHeight=\"148\""), "ribbon MaxHeight=148 (map must keep space)");
Assert(axaml.Contains("Overnight analizy (scroll)"), "overnight params capped ScrollViewer");
Assert(!axaml.Contains("RowDefinitions=\"*,Auto\""), "ribbon groups Auto,Auto (no star-in-Auto)");

string prj = Path.Combine(Path.GetTempPath(), "analizy-ui-smoke-" + Guid.NewGuid().ToString("N") + ".prj");
try
{
    ProjectArchiveStore.Create(prj, "AnalizyUiSmoke");

    var vmNoProject = new AnalizyPrzestrzenneViewModel(null);
    Assert(vmNoProject.LayerOptions.Count > 0, "VM bez projektu: LayerOptions");

    var vm = new AnalizyPrzestrzenneViewModel(prj);
    Assert(vm.StatusMessage.Contains("Wczytano", StringComparison.OrdinalIgnoreCase)
           || vm.Document.Layers.Count > 0,
        "VM z projektem ładuje rysunek");
    vm.ReloadFromProject();
    vm.RunParcelReport();

    var builder = AppBuilder.Configure<App>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true })
        .UseSkia();
    builder.SetupWithoutStarting();

    double mapH = 0, mapW = 0, clientH = 0;
    Dispatcher.UIThread.Invoke(() =>
    {
        var view = new AnalizyPrzestrzenneView { DataContext = vm };
        var window = new Window
        {
            Width = 1280,
            Height = 800,
            Content = view
        };
        window.Show();
        window.UpdateLayout();
        clientH = window.ClientSize.Height;

        AnalysisMapCanvasControl? map =
            view.FindControl<AnalysisMapCanvasControl>("MapCanvas")
            ?? view.GetLogicalDescendants().OfType<AnalysisMapCanvasControl>().FirstOrDefault()
            ?? view.GetVisualDescendants().OfType<AnalysisMapCanvasControl>().FirstOrDefault();
        Assert(map is not null, "MapCanvas w drzewie (logical/visual)");
        window.InvalidateMeasure();
        window.InvalidateArrange();
        window.UpdateLayout();
        mapH = map!.Bounds.Height;
        mapW = map.Bounds.Width;
        if (mapH < 1)
            mapH = map.DesiredSize.Height;
        if (mapW < 1)
            mapW = map.DesiredSize.Width;
        window.Close();
    });

    Assert(clientH >= 700, $"window client height {clientH:0}");
    Assert(mapH >= 400, $"map canvas height {mapH:0} (nie może być zjedzony przez wstążkę overnight)");
    Assert(mapW >= 600, $"map canvas width {mapW:0}");
    Assert(true, "AnalizyPrzestrzenneView layout headless (mapa widoczna)");
}
finally
{
    try { if (File.Exists(prj)) File.Delete(prj); } catch { /* ignore */ }
}

Console.WriteLine("ANALIZY UI SMOKE PASSED");
