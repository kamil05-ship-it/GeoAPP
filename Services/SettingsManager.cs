using System;
using System.IO;
using System.Text.Json;
using GeoAPP.Models;
using static System.AppContext;

namespace GeoAPP.Services;

public static class SettingsManager
{
    // Ścieżka do pliku konfiguracyjnego w folderze z programem
    private static readonly string SettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");

    public static AppSettings LoadSettings()
    {
        if (!File.Exists(SettingsPath))
        {
            var defaultSettings = new AppSettings();
            SaveSettings(defaultSettings);
            return defaultSettings;
        }

        try
        {
            string json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch
        {
            // W razie błędu odczytu (np. plik zepsuty przez użytkownika), zwraca domyślne
            return new AppSettings();
        }
    }

    public static void SaveSettings(AppSettings settings)
    {
        var options = new JsonSerializerOptions { WriteIndented = true }; // Ładne formatowanie JSON, żeby był czytelny w Notatniku
        string json = JsonSerializer.Serialize(settings, options);
        File.WriteAllText(SettingsPath, json);
        try
        {
            GeoAPP.Services.PointCloud.ComputeResourceBudget.ApplyFromSettings(settings);
        }
        catch
        {
            // nie blokuj zapisu UI gdy compute nie gotowy
        }
    }
}