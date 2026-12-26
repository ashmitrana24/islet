namespace Islet.Core;

/// <summary>
/// Turns "where on the screen" into numbers and back. Everything is in the same unit, relative to the
/// screen's top left corner. Positions are stored as percentages, so they survive a change of resolution.
/// </summary>
public static class ScreenPlacement
{
    public const double Margin = 8;
    private const double DockZone = 22, CentreZone = 16;

    /// <summary>Centre and top of the resting pill.</summary>
    public static (double Centre, double Top) Locate(Settings s, double screenWidth, double screenHeight)
    {
        double half = s.IdleWidth / 2;
        double centre = Lerp(Margin + half, screenWidth - Margin - half, s.HorizontalPosition / 100);
        double top = s.VerticalPosition is { } y ? Lerp(Margin, screenHeight - Margin - s.Height, y / 100)
            : s.Style == IslandStyle.Notch ? 0 : s.TopOffset;
        return (centre, top);
    }

    /// <summary>Remembers where the pill was dropped. Near the top it docks; near the middle it centres.</summary>
    public static void Drop(Settings s, double centre, double top, double screenWidth, double screenHeight)
    {
        double half = s.IdleWidth / 2;
        s.HorizontalPosition = Math.Abs(centre - screenWidth / 2) < CentreZone ? 50 : Portion(centre, Margin + half, screenWidth - Margin - half);
        double docked = s.Style == IslandStyle.Notch ? 0 : s.TopOffset;
        s.VerticalPosition = top < docked + DockZone ? null : Portion(top, Margin, screenHeight - Margin - s.Height);
    }

    /// <summary>How far to slide something of this size so that all of it is on screen.</summary>
    public static double Shift(double start, double size, double min, double max) =>
        size >= max - min ? min - start : Math.Clamp(start, min, max - size) - start;

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
    private static double Portion(double v, double a, double b) => b > a ? Math.Round(Math.Clamp((v - a) / (b - a), 0, 1) * 100, 2) : 50;
}
