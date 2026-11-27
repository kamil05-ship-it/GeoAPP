namespace GeoAPP.Models;

public sealed class PointExportOption(SurveyPoint point)
{
    public SurveyPoint Point { get; } = point;
    public string DisplayText =>
        $"NR {Point.Number}  |  X {Point.X}  Y {Point.Y}  H {Point.H}  |  {Point.Code}  |  {Point.CrsCode} / {Point.HeightSystem}";
    public bool IsSelected { get; set; } = true;
}
