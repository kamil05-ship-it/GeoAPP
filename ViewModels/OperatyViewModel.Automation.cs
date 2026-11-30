using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.Automation;
using GeoAPP.Services.Automation;

namespace GeoAPP.ViewModels;

public partial class OperatyViewModel
{
  private CancellationTokenSource? _workflowCts;

    public ObservableCollection<string> WorkflowTemplateNames { get; } = new(
        WorkflowCatalog.BuiltIn.Select(t => t.Name));

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private string _selectedWorkflowName = "Raport działek";

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private string _workflowLog = "";

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool _workflowBusy;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private double _workflowProgress;

    [RelayCommand]
    private async Task RunWorkflowAsync()
    {
        if (!HasProject) { StatusText = "Otwórz projekt (.prj)."; return; }
        if (WorkflowBusy) return;
        WorkflowTemplate? template = WorkflowCatalog.FindByName(SelectedWorkflowName);
        if (template is null) { StatusText = "Nieznany workflow."; return; }

        _workflowCts?.Cancel();
        _workflowCts = new CancellationTokenSource();
        WorkflowBusy = true;
        WorkflowProgress = 0;
        WorkflowLog = $"Start: {template.Name} ({template.Steps.Count} kroków)\n";
        var progress = new Progress<double>(p => WorkflowProgress = p);
        try
        {
            var runner = new WorkflowRunner(_projectPath);
            WorkflowRunner.RunResult result = await runner.RunAsync(template, progress, _workflowCts.Token).ConfigureAwait(true);
            foreach (var line in result.Logs)
                WorkflowLog += $"[{line.StepId}] {(line.Success ? "OK" : "BŁĄD")}: {line.Message}\n";
            WorkflowLog += result.Summary;
            StatusText = result.Summary;
            ReloadList();
        }
        catch (OperationCanceledException)
        {
            WorkflowLog += "Anulowano workflow.\n";
            StatusText = "Workflow anulowany.";
        }
        catch (Exception ex)
        {
            WorkflowLog += "Błąd: " + ex.Message;
            StatusText = ex.Message;
        }
        finally
        {
            WorkflowBusy = false;
            WorkflowProgress = 0;
        }
    }

    [RelayCommand]
    private void CancelWorkflow() => _workflowCts?.Cancel();

    [RelayCommand]
    private void ExportWorkflowTemplate()
    {
        WorkflowTemplate? template = WorkflowCatalog.FindByName(SelectedWorkflowName);
        if (template is null) return;
        string dir = !string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath)
            ? Path.GetDirectoryName(_projectPath) ?? Path.GetTempPath()
            : Path.GetTempPath();
        string path = Path.Combine(dir, "workflow_" + template.Name.Replace(' ', '_') + ".json");
        File.WriteAllText(path, WorkflowRunner.ExportTemplateJson(template));
        WorkflowLog = "Zapisano szablon: " + path + "\n" + WorkflowLog;
        StatusText = "Eksport workflow: " + path;
    }

    [RelayCommand]
    private void ImportWorkflowTemplate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            StatusText = "Podaj ścieżkę pliku JSON workflow.";
            return;
        }
        try
        {
            WorkflowTemplate t = WorkflowRunner.ImportTemplateJson(path);
            WorkflowLog = $"Wczytano: {t.Name} ({t.Steps.Count} kroków)\n" + WorkflowLog;
            SelectedWorkflowName = t.Name;
            StatusText = "Import workflow OK";
        }
        catch (Exception ex)
        {
            StatusText = "Import workflow: " + ex.Message;
        }
    }
}