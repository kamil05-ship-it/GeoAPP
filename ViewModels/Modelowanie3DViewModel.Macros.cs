using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.Automation;
using GeoAPP.Services.Automation;

namespace GeoAPP.ViewModels;

public partial class Modelowanie3DViewModel
{
    private CancellationTokenSource? _macroCts;

    public ObservableCollection<string> MacroNames { get; } = new(
        MacroCatalog.ForModule(MacroModule.Modelowanie).Select(m => m.Name));

    [ObservableProperty] private string _selectedMacroName =
        MacroCatalog.ForModule(MacroModule.Modelowanie).FirstOrDefault()?.Name ?? "";

    [ObservableProperty] private string _macroLog = "";
    [ObservableProperty] private bool _macroBusy;
    [ObservableProperty] private double _macroProgress;

    [RelayCommand]
    private async Task RunMacroAsync()
    {
        if (MacroBusy) return;
        MacroDefinition? macro = MacroCatalog.FindByName(SelectedMacroName);
        if (macro is null)
        {
            StatusText = "Wybierz makro Modelowanie.";
            return;
        }

        _macroCts?.Cancel();
        _macroCts = new CancellationTokenSource();
        MacroBusy = true;
        MacroProgress = 0;
        MacroLog = $"Start: {macro.Name}\n";
        try
        {
            string work = EnsureProject(silent: true)
                ? Path.Combine(Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath(), "macros")
                : Path.Combine(Path.GetTempPath(), "geoapp_macros");
            Directory.CreateDirectory(work);

            var runner = new MacroRunner(new MacroRunner.Context
            {
                ProjectPath = EnsureProject(silent: true) ? _projectPath : null,
                Cloud = TryGetCloud(),
                Surface = _surfaceA,
                ObjectLib = _objectLib,
                WorkDir = work
            });
            var progress = new Progress<double>(p => MacroProgress = p);
            MacroRunner.RunResult result = await runner.RunAsync(macro, progress, _macroCts.Token).ConfigureAwait(true);
            foreach (var line in result.Logs)
                MacroLog += $"[{line.ActionId}] {(line.Success ? "OK" : "BŁĄD")}: {line.Message}\n";
            MacroLog += result.Summary;
            StatusText = result.Summary;
            AppendLog(result.Summary);
            RefreshObjectLibSummary();
        }
        catch (OperationCanceledException)
        {
            MacroLog += "Anulowano makro.\n";
            StatusText = "Makro anulowane.";
        }
        catch (Exception ex)
        {
            MacroLog += "Błąd: " + ex.Message + "\n";
            StatusText = ex.Message;
        }
        finally
        {
            MacroBusy = false;
            MacroProgress = 0;
        }
    }

    [RelayCommand]
    private void CancelMacro() => _macroCts?.Cancel();
}
