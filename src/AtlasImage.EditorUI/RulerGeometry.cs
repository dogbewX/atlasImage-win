namespace AtlasImage.EditorUI;

/// <summary>
/// Pure ruler math: maps document coordinates to ruler positions with zoom, scroll and centering,
/// picks a readable major-tick step and filters visible ticks and markers.
/// </summary>
public static class RulerGeometry
{
    /// <summary>Padding between the scroll content origin and the canvas (the canvas Border padding).</summary>
    public const double CanvasInset = 24;

    private static readonly double[] Steps = [10, 25, 50, 100, 200, 500, 1000, 2000];

    public static double DocToRuler(double doc, double zoom, double scrollOffset, double centeringOffset = 0) =>
        centeringOffset + CanvasInset + doc * zoom - scrollOffset;

    public static double RulerToDoc(double pos, double zoom, double scrollOffset, double centeringOffset = 0) =>
        (pos - centeringOffset - CanvasInset + scrollOffset) / zoom;

    /// <summary>Smallest step whose major ticks are at least 50 screen px apart; 2000 when none qualifies.</summary>
    public static double MajorStep(double zoom)
    {
        foreach (var step in Steps)
            if (step * zoom >= 50) return step;
        return Steps[^1];
    }

    /// <summary>Major ticks (multiples of <see cref="MajorStep"/> from 0 to the extent) inside [0, rulerLength].</summary>
    public static IReadOnlyList<(double Doc, double Pos)> VisibleTicks(
        double zoom, double scrollOffset, double centeringOffset, double docExtent, double rulerLength)
    {
        var ticks = new List<(double Doc, double Pos)>();
        if (!double.IsFinite(zoom) || zoom <= 0 || !double.IsFinite(scrollOffset) || !double.IsFinite(centeringOffset)
            || !double.IsFinite(docExtent) || docExtent < 0 || !double.IsFinite(rulerLength) || rulerLength < 0)
            return ticks;

        var step = MajorStep(zoom);
        var first = Math.Max(0, Math.Ceiling(RulerToDoc(0, zoom, scrollOffset, centeringOffset) / step));
        for (var i = first; i * step <= docExtent; i++)
        {
            var doc = i * step;
            var pos = DocToRuler(doc, zoom, scrollOffset, centeringOffset);
            if (pos > rulerLength) break;
            if (pos >= 0) ticks.Add((doc, pos));
        }
        return ticks;
    }

    public static bool IsDrawableMarker(double? pos, double rulerLength) =>
        pos is { } p && double.IsFinite(p) && double.IsFinite(rulerLength) && p >= 0 && p <= rulerLength;
}
