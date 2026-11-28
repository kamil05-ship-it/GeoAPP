using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GeoAPP.Services;

/// <summary>
/// Raporty klasyczne po wyrównaniu: m₀, elipsy błędów punktów, protokół tekstowy.
/// </summary>
public static class ClassicalReportBuilder
{
    public readonly record struct ErrorEllipse(
        string PointNumber,
        double SemiMajorMeters,
        double SemiMinorMeters,
        double OrientationRadians,
        double Mx,
        double My,
        double Mp);

    public readonly record struct Report(
        double Sigma0,
        int ObservationCount,
        int UnknownCount,
        int Redundancy,
        IReadOnlyList<ErrorEllipse> Ellipses,
        string ProtocolText,
        string Summary);

    public static Report BuildFromAdjustment(
        NetworkLeastSquaresAdjuster.Result adjustment,
        IReadOnlyList<NetworkLeastSquaresAdjuster.Point> points,
        IReadOnlyList<NetworkLeastSquaresAdjuster.Observation> observations)
    {
        var (ellipses, _) = NetworkLeastSquaresAdjuster.ComputeErrorEllipses(
            points, observations, adjustment.Sigma0);

        var sb = new StringBuilder();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine("  PROTOKÓŁ WYRÓWNANIA OSNÓWY (MNW)");
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine($"Data: {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine();
        sb.AppendLine("1. STATYSTYKI");
        sb.AppendLine($"   Liczba obserwacji n = {adjustment.ObservationCount}");
        sb.AppendLine($"   Liczba niewiadomych u = {adjustment.UnknownCount}");
        sb.AppendLine($"   Liczba nadliczbowych r = {adjustment.Redundancy}");
        sb.AppendLine($"   Błąd średni jednostki wagowej m₀ = {adjustment.Sigma0.ToString("F5", CultureInfo.InvariantCulture)}");
        sb.AppendLine();
        sb.AppendLine("2. WSPÓŁRZĘDNE WYRÓWNANE");
        sb.AppendLine("   Nr        X [m]          Y [m]          ΔX [m]     ΔY [m]   Stały");
        foreach (var p in adjustment.Points)
        {
            sb.AppendLine(
                $"   {p.Number,-8} {p.X,12:F4}  {p.Y,12:F4}  {p.Dx,9:F4} {p.Dy,9:F4}  {(p.IsFixed ? "tak" : "nie")}");
        }

        sb.AppendLine();
        sb.AppendLine("3. RESIDUA OBSERWACJI (v)");
        var lpFlags = new List<string>();
        foreach (var r in adjustment.Residuals)
        {
            string kind = r.Kind switch
            {
                NetworkLeastSquaresAdjuster.ObservationKind.Distance => "odl.",
                NetworkLeastSquaresAdjuster.ObservationKind.HorizontalAngle => "kąt",
                NetworkLeastSquaresAdjuster.ObservationKind.Direction => "kier.",
                _ => "?"
            };
            string lpMark = "";
            if (r.Kind is NetworkLeastSquaresAdjuster.ObservationKind.HorizontalAngle
                    or NetworkLeastSquaresAdjuster.ObservationKind.Direction)
            {
                double absGon = Math.Abs(r.Correction) * 200.0 / Math.PI;
                if (absGon >= 200.0 - AngleControlChecker.DefaultLpToleranceGon)
                {
                    lpMark = "  ⚠ L↔P (~200ᵍ)";
                    lpFlags.Add($"{r.Station}→{r.Target}: v={absGon:F2}ᵍ");
                }
            }

            sb.AppendLine(
                $"   {kind} {r.Station}→{r.Target}" +
                (r.Reference is null ? "" : $" (ref {r.Reference})") +
                $"  v={r.Correction.ToString("G6", CultureInfo.InvariantCulture)}  σ={r.Sigma.ToString("G4", CultureInfo.InvariantCulture)}" +
                lpMark);
        }

        sb.AppendLine();
        sb.AppendLine("3a. WYKRYCIE ZAMIANY L↔P (~200ᵍ) NA OSNÓWIE");
        if (lpFlags.Count == 0)
            sb.AppendLine("   Brak residuów kątowych bliskich ±200ᵍ.");
        else
        {
            foreach (string flag in lpFlags)
                sb.AppendLine($"   ⚠ {flag}");
        }

        sb.AppendLine();
        sb.AppendLine("4. ELIPSY BŁĘDÓW PUNKTÓW (1σ)");
        sb.AppendLine("   Nr        a [m]      b [m]      φ [ᵍ]     mX [m]    mY [m]    mP [m]");
        foreach (ErrorEllipse e in ellipses)
        {
            double phiGon = e.OrientationRadians * 200.0 / Math.PI;
            sb.AppendLine(
                $"   {e.PointNumber,-8} {e.SemiMajorMeters,8:F4}  {e.SemiMinorMeters,8:F4}  {phiGon,8:F2}  " +
                $"{e.Mx,8:F4}  {e.My,8:F4}  {e.Mp,8:F4}");
        }

        sb.AppendLine();
        sb.AppendLine("═══════════════════════════════════════════");
        sb.AppendLine($"Koniec protokołu. {adjustment.Summary}");

        return new Report(
            adjustment.Sigma0,
            adjustment.ObservationCount,
            adjustment.UnknownCount,
            adjustment.Redundancy,
            ellipses,
            sb.ToString(),
            $"Raport klasyczny — m₀={adjustment.Sigma0:F4}, elipsy={ellipses.Count}, r={adjustment.Redundancy}");
    }

    /// <summary>Buduje uproszczony raport z gotowych elips (np. gdy Qxx już policzone).</summary>
    public static string FormatEllipsesTable(IReadOnlyList<ErrorEllipse> ellipses)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Nr | a [m] | b [m] | φ [ᵍ] | mP [m]");
        foreach (ErrorEllipse e in ellipses)
        {
            double phiGon = e.OrientationRadians * 200.0 / Math.PI;
            sb.AppendLine(
                $"{e.PointNumber} | {e.SemiMajorMeters:F4} | {e.SemiMinorMeters:F4} | {phiGon:F2} | {e.Mp:F4}");
        }

        return sb.ToString();
    }
}
