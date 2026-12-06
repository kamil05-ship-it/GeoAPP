using System;
using MaxRev.Gdal.Core;
using OSGeo.GDAL;

namespace GeoAPP.Services.Platform;

/// <summary>
/// Bezpieczna inicjalizacja GDAL z jasnym fallbackiem na Windows ARM64
/// (brak oficjalnego <c>win-arm64</c> w MaxRev.Gdal.WindowsRuntime.Minimal).
/// </summary>
public static class GdalRuntime
{
    static readonly object Gate = new();
    static int _state; // 0 = not tried, 1 = ok, 2 = unavailable
    static string? _error;

    public static bool IsAvailable
    {
        get
        {
            TryEnsure(out _);
            return _state == 1;
        }
    }

    public static string? UnavailableReason
    {
        get
        {
            TryEnsure(out _);
            return _state == 2 ? _error : null;
        }
    }

    /// <summary>Konfiguruje GDAL albo rzuca z czytelnym komunikatem.</summary>
    public static void Ensure()
    {
        if (!TryEnsure(out string? err))
            throw new InvalidOperationException(err ?? "GDAL niedostępne na tej platformie.");
    }

    public static bool TryEnsure(out string? error)
    {
        if (_state == 1) { error = null; return true; }
        if (_state == 2) { error = _error; return false; }

        lock (Gate)
        {
            if (_state == 1) { error = null; return true; }
            if (_state == 2) { error = _error; return false; }

            if (!PlatformCapabilities.GdalNativeLikelyAvailable)
            {
                _state = 2;
                _error =
                    "GDAL native niedostępne na Windows ARM64 (MaxRev dostarcza tylko win-x64). "
                    + "Użyj paczki GeoAPP-win-x64.zip pod emulacją Prism albo funkcji bez GDAL. "
                    + PlatformCapabilities.SummaryLine();
                error = _error;
                return false;
            }

            try
            {
                GdalBase.ConfigureAll();
                Gdal.AllRegister();
                _state = 1;
                _error = null;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                _state = 2;
                _error = "GDAL init failed: " + ex.Message;
                error = _error;
                return false;
            }
        }
    }

    /// <summary>Test / About — bez rzucania.</summary>
    public static string ProbeSummary()
    {
        if (TryEnsure(out string? err))
            return "GDAL OK (" + PlatformCapabilities.RuntimeIdHint + ")";
        return "GDAL unavailable — " + (err ?? "unknown");
    }
}
