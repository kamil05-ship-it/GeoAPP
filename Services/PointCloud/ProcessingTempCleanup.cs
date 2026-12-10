using System;
using System.Collections.Generic;
using System.IO;

namespace GeoAPP.Services.PointCloud;

/// <summary>
/// Usuwanie artefaktów pośrednich po eksporcie LAZ (np. geoapp_assemble/, *_trajectory.csv).
/// Brak ścieżek / brak plików = no-op.
/// </summary>
public static class ProcessingTempCleanup
{
    public static void Remember(ICollection<string> bag, string? path)
    {
        if (bag is null || string.IsNullOrWhiteSpace(path)) return;
        string full = Path.GetFullPath(path);
        foreach (var existing in bag)
        {
            if (string.Equals(existing, full, StringComparison.OrdinalIgnoreCase))
                return;
        }
        bag.Add(full);
    }

    /// <returns>Liczba usuniętych plików/katalogów (istniejących).</returns>
    public static int TryDeleteAll(ICollection<string> bag, Action<string>? log = null)
    {
        if (bag is null || bag.Count == 0) return 0;
        int removed = 0;
        foreach (var path in bag)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                    removed++;
                    log?.Invoke("Usunięto katalog tymczasowy: " + path);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                    removed++;
                    log?.Invoke("Usunięto plik tymczasowy: " + path);
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"Nie usunięto temp „{path}”: {ex.Message}");
            }
        }
        bag.Clear();
        return removed;
    }
}
