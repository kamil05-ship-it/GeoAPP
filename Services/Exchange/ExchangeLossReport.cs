using System;
using System.Collections.Generic;
using System.Text;

namespace GeoAPP.Services.Exchange;

public sealed class ExchangeLossReport
{
    public List<string> Skipped { get; } = [];
    public List<string> Warnings { get; } = [];
    public int PointsImported { get; set; }
    public int ParcelsImported { get; set; }
    public int AlignmentsImported { get; set; }
    public int SurfacesImported { get; set; }
    public int EntitiesImported { get; set; }

    public string Summary
    {
        get
        {
            var sb = new StringBuilder();
            sb.Append($"Zaimportowano: pkt={PointsImported}, działki={ParcelsImported}, osie={AlignmentsImported}, TIN={SurfacesImported}, obiekty={EntitiesImported}");
            if (Skipped.Count > 0)
                sb.Append($"; pominięto={Skipped.Count}");
            return sb.ToString();
        }
    }

    public void AddSkipped(string reason)
    {
        if (!string.IsNullOrWhiteSpace(reason))
            Skipped.Add(reason);
    }

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Summary);
        foreach (string w in Warnings)
            sb.AppendLine("UWAGA: " + w);
        foreach (string s in Skipped)
            sb.AppendLine("POMINIĘTO: " + s);
        return sb.ToString();
    }
}