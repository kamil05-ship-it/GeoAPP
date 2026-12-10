using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GeoAPP.Launcher;

/// <summary>
/// Archive-root stub: starts bin/GeoAPP(.exe) with WorkingDirectory=bin so
/// AppContext.BaseDirectory (and GDAL/native/lang paths) stay next to the real app.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string root = Path.GetDirectoryName(Environment.ProcessPath)
            ?? AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string binDir = Path.Combine(root, "bin");
        string targetName = OperatingSystem.IsWindows() ? "GeoAPP.exe" : "GeoAPP";
        string target = Path.Combine(binDir, targetName);

        if (!File.Exists(target))
        {
            string msg =
                $"Nie znaleziono aplikacji:\n{target}\n\n" +
                "Rozpakuj pełną paczkę GeoAPP — folder bin/ musi leżeć obok tego pliku.";
            ShowError(msg);
            return 1;
        }

        var psi = new ProcessStartInfo
        {
            FileName = target,
            WorkingDirectory = binDir,
            UseShellExecute = false,
        };
        foreach (string arg in args)
            psi.ArgumentList.Add(arg);

        try
        {
            using Process? child = Process.Start(psi);
            if (child is null)
            {
                ShowError($"Nie udało się uruchomić:\n{target}");
                return 1;
            }
            // Exit immediately — GUI lives in the bin/ process.
            return 0;
        }
        catch (Exception ex)
        {
            ShowError($"Błąd uruchamiania GeoAPP:\n{ex.Message}");
            return 1;
        }
    }

    private static void ShowError(string message)
    {
        if (OperatingSystem.IsWindows())
        {
            _ = MessageBoxW(IntPtr.Zero, message, "GeoAPP", 0x00000010);
            return;
        }

        Console.Error.WriteLine(message);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
