namespace GeoAPP.Models;

public sealed record HeightSystemOption(string Code, string Name)
{
    public string DisplayName => Code == Name ? Name : $"{Name} ({Code})";
}
