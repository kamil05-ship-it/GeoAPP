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

public partial class DronyViewModel
{
    private CancellationTokenSource? _macroCts;

    public ObservableCollection<string> MacroNames { get; } = new(
        MacroCatalog.ForModule(MacroModule.Drony).Select(m => m.Name));

    [ObservableProperty] private string _selectedMacroName =
        MacroCatalog.ForModule(MacroModule.Drony).FirstOrDefault()?.Name ?? "";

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
            StatusText = "Wybierz makro Drony.";
            return;
        }

        _macroCts?.Cancel();
        _macroCts = new CancellationTokenSource();
        MacroBusy = true;
        MacroProgress = 0;
        MacroLog = $"Start: {macro.Name}\n";
        try
        {
            string work = !string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath)
                ? Path.Combine(Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath(), "macros")
                : Path.Combine(Path.GetTempPath(), "geoapp_macros_drone");
            Directory.CreateDirectory(work);

            var runner = new MacroRunner(new MacroRunner.Context
            {
                ProjectPath = File.Exists(_projectPath) ? _projectPath : null,
                Cloud = _sparseCloud ?? _lastDense?.DenseCloud,
                WorkDir = work
            });
            var progress = new Progress<double>(p => MacroProgress = p);
            MacroRunner.RunResult result = await runner.RunAsync(macro, progress, _macroCts.Token).ConfigureAwait(true);
            foreach (var line in result.Logs)
                MacroLog += $"[{line.ActionId}] {(line.Success ? "OK" : "BŁĄD")}: {line.Message}\n";
            MacroLog += result.Summary;
            StatusText = result.Summary;
            AppendLog(result.Summary);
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
