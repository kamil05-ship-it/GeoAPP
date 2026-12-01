using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeoAPP.Models.Exchange;

namespace GeoAPP.Services.Exchange;

public sealed class QuantityRow
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Kind { get; init; } = "";
    public string LevelName { get; init; } = "";
    public double AreaM2 { get; init; }
    public double HeightM { get; init; }
    public double VolumeM3 { get; init; }
}

/// <summary>Zestawienie ilości brył / rooms (schedule lite).</summary>
public static class QuantityScheduleService
{
    public static List<QuantityRow> Build(BimLiteDocument doc)
    {
        var levelNames = doc.Levels.ToDictionary(l => l.Id, l => l.Name, StringComparer.OrdinalIgnoreCase);
        var rows = new List<QuantityRow>();
        foreach (BimSolid s in doc.Solids)
        {
            levelNames.TryGetValue(s.LevelId ?? "", out string? ln);
            rows.Add(new QuantityRow
            {
                Id = s.Id,
                Name = s.Name,
                Kind = s.Kind.ToString(),
                LevelName = ln ?? "",
                AreaM2 = s.PlanArea(),
                HeightM = s.Height,
                VolumeM3 = s.Volume()
            });
        }
        foreach (BimRoom r in doc.Rooms)
        {
            levelNames.TryGetValue(r.LevelId ?? "", out string? ln);
            rows.Add(new QuantityRow
            {
                Id = r.Id,
                Name = r.Name,
                Kind = "Room",
                LevelName = ln ?? "",
                AreaM2 = r.Area(),
                HeightM = 0,
                VolumeM3 = 0
            });
        }
        return rows;
    }

    public static string ToCsv(IReadOnlyList<QuantityRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id;Name;Kind;Level;Area_m2;Height_m;Volume_m3");
        foreach (QuantityRow r in rows)
        {
            sb.Append(Esc(r.Id)).Append(';')
              .Append(Esc(r.Name)).Append(';')
              .Append(Esc(r.Kind)).Append(';')
              .Append(Esc(r.LevelName)).Append(';')
              .Append(F(r.AreaM2)).Append(';')
              .Append(F(r.HeightM)).Append(';')
              .Append(F(r.VolumeM3)).AppendLine();
        }
        return sb.ToString();
    }

    public static string ToTextReport(BimLiteDocument doc, IReadOnlyList<QuantityRow>? rows = null)
    {
        rows ??= Build(doc);
        var sb = new StringBuilder();
        sb.AppendLine("GeoAPP — Quantity schedule lite (as-built)");
        sb.AppendLine($"CRS: {doc.Anchors.CrsCode} · H: {doc.Anchors.HeightSystem}");
        if (doc.Anchors.HasSurveyPoint)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"Survey Point: E={doc.Anchors.SurveyEast:F3} N={doc.Anchors.SurveyNorth:F3} H={doc.Anchors.SurveyHeight:F3}"));
        if (doc.Anchors.HasProjectBase)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"Project Base: E={doc.Anchors.ProjectBaseEast:F3} N={doc.Anchors.ProjectBaseNorth:F3} H={doc.Anchors.ProjectBaseHeight:F3} angle={doc.Anchors.ProjectBaseAngleDeg:F4}°"));
        sb.AppendLine($"Levels: {doc.Levels.Count} · Solids: {doc.Solids.Count} · Rooms: {doc.Rooms.Count}");
        sb.AppendLine("---");
        foreach (QuantityRow r in rows)
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{r.Kind,-12} {r.Name,-24} L={r.LevelName,-12} A={r.AreaM2:F2} m²  V={r.VolumeM3:F2} m³"));
        double sumA = rows.Sum(x => x.AreaM2);
        double sumV = rows.Sum(x => x.VolumeM3);
        sb.AppendLine("---");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"SUM area={sumA:F2} m²  volume={sumV:F2} m³"));
        return sb.ToString();
    }

    private static string F(double d) => d.ToString("G9", CultureInfo.InvariantCulture);
    private static string Esc(string s) => (s ?? "").Replace(';', ',');
}
