using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GeoAPP.Models.Drawing;

/// <summary>Wiersz mapowania warstwy CAD → kod GML (UI review + preset).</summary>
public sealed class CadGmlLayerMapping : INotifyPropertyChanged
{
    private string _sourceLayer = "";
    private bool _import = true;
    private string _gmlObjectCode = "";
    private string _heuristicNote = "";
    private double _confidence;
    private bool _importHatchesAsSzafur = true;
    private string _szafurPatternHint = "";

    public string SourceLayer
    {
        get => _sourceLayer;
        set { if (_sourceLayer == value) return; _sourceLayer = value ?? ""; OnPropertyChanged(); }
    }

    public bool Import
    {
        get => _import;
        set { if (_import == value) return; _import = value; OnPropertyChanged(); }
    }

    /// <summary>Kod z katalogu GML (np. OT_Jezdnia) lub pusty = tylko szkic / bez GML.</summary>
    public string GmlObjectCode
    {
        get => _gmlObjectCode;
        set { if (_gmlObjectCode == value) return; _gmlObjectCode = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(DisplayMapping)); }
    }

    public string HeuristicNote
    {
        get => _heuristicNote;
        set { if (_heuristicNote == value) return; _heuristicNote = value ?? ""; OnPropertyChanged(); }
    }

    public double Confidence
    {
        get => _confidence;
        set { if (Math.Abs(_confidence - value) < 1e-9) return; _confidence = value; OnPropertyChanged(); }
    }

    /// <summary>Importuj HATCH z tej warstwy jako szafury Rysowania.</summary>
    public bool ImportHatchesAsSzafur
    {
        get => _importHatchesAsSzafur;
        set { if (_importHatchesAsSzafur == value) return; _importHatchesAsSzafur = value; OnPropertyChanged(); }
    }

    public string SzafurPatternHint
    {
        get => _szafurPatternHint;
        set { if (_szafurPatternHint == value) return; _szafurPatternHint = value ?? ""; OnPropertyChanged(); }
    }

    public string DisplayMapping =>
        string.IsNullOrWhiteSpace(GmlObjectCode) ? "(szkic / bez GML)" : GmlObjectCode;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Zapisany preset mapowań CAD→GML.</summary>
public sealed class CadGmlMappingPreset
{
    public string Name { get; set; } = "domyślny";
    public DateTime SavedUtc { get; set; } = DateTime.UtcNow;
    public List<CadGmlLayerMapping> Rows { get; set; } = new();
}
