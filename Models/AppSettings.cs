namespace GeoAPP.Models;

public class AppSettings
{
    // Ustawienia okna
    public double WindowWidth { get; set; } = 1200;
    public double WindowHeight { get; set; } = 800;
    public bool IsFullScreen { get; set; } = false;

    // Limity sprzętowe (przygotowanie pod Twój wczorajszy plan)
    public int CpuLimitPercent { get; set; } = 100; // 100 = Max
    public int RamLimitGb { get; set; } = 0;        // 0 = Max dostępny
}