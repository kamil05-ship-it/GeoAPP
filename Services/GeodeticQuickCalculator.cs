using System;
using System.Globalization;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Kalkulator geodezyjny „szybki”: azymut, długość, zadanie odwrotne, zasłona (offset).
/// </summary>
public static class GeodeticQuickCalculator
{
    public readonly record struct InverseResult(
        double Distance,
        double AzimuthRadians,
        double BearingRadians,
        string Protocol,
        string Summary);

    public readonly record struct ForwardResult(
        double X,
        double Y,
        string Protocol,
        string Summary);

    public readonly record struct OffsetResult(
        double X,
        double Y,
        string Protocol,
        string Summary);

    /// <summary>Zadanie odwrotne: z A(X,Y) do B → odległość + azymut (od północy, zgodnie z ruchem wskazówek? — geodezyjny od północy w prawo).</summary>
    public static InverseResult Inverse(double ax, double ay, double bx, double by)
    {
        double dx = bx - ax;
        double dy = by - ay;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist < 1e-12)
            throw new InvalidOperationException("Punkty pokrywają się.");

        double az = Math.Atan2(dy, dx); // X-north, Y-east → azymut od północy
        if (az < 0) az += 2 * Math.PI;

        var sb = new StringBuilder();
        sb.AppendLine("Zadanie odwrotne A→B");
        sb.AppendLine($"A=({ax:F4}; {ay:F4})  B=({bx:F4}; {by:F4})");
        sb.AppendLine($"dX={dx:F4}  dY={dy:F4}");
        sb.AppendLine($"D = {dist:F4} m");
        sb.AppendLine($"Azymut = {az * 200.0 / Math.PI:F4}ᵍ  ({az * 180.0 / Math.PI:F4}°)");

        return new InverseResult(dist, az, az, sb.ToString(),
            $"Odwrotne: D={dist:F3} m, Az={az * 200.0 / Math.PI:F2}ᵍ");
    }

    /// <summary>Zadanie wprost: z A + azymut + odległość → B.</summary>
    public static ForwardResult Forward(double ax, double ay, double azimuthRadians, double distance)
    {
        if (!(distance >= 0) || !double.IsFinite(distance))
            throw new ArgumentException("Odległość musi być nieujemna.");
        double bx = ax + distance * Math.Cos(azimuthRadians);
        double by = ay + distance * Math.Sin(azimuthRadians);
        var sb = new StringBuilder();
        sb.AppendLine("Zadanie wprost A + Az + D → B");
        sb.AppendLine($"A=({ax:F4}; {ay:F4})");
        sb.AppendLine($"Az={azimuthRadians * 200.0 / Math.PI:F4}ᵍ  D={distance:F4} m");
        sb.AppendLine($"B=({bx:F4}; {by:F4})");
        return new ForwardResult(bx, by, sb.ToString(),
            $"Wprost: B=({bx:F3}; {by:F3})");
    }

    /// <summary>
    /// Zasłona / offset: punkt w odległości d wzdłuż AB oraz offset poprzeczny
    /// (dodatni = w lewo patrząc z A do B).
    /// </summary>
    public static OffsetResult OffsetAlong(
        double ax, double ay, double bx, double by,
        double distanceAlong, double offsetLeft)
    {
        double dx = bx - ax, dy = by - ay;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-12)
            throw new InvalidOperationException("Baza AB ma zerową długość.");
        double ux = dx / len, uy = dy / len;
        // lewo: obrót o +90° w układzie X-north/Y-east → (-uy, ux)? 
        // wektor kierunku (ux,uy); lewo = (-uy, ux) dla CCW from north...
        // Od A do B: kierunek (dx,dy). Lewo = (-dy, dx)/len w kartezjańskim Y-up;
        // tu X=north, Y=east → lewo = (-uy, ux).
        double lx = -uy, ly = ux;
        double x = ax + ux * distanceAlong + lx * offsetLeft;
        double y = ay + uy * distanceAlong + ly * offsetLeft;

        var sb = new StringBuilder();
        sb.AppendLine("Zasłona / offset od bazy AB");
        sb.AppendLine($"A=({ax:F4}; {ay:F4})  B=({bx:F4}; {by:F4})  |AB|={len:F4}");
        sb.AppendLine($"wzdłuż={distanceAlong:F4} m  offset L={offsetLeft:F4} m");
        sb.AppendLine($"P=({x:F4}; {y:F4})");
        return new OffsetResult(x, y, sb.ToString(),
            $"Zasłona: P=({x:F3}; {y:F3})");
    }

    public static string FormatAngle(double radians, bool useGons) =>
        useGons
            ? (radians * 200.0 / Math.PI).ToString("F4", CultureInfo.InvariantCulture)
            : (radians * 180.0 / Math.PI).ToString("F5", CultureInfo.InvariantCulture);
}
