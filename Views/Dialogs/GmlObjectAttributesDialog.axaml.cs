using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using GeoAPP.Models.Drawing;

namespace GeoAPP.Views.Dialogs;

public partial class GmlObjectAttributesDialog : Window
{
    private readonly List<GmlAttributeEditRow> _rows;

    public bool Confirmed { get; private set; }

    public GmlObjectAttributesDialog()
    {
        InitializeComponent();
        _rows = [];
    }

    public GmlObjectAttributesDialog(string objectLabel, IEnumerable<KeyValuePair<string, string>> attributes)
        : this()
    {
        HeaderText.Text = objectLabel;
        _rows = attributes
            .Select(kv => new GmlAttributeEditRow { Key = kv.Key, Value = kv.Value })
            .ToList();
        AttrList.ItemsSource = _rows;
    }

    public IReadOnlyDictionary<string, string> GetAttributes()
    {
        var dict = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (GmlAttributeEditRow row in _rows)
        {
            if (string.IsNullOrWhiteSpace(row.Key)) continue;
            dict[row.Key.Trim()] = row.Value ?? "";
        }

        return dict;
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        Confirmed = true;
        Close(true);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        Confirmed = false;
        Close(false);
    }
}
