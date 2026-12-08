using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GeoAPP.Models.Automation;

namespace GeoAPP.Services.Automation;

/// <summary>
/// OPTIONAL: obserwator katalogu → kolejka workflow (bez auto-startu).
/// Harmonogram / watcher z checklisty automatyki — opt-in, nie rusza UI.
/// </summary>
public sealed class WorkflowFolderWatcher : IDisposable
{
    private readonly ConcurrentQueue<string> _pending = new();
    private FileSystemWatcher? _watcher;
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public string WatchPath { get; private set; } = "";
    public string Filter { get; private set; } = "*.jpg";
    public bool IsRunning => _watcher is not null;
    public int PendingCount => _pending.Count;
    public IReadOnlyCollection<string> PendingPaths => _pending.ToArray();

    /// <summary>Start watch — nie uruchamia workflow; tylko kolejkuję ścieżki.</summary>
    public void Start(string directory, string filter = "*.jpg;*.jpeg;*.tif;*.tiff;*.png")
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            throw new DirectoryNotFoundException("Katalog watchera nie istnieje: " + directory);

        Stop();
        WatchPath = Path.GetFullPath(directory);
        Filter = filter;
        // FileSystemWatcher supports one filter; we accept broad "*.*" and filter in handler
        _watcher = new FileSystemWatcher(WatchPath)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.LastWrite,
            IncludeSubdirectories = false,
            Filter = "*.*",
            EnableRaisingEvents = true
        };
        _watcher.Created += OnCreated;
        _watcher.Changed += OnCreated;
    }

    public void Stop()
    {
        if (_watcher is null) return;
        _watcher.EnableRaisingEvents = false;
        _watcher.Created -= OnCreated;
        _watcher.Changed -= OnCreated;
        _watcher.Dispose();
        _watcher = null;
    }

    public bool TryDequeue(out string path) => _pending.TryDequeue(out path!);

    public void ClearPending()
    {
        while (_pending.TryDequeue(out _)) { }
        lock (_gate) _seen.Clear();
    }

    /// <summary>
    /// Gdy w kolejce ≥ minFiles, zbuduj opcjonalny szablon Drony z parametrem photosDir.
    /// Nie uruchamia runnera — caller decyduje (OPTIONAL automation).
    /// </summary>
    public WorkflowTemplate? TryBuildDroneTemplate(int minFiles = 2)
    {
        var files = new List<string>();
        while (_pending.TryDequeue(out string? p) && files.Count < 500)
            if (File.Exists(p)) files.Add(p);
        if (files.Count < minFiles)
        {
            foreach (string f in files) _pending.Enqueue(f); // put back
            return null;
        }

        string dir = Path.GetDirectoryName(files[0]) ?? WatchPath;
        var tpl = WorkflowCatalog.FindByName("Drony: align→dense→QA (opcjonalne GCP)");
        if (tpl is null) return null;
        // Clone steps so we don't mutate catalog
        var clone = new WorkflowTemplate
        {
            Name = tpl.Name + " (watcher)",
            Description = $"Auto z watchera · {files.Count} plików · {dir}",
            Steps = tpl.Steps.Select(s => new WorkflowStep
            {
                StepId = s.StepId,
                Optional = s.Optional,
                Parameters = new Dictionary<string, string>(s.Parameters, StringComparer.OrdinalIgnoreCase)
            }).ToList()
        };
        foreach (var step in clone.Steps)
        {
            if (step.StepId == WorkflowStepIds.DroneAlignPhotos)
            {
                step.Parameters["photosDir"] = dir;
                step.Parameters["demo"] = "0";
            }
            if (step.StepId == WorkflowStepIds.DroneDenseProducts)
                step.Parameters["quality"] = "preview";
        }
        return clone;
    }

    private void OnCreated(object sender, FileSystemEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(e.FullPath) || !File.Exists(e.FullPath)) return;
        string ext = Path.GetExtension(e.FullPath);
        if (!IsImageExt(ext)) return;
        lock (_gate)
        {
            if (!_seen.Add(e.FullPath)) return;
        }
        _pending.Enqueue(e.FullPath);
    }

    private static bool IsImageExt(string ext) =>
        ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".tif", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".tiff", StringComparison.OrdinalIgnoreCase) ||
        ext.Equals(".png", StringComparison.OrdinalIgnoreCase);

    public void Dispose() => Stop();

    /// <summary>Smoke/helper: scan existing files into queue without live watcher.</summary>
    public static int EnqueueExisting(WorkflowFolderWatcher w, string directory)
    {
        if (!Directory.Exists(directory)) return 0;
        int n = 0;
        foreach (string f in Directory.EnumerateFiles(directory))
        {
            if (!IsImageExt(Path.GetExtension(f))) continue;
            lock (w._gate)
            {
                if (!w._seen.Add(f)) continue;
            }
            w._pending.Enqueue(f);
            n++;
        }
        return n;
    }
}
