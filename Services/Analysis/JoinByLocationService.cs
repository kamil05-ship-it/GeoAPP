using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeoAPP.Models.Analysis;
using GeoAPP.Models.Drawing;
using OSGeo.OGR;

namespace GeoAPP.Services.Analysis;

/// <summary>Join attributes by location — kopiuje atrybuty z warstwy join przy przecięciu (MVP).</summary>
public static class JoinByLocationService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public readonly record struct JoinResult(
        IReadOnlyList<AnalysisResultRow> Rows,
        int JoinedCount,
        string Summary);

    public static JoinResult Join(
        DrawingDocument document,
        string targetLayerId,
        string joinLayerId,
        string attributePrefix = "join_")
    {
        AnalysisGeometry.EnsureGdal();
        string targetName = document.FindLayer(targetLayerId)?.Name ?? targetLayerId;
        string joinName = document.FindLayer(joinLayerId)?.Name ?? joinLayerId;

        var joinFeatures = new List<(Geometry Geom, Dictionary<string, string> Attrs, string Label)>();
        foreach (DrawingEntity e in document.Entities.Where(e => e.LayerId == joinLayerId))
        {
            Geometry? g = AnalysisGeometry.EntityToOgr(e);
            if (g is null) continue;
            joinFeatures.Add((g, new Dictionary<string, string>(e.Attributes, StringComparer.OrdinalIgnoreCase),
                e.Text ?? e.Kind.ToString()));
        }

        if (joinFeatures.Count == 0)
            throw new InvalidOperationException($"Warstwa join „{joinName}” nie zawiera geometrii.");

        var rows = new List<AnalysisResultRow>();
        int joined = 0;

        try
        {
            foreach (DrawingEntity target in document.Entities.Where(e => e.LayerId == targetLayerId))
            {
                using Geometry? tg = AnalysisGeometry.EntityToOgr(target);
                if (tg is null || tg.IsEmpty()) continue;

                foreach (var (jg, attrs, label) in joinFeatures)
                {
                    if (!tg.Intersect(jg)) continue;
                    int copied = 0;
                    foreach (var kv in attrs)
                    {
                        string key = attributePrefix + kv.Key;
                        target.Attributes[key] = kv.Value;
                        copied++;
                    }

                    target.Attributes[attributePrefix + "source"] = label;
                    joined++;
                    rows.Add(new AnalysisResultRow
                    {
                        Category = "Join",
                        Name = target.Text ?? target.Kind.ToString(),
                        Value = label,
                        Unit = "",
                        Details = $"skopiowano {copied} atr. z „{joinName}”",
                        EntityId = target.Id,
                        NumericValue = copied
                    });
                    break; // first match
                }
            }
        }
        finally
        {
            foreach (var (g, _, _) in joinFeatures)
                g.Dispose();
        }

        string summary = joined == 0
            ? $"Join by location: brak przecięć („{targetName}” ← „{joinName}”)."
            : $"Join by location: {joined} obiekt(ów) „{targetName}” ← „{joinName}”.";
        return new JoinResult(rows, joined, summary);
    }
}
