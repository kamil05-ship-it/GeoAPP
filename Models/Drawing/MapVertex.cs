namespace GeoAPP.Models.Drawing;

/// <summary>Współrzędne mapowe (X = północ, Y = wschód — konwencja PL).</summary>
public sealed class MapVertex
{
    public double X { get; set; }
    public double Y { get; set; }

    public MapVertex()
    {
    }

    public MapVertex(double x, double y)
    {
        X = x;
        Y = y;
    }

    public MapVertex Clone() => new(X, Y);
}
