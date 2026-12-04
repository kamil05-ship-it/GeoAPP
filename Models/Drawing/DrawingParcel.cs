using System;
using System.Collections.Generic;
using System.Linq;

namespace GeoAPP.Models.Drawing;

public sealed class DrawingParcel
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Number { get; set; } = "";
    public string LayerId { get; set; } = "";
    public List<MapVertex> Vertices { get; set; } = [];
    /// <summary>Numery punktów projektu powiązanych z wierzchołkami (opcjonalnie, ta sama kolejność).</summary>
    public List<string?> LinkedPointNumbers { get; set; } = [];

    /// <summary>Numer księgi wieczystej (EGiB / GML), znormalizowany gdy znany.</summary>
    public string KwNumber { get; set; } = "";

    /// <summary>Stan prawny / podstawa dokumentowa — steruje przyciskiem e-KW.</summary>
    public ParcelLegalStatus LegalStatus { get; set; } = ParcelLegalStatus.Unknown;

    /// <summary>Atrybuty źródłowe GML/WFS (idDzialki, numerKW, …).</summary>
    public Dictionary<string, string> Attributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public DrawingParcel Clone() => new()
    {
        Id = Id,
        Number = Number,
        LayerId = LayerId,
        Vertices = Vertices.Select(v => v.Clone()).ToList(),
        LinkedPointNumbers = LinkedPointNumbers.ToList(),
        KwNumber = KwNumber,
        LegalStatus = LegalStatus,
        Attributes = new Dictionary<string, string>(Attributes, StringComparer.OrdinalIgnoreCase)
    };
}
