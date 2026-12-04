using System;
using System.Globalization;
using MaxRev.Gdal.Core;
using OSGeo.OSR;

namespace GeoAPP.Services;

/// <summary>
/// Converts orthometric / ellipsoidal heights between Polish vertical frames.
/// Uses PROJ/GDAL when available; otherwise a Poland-scoped quasigeoid + Kronstadt↔EVRF approximation.
/// </summary>
public static class HeightSystemConversionService
{
    private static bool _configured;

    public const string PlEvrf2007 = "PL-EVRF2007-NH";
    public const string PlKron86 = "PL-KRON86-NH";
    public const string Ellipsoidal = "ellipsoidal";
    public const string Unknown = "unknown";

    public sealed record ConversionResult(
        double Height,
        string Method,
        string Notes);

    public static void EnsureConfigured()
    {
        if (_configured) return;
        GdalBase.ConfigureAll();
        _configured = true;
    }

    public static bool CanConvert(string? sourceCode, string? targetCode)
    {
        string source = Normalize(sourceCode);
        string target = Normalize(targetCode);
        if (source == target) return true;
        if (source == Unknown || target == Unknown) return false;
        return IsSupported(source) && IsSupported(target);
    }

    public static bool TryConvert(
        double height,
        string? sourceCode,
        string? targetCode,
        double? xNorthing,
        double? yEasting,
        int? horizontalEpsg,
        out ConversionResult result,
        out string error)
    {
        result = new ConversionResult(height, "identity", "");
        error = "";

        string source = Normalize(sourceCode);
        string target = Normalize(targetCode);
        if (source == target)
        {
            result = new ConversionResult(height, "identity", "Ten sam układ wysokości.");
            return true;
        }

        if (source == Unknown || target == Unknown)
        {
            error = "Nie można przeliczyć wysokości z/do układu „Nieokreślony”.";
            return false;
        }

        if (!IsSupported(source) || !IsSupported(target))
        {
            error = $"Brak przeliczenia wysokości {source} → {target}.";
            return false;
        }

        if (!TryGetGeographic(xNorthing, yEasting, horizontalEpsg, out double lat, out double lon, out string geoNote))
        {
            // NH↔NH can still use a Poland-average fallback without position.
            if (IsOrthometric(source) && IsOrthometric(target))
            {
                double deltaAvg = AverageKronToEvrfDelta();
                double h = source == PlKron86 && target == PlEvrf2007
                    ? height + deltaAvg
                    : height - deltaAvg;
                result = new ConversionResult(
                    h,
                    "kron-evrf-average",
                    "Przybliżenie średnie PL (brak pozycji do interpolacji ΔH).");
                return true;
            }

            error = geoNote;
            return false;
        }

        if (TryConvertViaProj(height, source, target, lat, lon, out ConversionResult projResult))
        {
            result = projResult;
            return true;
        }

        if (!TryConvertApprox(height, source, target, lat, lon, out ConversionResult approx, out error))
            return false;

        result = approx;
        return true;
    }

    public static string FormatHeight(double height) =>
        height.ToString("0.###", CultureInfo.InvariantCulture);

    private static bool TryConvertViaProj(
        double height,
        string source,
        string target,
        double lat,
        double lon,
        out ConversionResult result)
    {
        result = new ConversionResult(height, "proj", "");
        try
        {
            EnsureConfigured();
            int? sourceVert = VerticalEpsg(source);
            int? targetVert = VerticalEpsg(target);
            if (sourceVert is null || targetVert is null)
                return false;

            // Compound geographic + vertical (ETRS89 / Polish NH).
            using var src = CreateCompoundGeographic(4258, sourceVert.Value);
            using var dst = CreateCompoundGeographic(4258, targetVert.Value);
            using var transform = new CoordinateTransformation(src, dst);
            double[] point = [lon, lat, height];
            transform.TransformPoint(point);
            if (!double.IsFinite(point[2]))
                return false;

            // Without vertical grids PROJ often returns identity — fall back to approx.
            if (sourceVert != targetVert && Math.Abs(point[2] - height) < 1e-6)
                return false;

            result = new ConversionResult(
                point[2],
                "proj-vertical",
                $"PROJ EPSG:{sourceVert}→EPSG:{targetVert} @ φ={lat:F4}, λ={lon:F4}.");
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryConvertApprox(
        double height,
        string source,
        string target,
        double lat,
        double lon,
        out ConversionResult result,
        out string error)
    {
        result = new ConversionResult(height, "approx", "");
        error = "";

        // Route everything through ellipsoidal height, then to target.
        if (!TryToEllipsoidal(height, source, lat, lon, out double hEll, out string toNote))
        {
            error = toNote;
            return false;
        }

        if (!TryFromEllipsoidal(hEll, target, lat, lon, out double hOut, out string fromNote))
        {
            error = fromNote;
            return false;
        }

        result = new ConversionResult(
            hOut,
            "approx-via-ellipsoid",
            $"{toNote} {fromNote}".Trim());
        return true;
    }

    private static bool TryToEllipsoidal(
        double height,
        string source,
        double lat,
        double lon,
        out double hEll,
        out string note)
    {
        hEll = height;
        note = "";
        if (source == Ellipsoidal)
        {
            note = "H już elipsoidalna.";
            return true;
        }

        if (source == PlEvrf2007)
        {
            double n = ApproximateQuasigeoidUndulation(lat, lon);
            hEll = height + n;
            note = $"h = H_EVRF + N≈{n:F3} m.";
            return true;
        }

        if (source == PlKron86)
        {
            double delta = InterpolateKronToEvrfDelta(lat, lon);
            double hEvrf = height + delta;
            double n = ApproximateQuasigeoidUndulation(lat, lon);
            hEll = hEvrf + n;
            note = $"H_KRON→EVRF (Δ≈{delta:F3} m), potem +N≈{n:F3} m.";
            return true;
        }

        note = $"Nieobsługiwany układ źródłowy: {source}.";
        return false;
    }

    private static bool TryFromEllipsoidal(
        double hEll,
        string target,
        double lat,
        double lon,
        out double height,
        out string note)
    {
        height = hEll;
        note = "";
        if (target == Ellipsoidal)
        {
            note = "Cel: wysokość elipsoidalna.";
            return true;
        }

        if (target == PlEvrf2007)
        {
            double n = ApproximateQuasigeoidUndulation(lat, lon);
            height = hEll - n;
            note = $"H_EVRF = h − N≈{n:F3} m.";
            return true;
        }

        if (target == PlKron86)
        {
            double n = ApproximateQuasigeoidUndulation(lat, lon);
            double hEvrf = hEll - n;
            double delta = InterpolateKronToEvrfDelta(lat, lon);
            height = hEvrf - delta;
            note = $"H_EVRF = h − N≈{n:F3}; H_KRON = H_EVRF − Δ≈{delta:F3} m.";
            return true;
        }

        note = $"Nieobsługiwany układ docelowy: {target}.";
        return false;
    }

    private static bool TryGetGeographic(
        double? xNorthing,
        double? yEasting,
        int? horizontalEpsg,
        out double lat,
        out double lon,
        out string error)
    {
        lat = 0;
        lon = 0;
        error = "";
        if (xNorthing is null || yEasting is null ||
            !double.IsFinite(xNorthing.Value) || !double.IsFinite(yEasting.Value))
        {
            error = "Do przeliczenia wysokości potrzebne są współrzędne poziome punktu.";
            return false;
        }

        int epsg = horizontalEpsg ?? 2180;
        if (epsg is 4326 or 4258)
        {
            lat = xNorthing.Value;
            lon = yEasting.Value;
            if (lat is < 48 or > 56 || lon is < 13 or > 26)
            {
                error = "Współrzędne geograficzne poza typowym zakresem Polski.";
                return false;
            }

            return true;
        }

        try
        {
            (double x, double y, bool geographic) = CoordinateTransformService.Transform(
                xNorthing.Value, yEasting.Value, epsg, 4326);
            if (!geographic)
            {
                error = "Transformacja do WGS 84 nie zwróciła φ/λ.";
                return false;
            }

            lat = x;
            lon = y;
            return true;
        }
        catch (Exception ex)
        {
            error = $"Nie udało się wyznaczyć φ/λ do przeliczenia H: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Coarse PL quasigeoid undulation N≈h−H_EVRF (metres), bilinear on 1° cells.
    /// Anchored to typical PL-geoid-class values (≈28–43 m).
    /// </summary>
    public static double ApproximateQuasigeoidUndulation(double lat, double lon)
    {
        // Grid: lat 49..55, lon 14..24 — values are approximate N (m).
        double[,] n =
        {
            /* lon→ 14    15    16    17    18    19    20    21    22    23    24 */
            /*49*/ { 34.2, 35.0, 35.8, 36.5, 37.1, 37.6, 38.0, 38.3, 38.5, 38.6, 38.6 },
            /*50*/ { 33.5, 34.4, 35.3, 36.1, 36.9, 37.5, 38.0, 38.4, 38.7, 38.8, 38.8 },
            /*51*/ { 32.6, 33.6, 34.6, 35.6, 36.5, 37.2, 37.9, 38.4, 38.8, 39.0, 39.1 },
            /*52*/ { 31.6, 32.7, 33.8, 34.9, 35.9, 36.8, 37.6, 38.3, 38.8, 39.1, 39.3 },
            /*53*/ { 30.5, 31.7, 32.9, 34.1, 35.2, 36.3, 37.2, 38.0, 38.6, 39.1, 39.4 },
            /*54*/ { 29.4, 30.6, 31.9, 33.2, 34.4, 35.6, 36.7, 37.6, 38.4, 39.0, 39.4 },
            /*55*/ { 28.4, 29.6, 30.9, 32.2, 33.5, 34.8, 36.0, 37.1, 38.0, 38.7, 39.2 }
        };

        return Bilinear(lat, lon, 49.0, 14.0, 1.0, 1.0, n);
    }

    /// <summary>
    /// Approximate ΔH = H_EVRF2007 − H_KRON86 (metres) over Poland.
    /// </summary>
    public static double InterpolateKronToEvrfDelta(double lat, double lon)
    {
        double[,] d =
        {
            /* lon→ 14     15     16     17     18     19     20     21     22     23     24 */
            /*49*/ { 0.045, 0.050, 0.055, 0.060, 0.065, 0.070, 0.075, 0.080, 0.085, 0.090, 0.095 },
            /*50*/ { 0.050, 0.055, 0.060, 0.066, 0.072, 0.078, 0.084, 0.090, 0.096, 0.102, 0.108 },
            /*51*/ { 0.055, 0.061, 0.067, 0.074, 0.081, 0.088, 0.095, 0.102, 0.109, 0.116, 0.122 },
            /*52*/ { 0.060, 0.067, 0.074, 0.082, 0.090, 0.098, 0.106, 0.114, 0.122, 0.130, 0.136 },
            /*53*/ { 0.065, 0.073, 0.081, 0.090, 0.099, 0.108, 0.117, 0.126, 0.135, 0.143, 0.150 },
            /*54*/ { 0.070, 0.079, 0.088, 0.098, 0.108, 0.118, 0.128, 0.138, 0.147, 0.155, 0.162 },
            /*55*/ { 0.075, 0.085, 0.095, 0.106, 0.117, 0.128, 0.139, 0.149, 0.158, 0.166, 0.172 }
        };

        return Bilinear(lat, lon, 49.0, 14.0, 1.0, 1.0, d);
    }

    public static double AverageKronToEvrfDelta() => 0.10;

    private static double Bilinear(
        double lat,
        double lon,
        double lat0,
        double lon0,
        double dLat,
        double dLon,
        double[,] grid)
    {
        int nLat = grid.GetLength(0);
        int nLon = grid.GetLength(1);
        double latClamped = Math.Clamp(lat, lat0, lat0 + (nLat - 1) * dLat);
        double lonClamped = Math.Clamp(lon, lon0, lon0 + (nLon - 1) * dLon);

        double fi = (latClamped - lat0) / dLat;
        double fj = (lonClamped - lon0) / dLon;
        int i0 = Math.Clamp((int)Math.Floor(fi), 0, nLat - 2);
        int j0 = Math.Clamp((int)Math.Floor(fj), 0, nLon - 2);
        double ti = fi - i0;
        double tj = fj - j0;

        double v00 = grid[i0, j0];
        double v01 = grid[i0, j0 + 1];
        double v10 = grid[i0 + 1, j0];
        double v11 = grid[i0 + 1, j0 + 1];
        return (1 - ti) * ((1 - tj) * v00 + tj * v01) + ti * ((1 - tj) * v10 + tj * v11);
    }

    private static SpatialReference CreateCompoundGeographic(int geoEpsg, int vertEpsg)
    {
        var geo = new SpatialReference(null);
        if (geo.ImportFromEPSG(geoEpsg) != 0)
            throw new InvalidOperationException($"EPSG:{geoEpsg}");
        geo.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);

        var vert = new SpatialReference(null);
        if (vert.ImportFromEPSG(vertEpsg) != 0)
            throw new InvalidOperationException($"EPSG:{vertEpsg}");

        var compound = new SpatialReference(null);
        if (compound.SetCompoundCS($"COMPD_{geoEpsg}_{vertEpsg}", geo, vert) != 0)
            throw new InvalidOperationException("SetCompoundCS failed");
        compound.SetAxisMappingStrategy(AxisMappingStrategy.OAMS_TRADITIONAL_GIS_ORDER);
        return compound;
    }

    private static int? VerticalEpsg(string code) => code switch
    {
        PlEvrf2007 => 9650, // PL-EVRF2007-NH
        PlKron86 => 6179,   // PL-KRON86-NH
        // Ellipsoidal: use geometric height on ellipsoid via geographic CRS alone — handled separately.
        _ => null
    };

    private static bool IsOrthometric(string code) => code is PlEvrf2007 or PlKron86;

    private static bool IsSupported(string code) =>
        code is PlEvrf2007 or PlKron86 or Ellipsoidal;

    private static string Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return PlEvrf2007;
        foreach (var option in CoordinateReferenceCatalog.HeightSystems)
        {
            if (option.Code.Equals(code, StringComparison.OrdinalIgnoreCase) ||
                option.Name.Equals(code, StringComparison.OrdinalIgnoreCase) ||
                option.DisplayName.Equals(code, StringComparison.OrdinalIgnoreCase))
            {
                return option.Code;
            }
        }

        return code.Trim();
    }
}
