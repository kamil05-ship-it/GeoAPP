using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.VisualTree;

namespace GeoAPP.Services;

public static class LocalizationService
{
    private sealed class LocalizedControlValues
    {
        public Dictionary<AvaloniaProperty, string> SourceTexts { get; } = new();
    }

    private static readonly ConditionalWeakTable<Control, LocalizedControlValues> LocalizedControls = new();
    private static IReadOnlyDictionary<string, string> _translations = new Dictionary<string, string>();

    public static event Action? LanguageChanged;

    public static string LanguageCode { get; private set; } = "pl-PL";
    public static string DecimalSeparator { get; private set; } = ",";

    public static void Configure(string languageCode, string decimalSeparator)
    {
        string normalizedLanguage = languageCode is "en-US" ? "en-US" : "pl-PL";
        string normalizedDecimalSeparator = decimalSeparator is "." or "," ? decimalSeparator :
            normalizedLanguage == "pl-PL" ? "," : ".";
        string catalogPath = Path.Combine(AppContext.BaseDirectory, "Languages", $"{normalizedLanguage}.json");
        string json = File.ReadAllText(catalogPath);
        _translations = JsonSerializer.Deserialize<Dictionary<string, string>>(json)
            ?? throw new InvalidDataException($"Plik językowy jest pusty lub nieprawidłowy: {catalogPath}");

        LanguageCode = normalizedLanguage;
        DecimalSeparator = normalizedDecimalSeparator;
        var culture = (CultureInfo)CultureInfo.GetCultureInfo(normalizedLanguage).Clone();
        culture.NumberFormat.NumberDecimalSeparator = normalizedDecimalSeparator;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(normalizedLanguage);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(normalizedLanguage);
        LanguageChanged?.Invoke();
    }

    public static string Translate(string sourceText) =>
        _translations.TryGetValue(sourceText, out string? translated) ? translated : sourceText;

    public static string TranslateFormat(string sourceFormat, params object?[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, Translate(sourceFormat), arguments);

    public static string NormalizeCoordinate(string value)
    {
        string normalized = value.Trim();
        char otherSeparator = DecimalSeparator == "," ? '.' : ',';
        if (normalized.Contains(otherSeparator))
            throw new FormatException($"Wartość „{value}” zawiera separator dziesiętny niezgodny z ustawieniem ({DecimalSeparator}).");

        if (DecimalSeparator == ",")
            normalized = normalized.Replace(',', '.');

        if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ||
            !double.IsFinite(parsed))
            throw new FormatException($"Nieprawidłowa wartość liczbowa: „{value}”.");

        return parsed.ToString("R", CultureInfo.InvariantCulture);
    }

    public static string FormatCoordinate(string value)
    {
        string normalized = value;
        if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
        {
            if (normalized.Contains(',') && !normalized.Contains('.'))
                normalized = normalized.Replace(',', '.');
            if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                return value;
        }

        string formatted = parsed.ToString("G", CultureInfo.InvariantCulture);
        return DecimalSeparator == "," ? formatted.Replace('.', ',') : formatted;
    }

    public static void Apply(Control root)
    {
        ApplyToControl(root);
        foreach (Control control in root.GetVisualDescendants().OfType<Control>())
            ApplyToControl(control);
    }

    private static void ApplyToControl(Control control)
    {
        if (control is TextBlock textBlock)
            ApplyText(control, TextBlock.TextProperty, textBlock.Text);
        if (control is ContentControl contentControl && contentControl.Content is string content)
            ApplyText(control, ContentControl.ContentProperty, content);
        if (control is TextBox textBox && !string.IsNullOrEmpty(textBox.PlaceholderText))
            ApplyText(control, TextBox.PlaceholderTextProperty, textBox.PlaceholderText);

        object? toolTip = control.GetValue(ToolTip.TipProperty);
        if (toolTip is string toolTipText)
            ApplyText(control, ToolTip.TipProperty, toolTipText);
    }

    private static void ApplyText(Control control, AvaloniaProperty property, string? currentText)
    {
        if (currentText is null || BindingOperations.GetBindingExpressionBase(control, property) is not null) return;

        LocalizedControlValues values = LocalizedControls.GetOrCreateValue(control);
        if (!values.SourceTexts.TryGetValue(property, out string? sourceText))
        {
            sourceText = _translations.ContainsKey(currentText)
                ? currentText
                : _translations.FirstOrDefault(pair => pair.Value == currentText).Key;
            if (string.IsNullOrEmpty(sourceText)) return;
            values.SourceTexts[property] = sourceText;
        }

        string translatedText = Translate(sourceText);
        if (translatedText != currentText)
            control.SetValue(property, translatedText);
    }
}
