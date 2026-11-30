using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GeoAPP.Models.Drone;
using GeoAPP.Models.PointCloud;
using GeoAPP.Services.Drone;
using GeoAPP.Services.PointCloud;

namespace GeoAPP.ViewModels;

public partial class DronyViewModel : ViewModelBase
{
    private readonly string _projectPath;
    private CancellationTokenSource? _jobCts;
    private PointCloudOctree? _octree;
    private PointCloudBuffer? _sparseCloud;
    private DroneAlignmentResult? _lastAlignment;
    private List<DronePhoto> _photos = new();

    public ObservableCollection<DronePhotoItem> PhotoItems { get; } = new();
    public ObservableCollection<string> LogLines { get; } = new();

    public Action? RequestViewportRefresh { get; set; }
    public Func<PointCloudRenderEngine?>? GetEngine { get; set; }

    [ObservableProperty] private string _statusText = "Drony 0.4.0 — zaimportuj zdjęcia nalotu lub wczytaj demo.";
    [ObservableProperty] private double _jobProgress;
    [ObservableProperty] private string _jobProgressText = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _canCancelWork;
    [ObservableProperty] private string _cloudStats = "Brak sparse";
    [ObservableProperty] private string _alignSummary = "";
    [ObservableProperty] private string _reportText = "";
    [ObservableProperty] private string _sessionSummary = "Brak sesji";
    [ObservableProperty] private int _photoCount;
    [ObservableProperty] private int _gnssCount;
    [ObservableProperty] private int _exifCount;
    [ObservableProperty] private string _methodHint =
        "★ Hybrid GNSS+features: kamery z EXIF GPS / CSV·MRK, matching ORB-lite, sparse + podgląd 3D. GCP/dense/orto → późniejsze 0.4.x.";

    public DronyViewModel(string? projectPath = null)
    {
        _projectPath = projectPath ?? "";
        if (!string.IsNullOrWhiteSpace(_projectPath) && File.Exists(_projectPath))
        {
            try
            {
                var session = DroneFlightSessionStore.TryLoad(_projectPath);
                if (session is not null && session.Photos.Count > 0)
                {
                    ApplySession(session);
                    AppendLog($"Wczytano sesję nalotu z projektu ({session.Photos.Count} zdjęć).");
                }
            }
            catch (Exception ex)
            {
                AppendLog("Nie udało się wczytać sesji: " + ex.Message);
            }
        }
    }

    private void BeginJob(out CancellationToken ct)
    {
        _jobCts?.Cancel();
        _jobCts = new CancellationTokenSource();
        ct = _jobCts.Token;
        IsBusy = true;
        CanCancelWork = true;
        JobProgress = 0;
        JobProgressText = "0%";
    }

    private void EndJob()
    {
        IsBusy = false;
        CanCancelWork = false;
        JobProgress = 0;
        JobProgressText = "";
    }

    private Progress<PointCloudJobProgress> CreateProgress(bool log = true) =>
        new(p =>
        {
            JobProgress = p.ClampedFraction;
            JobProgressText = p.PercentLabel;
            StatusText = string.IsNullOrWhiteSpace(p.Stage)
                ? $"{p.Message} ({p.PercentLabel})"
                : $"[{p.Stage}] {p.Message} ({p.PercentLabel})";
            if (log && !string.IsNullOrWhiteSpace(p.Message))
                AppendLog($"{p.PercentLabel} · {p.Message}");
        });

    [RelayCommand]
    private void CancelWork()
    {
        _jobCts?.Cancel();
        AppendLog("Anulowano.");
    }

    public async Task ImportPathsAsync(IEnumerable<string> paths)
    {
        if (IsBusy) return;
        BeginJob(out var ct);
        try
        {
            var progress = CreateProgress();
            var photos = await DronePhotoImporter.ImportAsync(paths, progress, ct).ConfigureAwait(true);
            ct.ThrowIfCancellationRequested();
            SetPhotos(photos);
            StatusText = $"Import: {photos.Count} zdjęć · EXIF={ExifCount} · GNSS={GnssCount}.";
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Import anulowany.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd importu: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    public async Task ImportExternalGnssAsync(string path)
    {
        if (IsBusy || _photos.Count == 0) return;
        BeginJob(out var ct);
        try
        {
            PointCloudProgress.Report(CreateProgress(), "Wczytywanie GNSS zewnętrznego…", 0.2, "gnss");
            var samples = await Task.Run(() => ExternalGnssReader.Load(path), ct).ConfigureAwait(true);
            int n = ExternalGnssReader.ApplyToPhotos(_photos, samples);
            foreach (var item in PhotoItems) item.RefreshLabels();
            RefreshCounts();
            StatusText = $"GNSS zewnętrzne: zastosowano {n}/{_photos.Count} (próbek={samples.Count}).";
            AppendLog(StatusText);
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd GNSS: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task AlignAsync()
    {
        if (IsBusy) return;
        if (_photos.Count < 2)
        {
            StatusText = "Zaimportuj co najmniej 2 zdjęcia.";
            return;
        }

        BeginJob(out var ct);
        try
        {
            var progress = CreateProgress();
            var result = await PhotogrammetryAligner.AlignAsync(_photos, progress, ct).ConfigureAwait(true);
            ct.ThrowIfCancellationRequested();
            ApplyAlignment(result);
            StatusText = result.Success
                ? $"Wyrównanie OK — {result.AlignedPhotoCount}/{result.PhotoCount} kamer, sparse={result.SparsePointCount}."
                : "Wyrównanie nieudane — zobacz raport.";
            AppendLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Wyrównanie anulowane.";
        }
        catch (Exception ex)
        {
            StatusText = "Błąd wyrównania: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private async Task LoadDemoAsync()
    {
        if (IsBusy) return;
        BeginJob(out var ct);
        try
        {
            PointCloudProgress.Report(CreateProgress(false), "Demo nalotu 3×4…", 0.2, "demo");
            var photos = await Task.Run(PhotogrammetryAligner.CreateSyntheticDemoPhotos, ct).ConfigureAwait(true);
            SetPhotos(photos);
            var result = await Task.Run(PhotogrammetryAligner.CreateSyntheticDemo, ct).ConfigureAwait(true);
            // Sync photo IDs with demo cameras
            ApplyAlignment(result);
            StatusText = $"Demo: {result.PhotoCount} zdjęć, sparse={result.SparsePointCount} pkt.";
            AppendLog(StatusText);
            JobProgress = 1;
        }
        catch (Exception ex)
        {
            StatusText = "Błąd demo: " + ex.Message;
            AppendLog(StatusText);
        }
        finally { EndJob(); }
    }

    [RelayCommand]
    private void ToggleRejectSelected()
    {
        var selected = PhotoItems.Where(p => p.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusText = "Zaznacz zdjęcia na liście (klik), potem Odrzuć.";
            return;
        }
        foreach (var item in selected)
            item.IsRejected = !item.IsRejected;
        AppendLog($"Przełączono odrzucenie dla {selected.Count} zdjęć.");
        StatusText = "Zaktualizowano flagi odrzucenia — uruchom ponownie Wyrównaj.";
    }

    [RelayCommand]
    private void SaveSession()
    {
        if (string.IsNullOrWhiteSpace(_projectPath) || !File.Exists(_projectPath))
        {
            StatusText = "Brak otwartego projektu — zapisz/otwórz .prj, potem Sesja.";
            return;
        }

        try
        {
            DroneFlightSession session;
            if (_lastAlignment is not null)
            {
                session = DroneFlightSessionStore.FromAlignment("Nalot", _photos, _lastAlignment);
            }
            else
            {
                session = new DroneFlightSession
                {
                    Name = "Nalot",
                    Photos = new List<DronePhoto>(_photos)
                };
            }
            DroneFlightSessionStore.Save(_projectPath, session);
            SessionSummary = $"Zapisano · {session.Photos.Count} zdjęć · {_projectPath}";
            StatusText = "Sesja nalotu zapisana w archiwum projektu (drone-flight.json).";
            AppendLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = "Błąd zapisu sesji: " + ex.Message;
            AppendLog(StatusText);
        }
    }

    private void SetPhotos(List<DronePhoto> photos)
    {
        _photos = photos;
        PhotoItems.Clear();
        foreach (var p in photos)
            PhotoItems.Add(new DronePhotoItem(p));
        RefreshCounts();
        SessionSummary = $"{PhotoCount} zdjęć · EXIF={ExifCount} · GNSS={GnssCount}";
    }

    private void RefreshCounts()
    {
        PhotoCount = _photos.Count;
        ExifCount = _photos.Count(p => p.HasExif);
        GnssCount = _photos.Count(p => p.HasGnss);
    }

    private void ApplyAlignment(DroneAlignmentResult result)
    {
        _lastAlignment = result;
        ReportText = result.ReportText;
        AlignSummary =
            $"{result.Method} · wyrównane {result.AlignedPhotoCount}/{result.PhotoCount} · " +
            $"pary {result.MatchedPairCount} (odrzucone {result.RejectedPairCount}) · " +
            $"sparse {result.SparsePointCount} · res {result.MeanResidualPx:F2} px · pokrycie {result.CoverageRatio:P0}";

        if (result.SparseCloud is not null)
            _ = ShowSparseAsync(result.SparseCloud);
    }

    private void ApplySession(DroneFlightSession session)
    {
        SetPhotos(session.Photos);
        if (session.LastAlignment is not null)
        {
            AlignSummary =
                $"{session.LastAlignment.Method} · {session.LastAlignment.AlignedPhotoCount}/{session.LastAlignment.PhotoCount} · " +
                $"sparse {session.LastAlignment.SparsePointCount}";
            ReportText = session.LastAlignment.ReportText;
        }
        if (session.SparsePoints.Count > 0)
        {
            var cloud = PhotogrammetryAligner.ToSparseCloud(session.SparsePoints, "session-sparse");
            _ = ShowSparseAsync(cloud);
        }
        SessionSummary = $"Sesja: {session.Name} · {session.Photos.Count} zdjęć · {session.UpdatedAt:g}";
    }

    private async Task ShowSparseAsync(PointCloudBuffer cloud)
    {
        _sparseCloud = cloud;
        var octree = new PointCloudOctree(cloud);
        await octree.BuildAsync().ConfigureAwait(true);
        _octree = octree;
        CloudStats = $"{cloud.Count:N0} pkt sparse · bbox diag={cloud.Bounds.Diagonal:F1} m · nodes={octree.NodeCount}";
        var engine = GetEngine?.Invoke();
        if (engine is not null)
        {
            engine.SetCloud(cloud, octree);
            engine.ColorMode = PointCloudColorMode.Rgb;
            engine.MarkCameraDirty();
        }
        RequestViewportRefresh?.Invoke();
    }

    private void AppendLog(string line)
    {
        string stamp = DateTime.Now.ToString("HH:mm:ss");
        LogLines.Insert(0, $"[{stamp}] {line}");
        while (LogLines.Count > 200) LogLines.RemoveAt(LogLines.Count - 1);
    }
}
