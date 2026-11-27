namespace GeoAPP.Models;

public sealed record SurveyPoint(
    string Number,
    string X,
    string Y,
    string H,
    string Code,
    string CrsCode = "EPSG:2180",
    string HeightSystem = "PL-EVRF2007-NH");
