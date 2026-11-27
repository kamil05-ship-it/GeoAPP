namespace GeoAPP.Models;

public sealed record CoordinateSystemOption(string Code, string Name, int Epsg)
{
    public string DisplayName => $"{Name} ({Code})";
}
