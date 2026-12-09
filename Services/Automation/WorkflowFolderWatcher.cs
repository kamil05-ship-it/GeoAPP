using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeoAPP.Models.Automation;

namespace GeoAPP.Services.Automation;

/// <summary>
/// OPTIONAL: obserwator katalogu → kolejka workflow (bez auto-startu).
/// Debounce + settle (rozmiar pliku stabilny) — opt-in, nie rusza UI.
/// </summary>
public sealed class WorkflowFolderWatcher : IDisposable
{
    private readonly ConcurrentQueue<string> _pending = new();
    private FileSystemWatcher? _watcher;
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _lastEvent =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public string WatchPath { get; private set; } = "";
    public string Filter { get; private set; } = "*.jpg";
    /// <summary>Minimalny odstęp między eventami tej samej ścieżki.</summary>
    public TimeSpan Debounce { get; set; } = TimeSpan.FromMilliseconds(400);
    /// <summary>Plik uznany za gotowy, gdy rozmiar nie zmienia się przez Settle.</summary>
    public TimeSpan Settle { get; set; } = TimeSpan.FromMilliseconds(600);
    /// <summary>Odrzuć pliki mniejsze niż MinBytes (stuby / 0 B uploads).</summary>
    public long MinBytes { get; set; } = 64;
    public int UndersizeDrops { get; private set; }
    public bool IsRunning => _watcher is not null;
    public int PendingCount => _pending.Count;
    public IReadOnlyCollection<string> PendingPaths => _pending.ToArray();
    public int DebouncedDrops { get; private set; }

    /// <summary>Start watch — nie uruchamia workflow; tylko kolejkuję ścieżki.</summary>
    public void Start(string directory, string filter = "*.jpg;*.jpeg;*.tif;*.tiff;*.png")
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            throw new DirectoryNotFoundException("Katalog watchera nie istnieje: " + directory);

        Stop();
        WatchPath = Path.GetFullPath(directory);
        Filter = filter;
        DebouncedDrops = 0;
        UndersizeDrops = 0;
        _watcher = new FileSystemWatcher(WatchPath)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.LastWrite | NotifyFilters.Size,
            IncludeSubdirectories = false,
            Filter = "*.*",
            EnableRaisingEvents = true
        };
        _watcher.Created += OnFsEvent;
        _watcher.Changed += OnFsEvent;
        _watcher.Renamed += OnRenamed;
    }

    public void Stop()
    {
        if (_watcher is null) return;
        _watcher.EnableRaisingEvents = false;
        _watcher.Created -= OnFsEvent;
        _watcher.Changed -= OnFsEvent;
        _watcher.Renamed -= OnRenamed;
        _watcher.Dispose();
        _watcher = null;
    }

    public bool TryDequeue(out string path) => _pending.TryDequeue(out path!);

    /// <summary>Spin until ≥ minFiles settled or timeout (OPTIONAL schedule helper).</summary>
    public async System.Threading.Tasks.Task<List<string>> WaitSettledAsync(
        int minFiles,
        TimeSpan timeout,
        System.Threading.CancellationToken ct = default)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            ct.ThrowIfCancellationRequested();
            var ready = DequeueSettled(Math.Max(minFiles * 2, 16));
            if (ready.Count >= minFiles)
                return ready;
            foreach (string f in ready)
                _pending.Enqueue(f);
            await System.Threading.Tasks.Task.Delay(100, ct).ConfigureAwait(false);
        }
        return DequeueSettled(minFiles * 2);
    }

    public void ClearPending()
    {
        while (_pending.TryDequeue(out _)) { }
        lock (_gate)
        {
            _seen.Clear();
            _lastEvent.Clear();
        }
        DebouncedDrops = 0;
    }

    /// <summary>
    /// Zdejmij z kolejki tylko pliki ze stabilnym rozmiarem (settle).
    /// Niestabilne wracają do kolejki.
    /// </summary>
    public List<string> DequeueSettled(int max = 500)
    {
        var ready = new List<string>();
        var defer = new List<string>();
        while (ready.Count + defer.Count < max && _pending.TryDequeue(out string? p))
        {
            if (string.IsNullOrWhiteSpace(p) || !File.Exists(p))
                continue;
            if (IsFileSettled(p, Settle))
                ready.Add(p);
            else
                defer.Add(p);
        }
        foreach (string d in defer)
            _pending.Enqueue(d);
        return ready;
    }

    /// <summary>
    /// Gdy settled ≥ minFiles, zbuduj opcjonalny szablon Drony z parametrem photosDir.
    /// Nie uruchamia runnera — caller decyduje (OPTIONAL automation).
    /// </summary>
    /// <summary>Dry-run: ile plików już settled / ile w kolejce — bez dequeue (OPTIONAL).</summary>
    public string DryRunScheduleNote(int minFiles = 2)
    {
        var snapshot = _pending.ToArray();
        int settled = 0;
        foreach (string p in snapshot)
        {
            if (!string.IsNullOrWhiteSpace(p) && File.Exists(p) && IsFileSettled(p, Settle))
                settled++;
        }
        string ready = settled >= minFiles ? "READY" : "WAITING";
        return $"Watcher dry-run: {ready} · settled={settled}/{snapshot.Length} · min={minFiles} · " +
               $"debounce={Debounce.TotalMilliseconds:F0}ms · settle={Settle.TotalMilliseconds:F0}ms · " +
               $"minBytes={MinBytes} · undersizeDrops={UndersizeDrops} · {WatchPath}";
    }

    public WorkflowTemplate? TryBuildDroneTemplate(int minFiles = 2)
    {
        var files = DequeueSettled(500);
        if (files.Count < minFiles)
        {
            foreach (string f in files) _pending.Enqueue(f);
            return null;
        }

        string dir = Path.GetDirectoryName(files[0]) ?? WatchPath;
        var tpl = WorkflowCatalog.FindByName("Drony: align→dense→QA (opcjonalne GCP)");
        if (tpl is null) return null;
        var clone = new WorkflowTemplate
        {
            Name = tpl.Name + " (watcher)",
            Description = $"Auto z watchera · {files.Count} plików · settle={Settle.TotalMilliseconds:F0}ms · {dir}",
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

    public static bool IsFileSettled(string path, TimeSpan settle)
    {
        try
        {
            var info1 = new FileInfo(path);
            if (!info1.Exists) return false;
            long s1 = info1.Length;
            // Fast path: last write older than settle
            if (DateTime.UtcNow - info1.LastWriteTimeUtc >= settle)
                return s1 > 0;
            System.Threading.Thread.Sleep((int)Math.Clamp(settle.TotalMilliseconds / 2, 50, 400));
            info1.Refresh();
            return info1.Exists && info1.Length == s1 && s1 > 0;
        }
        catch
        {
            return false;
        }
    }

    private void OnRenamed(object sender, RenamedEventArgs e) =>
        TryEnqueuePath(e.FullPath);

    private void OnFsEvent(object sender, FileSystemEventArgs e) =>
        TryEnqueuePath(e.FullPath);

    /// <summary>Public for smoke / tests — applies debounce + seen rules.</summary>
    public void TryEnqueuePath(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath)) return;
        if (!IsImageExt(Path.GetExtension(fullPath))) return;
        try
        {
            long len = new FileInfo(fullPath).Length;
            if (len < MinBytes)
            {
                UndersizeDrops++;
                return;
            }
        }
        catch
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            bool hadPrev = _lastEvent.TryGetValue(fullPath, out var prev);
            if (hadPrev && now - prev < Debounce)
            {
                DebouncedDrops++;
                return;
            }
            bool firstSeen = _seen.Add(fullPath);
            _lastEvent[fullPath] = now;
            if (!firstSeen && hadPrev && now - prev < TimeSpan.FromSeconds(30))
            {
                // Same file again within 30s — skip (Changed spam); long gap → re-queue overwrite
                DebouncedDrops++;
                return;
            }
        }
        _pending.Enqueue(fullPath);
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
        int before = w.PendingCount;
        foreach (string f in Directory.EnumerateFiles(directory))
            w.TryEnqueuePath(f);
        return Math.Max(0, w.PendingCount - before);
    }
}
