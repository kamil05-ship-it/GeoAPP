using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models.Analysis;

namespace GeoAPP.Services;

/// <summary>
/// Metody niwelacji poza klasycznym ciągiem BS/FS: w przód, precyzyjna (tam–powrót),
/// powierzchniowa, hydrostatyczna, barometryczna, GNSS/EVRF, laserowa, fotogrametryczna/DSM,
/// różnicowa / wzajemna / przez przeszkodę / przez rzekę.
/// </summary>
public static class LevelingMethodsCalculator
{
    public enum GeometricKind
    {
        ChainBsFs,
        Forward,
        FromCenter,
        Technical,
        PreciseDoubleRun,
        Surface
    }

    public readonly record struct HeightPoint(string Point, double H, string Note = "");

    public readonly record struct MethodResult(
        IReadOnlyList<HeightPoint> Heights,
        double? DeltaH,
        string MethodName,
        string Summary,
        string Protocol);

    // ── Geometryczna: w przód ────────────────────────────────────────────────
    /// <summary>Niwelacja w przód: H_P = H_A + i − odczyt (łatа na punkcie nowym).</summary>
    public static MethodResult Forward(
        string knownPoint, double knownHeight,
        double instrumentHeight,
        string targetPoint, double staffReading)
    {
        if (!double.IsFinite(knownHeight) || !double.IsFinite(instrumentHeight) || !double.IsFinite(staffReading))
            throw new ArgumentException("H, i oraz odczyt muszą być liczbami.");
        double h = knownHeight + instrumentHeight - staffReading;
        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja w przód");
        proto.AppendLine($"H_A={knownHeight:F4}  i={instrumentHeight:F3}  odczyt={staffReading:F4}");
        proto.AppendLine($"H_P = H_A + i − odczyt = {h:F4} m");
        return new MethodResult(
            [new HeightPoint(knownPoint, knownHeight, "stały"), new HeightPoint(targetPoint, h)],
            h - knownHeight,
            "W przód",
            $"Niwelacja w przód — {targetPoint}: H={h:F4} m",
            proto.ToString());
    }

    // ── Ze środka (jawnie BS/FS na stanowisku) ───────────────────────────────
    /// <summary>Ze środka: ΔH = BS − FS, H_B = H_A + ΔH (instrument między A i B).</summary>
    public static MethodResult FromCenter(
        string pointA, double heightA,
        string pointB,
        double backsight, double foresight,
        double? distanceA = null, double? distanceB = null)
    {
        if (!double.IsFinite(heightA) || !double.IsFinite(backsight) || !double.IsFinite(foresight))
            throw new ArgumentException("H, BS i FS muszą być liczbami.");
        double dh = backsight - foresight;
        double hb = heightA + dh;
        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja ze środka");
        proto.AppendLine($"A={pointA} H={heightA:F4}  BS={backsight:F4}  FS={foresight:F4}");
        if (distanceA is > 0 && distanceB is > 0)
        {
            double imbalance = Math.Abs(distanceA.Value - distanceB.Value);
            proto.AppendLine($"d_A={distanceA:F2}  d_B={distanceB:F2}  |d_A−d_B|={imbalance:F2} m");
        }
        proto.AppendLine($"ΔH={dh:F4}  →  H_B={hb:F4} m");
        return new MethodResult(
            [new HeightPoint(pointA, heightA, "stały"), new HeightPoint(pointB, hb)],
            dh,
            "Ze środka",
            $"Ze środka — {pointB}: H={hb:F4} m (ΔH={dh:F4})",
            proto.ToString());
    }

    // ── Techniczna: ciąg + dopuszczalne f_h ──────────────────────────────────
    /// <summary>
    /// Niwelacja techniczna: ciąg BS/FS + kontrola f_h ≤ ±c·√L [mm]
    /// (domyślnie c=20 — typowa tolerancja techniczna PL).
    /// </summary>
    public static MethodResult Technical(
        string startPoint, double startHeight,
        IReadOnlyList<LevelingCalculator.Sight> sights,
        string? endPoint = null,
        double? endHeight = null,
        double toleranceCoeffMmPerSqrtKm = 20.0)
    {
        var chain = LevelingCalculator.Calculate(startPoint, startHeight, sights, endPoint, endHeight);
        double Lkm = Math.Max(chain.TotalDistance, 1e-6) / 1000.0;
        double fDopMm = toleranceCoeffMmPerSqrtKm * Math.Sqrt(Lkm);
        double fMm = Math.Abs(chain.Misclosure) * 1000.0;
        bool ok = endHeight is null || fMm <= fDopMm + 1e-9;
        var heights = chain.Heights
            .Select(h => new HeightPoint(h.Point, h.H, h.IsFixed ? "stały" : $"v={h.Correction * 1000:F2} mm"))
            .ToList();
        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja techniczna");
        proto.AppendLine(chain.Protocol);
        proto.AppendLine($"f_h={fMm:F2} mm  f_dop=±{fDopMm:F2} mm (c={toleranceCoeffMmPerSqrtKm:F0}√L, L={Lkm:F3} km)");
        proto.AppendLine(ok ? "Domknięcie w tolerancji." : "PRZEKROCZENIE tolerancji technicznej.");
        return new MethodResult(
            heights,
            chain.SumDeltaH,
            "Techniczna",
            ok
                ? $"Techniczna OK — f_h={fMm:F2}≤{fDopMm:F2} mm"
                : $"Techniczna: f_h={fMm:F2} mm > f_dop={fDopMm:F2} mm",
            proto.ToString());
    }

    // ── Precyzyjna: tam i powrót ─────────────────────────────────────────────
    /// <summary>
    /// Precyzyjna (podwójny przebieg): średnia z ΔH_tam i −ΔH_powrót;
    /// rozbieżność d=ΔH_tam+ΔH_powrót kontrolowana względem ±c·√L.
    /// </summary>
    public static MethodResult PreciseDoubleRun(
        string startPoint, double startHeight,
        string endPoint,
        double deltaHForward,
        double deltaHBack,
        double distanceMeters,
        double toleranceCoeffMmPerSqrtKm = 4.0)
    {
        if (!double.IsFinite(deltaHForward) || !double.IsFinite(deltaHBack) || !(distanceMeters > 0))
            throw new ArgumentException("ΔH tam/powrót i L muszą być poprawne.");
        double discordance = deltaHForward + deltaHBack; // powinno ≈ 0
        double meanDh = 0.5 * (deltaHForward - deltaHBack);
        double endH = startHeight + meanDh;
        double Lkm = distanceMeters / 1000.0;
        double fDopMm = toleranceCoeffMmPerSqrtKm * Math.Sqrt(Math.Max(Lkm, 1e-9));
        double dMm = Math.Abs(discordance) * 1000.0;
        bool ok = dMm <= fDopMm + 1e-9;
        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja precyzyjna (tam–powrót)");
        proto.AppendLine($"ΔH_tam={deltaHForward:F5}  ΔH_powrót={deltaHBack:F5}");
        proto.AppendLine($"d=ΔH_tam+ΔH_powrót={discordance:F5} m ({dMm:F2} mm)");
        proto.AppendLine($"ΔH_śr={meanDh:F5}  L={distanceMeters:F1} m  f_dop=±{fDopMm:F2} mm (c={toleranceCoeffMmPerSqrtKm:F1})");
        proto.AppendLine(ok ? "Rozbieżność w tolerancji." : "PRZEKROCZENIE tolerancji precyzyjnej.");
        return new MethodResult(
            [
                new HeightPoint(startPoint, startHeight, "stały"),
                new HeightPoint(endPoint, endH, ok ? "śr. tam–powrót" : "poza tolerancją")
            ],
            meanDh,
            "Precyzyjna",
            ok
                ? $"Precyzyjna OK — {endPoint}: H={endH:F5} m (d={dMm:F2} mm)"
                : $"Precyzyjna: d={dMm:F2} mm > f_dop={fDopMm:F2} mm; H≈{endH:F5}",
            proto.ToString());
    }

    // ── Powierzchniowa ───────────────────────────────────────────────────────
    public readonly record struct SurfaceSight(string Point, double Foresight, double? Distance = null);

    /// <summary>
    /// Powierzchniowa: ze stanowiska z BS na punkt znany — wiele FS (łatа na pikietach).
    /// H_i = H_A + BS − FS_i.
    /// </summary>
    public static MethodResult Surface(
        string knownPoint, double knownHeight,
        double backsight,
        string stationLabel,
        IReadOnlyList<SurfaceSight> foresights)
    {
        if (!(foresights?.Count > 0))
            throw new ArgumentException("Brak odczytów powierzchniowych FS.");
        if (!double.IsFinite(knownHeight) || !double.IsFinite(backsight))
            throw new ArgumentException("H i BS muszą być liczbami.");

        double hi = knownHeight + backsight; // wysokość osi celowej
        var heights = new List<HeightPoint> { new(knownPoint, knownHeight, "stały") };
        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja powierzchniowa");
        proto.AppendLine($"Stanowisko {stationLabel}: H_A={knownHeight:F4} BS={backsight:F4} → H_osi={hi:F4}");
        foreach (var s in foresights)
        {
            if (!double.IsFinite(s.Foresight))
                throw new ArgumentException($"FS {s.Point} nieprawidłowy.");
            double h = hi - s.Foresight;
            heights.Add(new HeightPoint(s.Point, h, s.Distance is > 0 ? $"d={s.Distance:F1}" : ""));
            proto.AppendLine($"  {s.Point}: FS={s.Foresight:F4} → H={h:F4}");
        }
        return new MethodResult(
            heights, null, "Powierzchniowa",
            $"Powierzchniowa — n={foresights.Count} pikiet ze st. {stationLabel}",
            proto.ToString());
    }

    // ── Hydrostatyczna ───────────────────────────────────────────────────────
    /// <summary>
    /// Hydrostatyczna (naczynia połączone): ΔH = (h₁ − h₂) + kor. temperaturowa.
    /// kor ≈ α · ΔT · L  (α ≈ 0.00018 /°C dla wody — uproszczenie inżynierskie).
    /// </summary>
    public static MethodResult Hydrostatic(
        string pointA, double heightA,
        string pointB,
        double readingA, double readingB,
        double? deltaTempCelsius = null,
        double? hoseLengthMeters = null,
        double thermalExpansionPerC = 0.00018)
    {
        if (!double.IsFinite(heightA) || !double.IsFinite(readingA) || !double.IsFinite(readingB))
            throw new ArgumentException("H i odczyty hydrostatyczne muszą być liczbami.");
        double dhRaw = readingA - readingB;
        double thermal = 0;
        if (deltaTempCelsius is not null && hoseLengthMeters is > 0)
            thermal = thermalExpansionPerC * deltaTempCelsius.Value * hoseLengthMeters.Value;
        double dh = dhRaw + thermal;
        double hb = heightA + dh;
        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja hydrostatyczna");
        proto.AppendLine($"odczyt_A={readingA:F5}  odczyt_B={readingB:F5}  ΔH_surowy={dhRaw:F5}");
        if (thermal != 0)
            proto.AppendLine($"kor. temp. α·ΔT·L={thermal:F6} m (ΔT={deltaTempCelsius:F2} °C, L={hoseLengthMeters:F1} m)");
        proto.AppendLine($"H_B={hb:F5} m");
        return new MethodResult(
            [new HeightPoint(pointA, heightA, "stały"), new HeightPoint(pointB, hb)],
            dh, "Hydrostatyczna",
            $"Hydrostatyczna — {pointB}: H={hb:F5} m (ΔH={dh:F5})",
            proto.ToString());
    }

    // ── Barometryczna ────────────────────────────────────────────────────────
    /// <summary>
    /// Barometryczna (wzór hipsometryczny):
    /// ΔH = (R·T_śr / (g·M)) · ln(P₁/P₂) ≈ 18400 · (1+αt) · log10(P₁/P₂) [m] (Babinet uprosz.).
    /// </summary>
    public static MethodResult Barometric(
        string pointA, double heightA,
        string pointB,
        double pressureA_hPa, double pressureB_hPa,
        double meanTempCelsius = 15.0)
    {
        if (!(pressureA_hPa > 0) || !(pressureB_hPa > 0))
            throw new ArgumentException("Ciśnienia muszą być dodatnie [hPa].");
        if (!double.IsFinite(heightA))
            throw new ArgumentException("H_A nieprawidłowa.");

        // Klasyczny wzór Babineta (przybliżenie terenowe)
        double alpha = 1.0 / 273.0;
        double dh = 18400.0 * (1.0 + alpha * meanTempCelsius) *
                    Math.Log10(pressureA_hPa / pressureB_hPa);
        double hb = heightA + dh;
        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja barometryczna (Babinet)");
        proto.AppendLine($"P_A={pressureA_hPa:F2} hPa  P_B={pressureB_hPa:F2} hPa  t_śr={meanTempCelsius:F1} °C");
        proto.AppendLine($"ΔH={dh:F3} m  →  H_B={hb:F3} m");
        proto.AppendLine("Uwaga: metoda przybliżona — nie do osnowy precyzyjnej.");
        return new MethodResult(
            [new HeightPoint(pointA, heightA, "stały"), new HeightPoint(pointB, hb)],
            dh, "Barometryczna",
            $"Barometryczna — {pointB}: H={hb:F3} m (ΔH={dh:F3})",
            proto.ToString());
    }

    // ── Satelitarna / GNSS ───────────────────────────────────────────────────
    /// <summary>
    /// GNSS: h elipsoidalna → H ortometryczna (EVRF/KRON) przez HeightSystemConversionService,
    /// albo różnica dwóch h elipsoidalnych z tą samą geoidą.
    /// </summary>
    public static MethodResult GnssSatellite(
        string point,
        double ellipsoidalHeight,
        double? xNorthing,
        double? yEasting,
        int? horizontalEpsg,
        string targetHeightSystem = HeightSystemConversionService.PlEvrf2007)
    {
        if (!HeightSystemConversionService.TryConvert(
                ellipsoidalHeight,
                HeightSystemConversionService.Ellipsoidal,
                targetHeightSystem,
                xNorthing, yEasting, horizontalEpsg,
                out var conv, out string err))
            throw new InvalidOperationException("GNSS→H: " + err);

        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja satelitarna / GNSS");
        proto.AppendLine($"h={ellipsoidalHeight:F4} m (elipsoidalna) → H={conv.Height:F4} m ({targetHeightSystem})");
        proto.AppendLine($"Metoda: {conv.Method}");
        if (!string.IsNullOrWhiteSpace(conv.Notes))
            proto.AppendLine(conv.Notes);
        return new MethodResult(
            [new HeightPoint(point, conv.Height, targetHeightSystem)],
            null, "GNSS / satelitarna",
            $"GNSS — {point}: H={conv.Height:F4} m ({targetHeightSystem}, {conv.Method})",
            proto.ToString());
    }

    /// <summary>Różnica wysokości GNSS między dwoma punktami (ta sama rama wysokości).</summary>
    public static MethodResult GnssDifferential(
        string pointA, double ellipsoidalA,
        string pointB, double ellipsoidalB,
        double? xA, double? yA, int? epsgA,
        double? xB, double? yB, int? epsgB,
        string targetHeightSystem = HeightSystemConversionService.PlEvrf2007)
    {
        var a = GnssSatellite(pointA, ellipsoidalA, xA, yA, epsgA, targetHeightSystem);
        var b = GnssSatellite(pointB, ellipsoidalB, xB, yB, epsgB, targetHeightSystem);
        double ha = a.Heights[0].H;
        double hb = b.Heights[0].H;
        double dh = hb - ha;
        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja satelitarna różnicowa (GNSS)");
        proto.Append(a.Protocol);
        proto.Append(b.Protocol);
        proto.AppendLine($"ΔH_B−A={dh:F4} m");
        return new MethodResult(
            [new HeightPoint(pointA, ha, targetHeightSystem), new HeightPoint(pointB, hb, targetHeightSystem)],
            dh, "GNSS różnicowa",
            $"GNSS ΔH {pointA}→{pointB}={dh:F4} m",
            proto.ToString());
    }

    // ── Laserowa ─────────────────────────────────────────────────────────────
    /// <summary>
    /// Niwelator laserowy (płaszczyzna): H_P = H_lasera − odczyt (lub + przy odwróconej łacie).
    /// </summary>
    public static MethodResult LaserPlane(
        string laserRefPoint, double laserPlaneHeight,
        string targetPoint, double staffReading,
        bool invertedStaff = false)
    {
        if (!double.IsFinite(laserPlaneHeight) || !double.IsFinite(staffReading))
            throw new ArgumentException("H lasera i odczyt muszą być liczbami.");
        double h = invertedStaff
            ? laserPlaneHeight + staffReading
            : laserPlaneHeight - staffReading;
        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja laserowa (płaszczyzna)");
        proto.AppendLine($"H_płaszczyzny={laserPlaneHeight:F4}  odczyt={staffReading:F4}  odwrócona={invertedStaff}");
        proto.AppendLine($"H_P={h:F4} m");
        return new MethodResult(
            [
                new HeightPoint(laserRefPoint, laserPlaneHeight, "płaszczyzna"),
                new HeightPoint(targetPoint, h)
            ],
            h - laserPlaneHeight, "Laserowa",
            $"Laserowa — {targetPoint}: H={h:F4} m",
            proto.ToString());
    }

    // ── Fotogrametryczna / DSM–DTM ───────────────────────────────────────────
    /// <summary>H z próbki DSM/DTM (HeightGrid) w punkcie mapy.</summary>
    public static MethodResult FromDemSample(
        string point, double x, double y,
        HeightGrid grid,
        string productLabel = "DSM/DTM")
    {
        if (!grid.TrySample(x, y, out double h))
            throw new InvalidOperationException(
                $"Brak wartości {productLabel} w ({x.ToString("F3", CultureInfo.InvariantCulture)}, {y.ToString("F3", CultureInfo.InvariantCulture)}).");
        var proto = new StringBuilder();
        proto.AppendLine($"Niwelacja fotogrametryczna / {productLabel}");
        proto.AppendLine($"Punkt {point}: X={x:F3} Y={y:F3} → H={h:F4} m");
        proto.AppendLine($"Źródło siatki: {grid.Source}  cell={grid.CellSize:F3}  zakres H=[{grid.MinH:F2}; {grid.MaxH:F2}]");
        return new MethodResult(
            [new HeightPoint(point, h, productLabel)],
            null, "Fotogrametryczna / DSM-DTM",
            $"{productLabel} — {point}: H={h:F4} m",
            proto.ToString());
    }

    /// <summary>Wiele punktów z tej samej siatki DEM.</summary>
    public static MethodResult FromDemSamples(
        IReadOnlyList<(string Point, double X, double Y)> points,
        HeightGrid grid,
        string productLabel = "DSM/DTM")
    {
        if (points.Count == 0)
            throw new ArgumentException("Brak punktów do próbki DEM.");
        var heights = new List<HeightPoint>();
        var proto = new StringBuilder();
        proto.AppendLine($"Niwelacja fotogrametryczna / {productLabel} (n={points.Count})");
        int miss = 0;
        foreach (var (pt, x, y) in points)
        {
            if (!grid.TrySample(x, y, out double h))
            {
                miss++;
                proto.AppendLine($"  {pt}: BRAK wartości");
                continue;
            }
            heights.Add(new HeightPoint(pt, h, productLabel));
            proto.AppendLine($"  {pt}: H={h:F4}");
        }
        if (heights.Count == 0)
            throw new InvalidOperationException("Żaden punkt nie trafił w siatkę DEM.");
        return new MethodResult(
            heights, null, "Fotogrametryczna / DSM-DTM",
            $"{productLabel}: {heights.Count} OK, {miss} poza siatką",
            proto.ToString());
    }

    // ── Różnicowa / wzajemna / przeszkoda / rzeka ─────────────────────────────
    /// <summary>
    /// Niwelacja wzajemna (przez przeszkodę / rzekę): dwa stanowiska A i B,
    /// odczyty wzajemne a₁ (A→łatа B), b₁ (B→łatа A) oraz opcjonalnie a₂, b₂ (zamiana łat).
    /// ΔH = ½[(i_A − a) − (i_B − b)] eliminuje refrakcję przy równych odległościach.
    /// </summary>
    public static MethodResult ReciprocalObstacle(
        string pointA, double heightA, double instrumentA,
        string pointB, double instrumentB,
        double readingTowardB, // odczyt na łacie przy B ze st. A
        double readingTowardA, // odczyt na łacie przy A ze st. B
        double? distanceMeters = null,
        double? readingTowardB2 = null,
        double? readingTowardA2 = null)
    {
        if (!double.IsFinite(heightA) || !double.IsFinite(instrumentA) || !double.IsFinite(instrumentB) ||
            !double.IsFinite(readingTowardB) || !double.IsFinite(readingTowardA))
            throw new ArgumentException("Wszystkie odczyty wzajemne muszą być liczbami.");

        // H_osi_A = H_A + i_A;  H_B' = H_osi_A − readingTowardB
        // H_osi_B = H_B + i_B;  H_A' = H_osi_B − readingTowardA  → niespójne bez znanego H_B
        // Klasycznie: ΔH_AB = (i_A − r_B) − (i_B − r_A) = i_A − i_B − r_B + r_A
        // przy jednym cyklu; przy dwóch cyklach (zamiana) — średnia.
        double dh1 = (instrumentA - readingTowardB) - (instrumentB - readingTowardA);
        double dh = dh1;
        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja wzajemna / przez przeszkodę / przez rzekę");
        proto.AppendLine($"A={pointA} H={heightA:F4} i_A={instrumentA:F3}");
        proto.AppendLine($"B={pointB} i_B={instrumentB:F3}");
        proto.AppendLine($"odczyt A→B={readingTowardB:F4}  B→A={readingTowardA:F4}");
        proto.AppendLine($"ΔH₁={dh1:F5} m");
        if (readingTowardB2 is not null && readingTowardA2 is not null)
        {
            double dh2 = (instrumentA - readingTowardB2.Value) - (instrumentB - readingTowardA2.Value);
            dh = 0.5 * (dh1 + dh2);
            proto.AppendLine($"odczyt₂ A→B={readingTowardB2:F4}  B→A={readingTowardA2:F4}  ΔH₂={dh2:F5}");
            proto.AppendLine($"ΔH_śr={dh:F5} m");
        }
        if (distanceMeters is > 0)
            proto.AppendLine($"L≈{distanceMeters:F1} m (zalecane równe ramiona)");
        double hb = heightA + dh;
        proto.AppendLine($"H_B={hb:F5} m");
        return new MethodResult(
            [new HeightPoint(pointA, heightA, "stały"), new HeightPoint(pointB, hb, "wzajemna")],
            dh, "Wzajemna / przeszkoda / rzeka",
            $"Wzajemna — {pointB}: H={hb:F5} m (ΔH={dh:F5})",
            proto.ToString());
    }

    /// <summary>
    /// Niwelacja różnicowa: ΔH = (H_B − H_A) z dwóch niezależnych ciągów / pomiarów
    /// albo bezpośrednio z pary przewyższeń obserwowanych.
    /// </summary>
    public static MethodResult Differential(
        string pointA, double heightA,
        string pointB, double heightBObservedOrDerived)
    {
        if (!double.IsFinite(heightA) || !double.IsFinite(heightBObservedOrDerived))
            throw new ArgumentException("H_A i H_B muszą być liczbami.");
        double dh = heightBObservedOrDerived - heightA;
        var proto = new StringBuilder();
        proto.AppendLine("Niwelacja różnicowa");
        proto.AppendLine($"H_A={heightA:F4}  H_B={heightBObservedOrDerived:F4}  ΔH={dh:F4}");
        return new MethodResult(
            [
                new HeightPoint(pointA, heightA, "ref"),
                new HeightPoint(pointB, heightBObservedOrDerived, "różnicowa")
            ],
            dh, "Różnicowa",
            $"Różnicowa ΔH {pointA}→{pointB}={dh:F4} m",
            proto.ToString());
    }
}
