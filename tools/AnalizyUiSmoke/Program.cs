using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using GeoAPP;
using GeoAPP.Services;
using GeoAPP.ViewModels;
using GeoAPP.Views;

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

// Avalonia XAML Number.ParseDecimal rejects scientific notation (1e6) → FormatException on view ctor.
string axamlPath = FindAnalizyAxaml();
string axaml = File.ReadAllText(axamlPath);
MatchCollection sci = Regex.Matches(
    axaml,
    @"\b(Minimum|Maximum|Increment)=""[-+]?[0-9]*\.?[0-9]+[eE][-+]?[0-9]+""");
Assert(sci.Count == 0,
    $"Analizy AXAML bez notacji naukowej w NumericUpDown (było: {sci.Count})");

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

    Dispatcher.UIThread.Invoke(() =>
    {
        var view = new AnalizyPrzestrzenneView { DataContext = vm };
        view.ApplyTemplate();
        view.Measure(new Avalonia.Size(1280, 800));
        view.Arrange(new Avalonia.Rect(0, 0, 1280, 800));
    });
    Assert(true, "AnalizyPrzestrzenneView InitializeComponent (headless)");
}
finally
{
    try { if (File.Exists(prj)) File.Delete(prj); } catch { /* ignore */ }
}

Console.WriteLine("ANALIZY UI SMOKE PASSED");
