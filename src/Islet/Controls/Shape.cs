using System.Windows;
using System.Windows.Media;

namespace Islet.Controls;

internal static class IslandGeometry
{
    /// <summary>
    /// A rounded rectangle with Apple-style continuous corners: the curve starts easing in before the arc
    /// does, so there's no visible seam where the straight edge ends. Collapses to a true pill when the
    /// radius reaches half the height.
    /// </summary>
    public static Geometry Island(Rect r, double radius)
    {
        double half = Math.Min(r.Width, r.Height) / 2;
        radius = Math.Clamp(radius, 0, half);
        var c = Corner.For(radius, half);
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new(r.Left + c.P, r.Top), true, true);
            Side(x, new(r.Right, r.Top), new(1, 0), new(0, 1), c);
            Side(x, new(r.Right, r.Bottom), new(0, 1), new(-1, 0), c);
            Side(x, new(r.Left, r.Bottom), new(-1, 0), new(0, -1), c);
            Side(x, new(r.Left, r.Top), new(0, -1), new(1, 0), c);
        }
        g.Freeze();
        return g;
    }

    /// <summary>The MacBook notch: flush with the screen edge, flaring outwards at the top.</summary>
    public static Geometry Notch(Rect r, double radius, double flare)
    {
        double half = Math.Min(r.Width / 2, r.Height);
        radius = Math.Clamp(radius, 0, half);
        flare = Math.Min(flare, Math.Max(0, r.Height - radius));
        var c = Corner.For(radius, half);
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new(r.Left - flare, r.Top), true, true);
            x.LineTo(new(r.Right + flare, r.Top), true, false);
            x.ArcTo(new(r.Right, r.Top + flare), new(flare, flare), 0, false, SweepDirection.Counterclockwise, true, false);
            Side(x, new(r.Right, r.Bottom), new(0, 1), new(-1, 0), c);
            Side(x, new(r.Left, r.Bottom), new(-1, 0), new(0, -1), c);
            x.LineTo(new(r.Left, r.Top + flare), true, false);
            x.ArcTo(new(r.Left - flare, r.Top), new(flare, flare), 0, false, SweepDirection.Counterclockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    private static void Side(StreamGeometryContext x, Point corner, Vector into, Vector away, Corner c)
    {
        Point At(double back, double along) => corner - into * back + away * along;
        x.LineTo(At(c.P, 0), true, false);
        x.BezierTo(At(c.P - c.A, 0), At(c.P - c.A - c.B, 0), At(c.P - c.A - c.B - c.C, c.D), true, false);
        x.ArcTo(At(c.D, c.P - c.A - c.B - c.C), new(c.R, c.R), 0, false, SweepDirection.Clockwise, true, false);
        x.BezierTo(At(0, c.P - c.A - c.B), At(0, c.P - c.A), At(0, c.P), true, false);
    }

    private readonly record struct Corner(double R, double P, double A, double B, double C, double D)
    {
        public static Corner For(double radius, double available)
        {
            if (radius < 0.01) return default;
            double smoothing = Math.Clamp(available / radius - 1, 0, 0.6);
            double p = (1 + smoothing) * radius;
            double arc = Math.PI / 2 * (1 - smoothing);
            double section = Math.Sin(arc / 2) * radius * Math.Sqrt(2);
            double alpha = (Math.PI / 2 - arc) / 2, beta = Math.PI / 4 * smoothing;
            double tangent = radius * Math.Tan(alpha / 2);
            double c = tangent * Math.Cos(beta), d = c * Math.Tan(beta);
            double b = (p - section - c - d) / 3;
            return new(radius, p, 2 * b, b, c, d);
        }
    }
}

/// <summary>The island's body. Content is a separate layer clipped to the same outline.</summary>
internal sealed class ShapeLayer : FrameworkElement
{
    private Geometry _outline = Geometry.Empty;
    private Brush _fill = Brushes.Black;
    private Pen? _edge;

    public void SetLook(Brush fill, bool border)
    {
        _fill = fill;
        _edge = null;
        if (border)
        {
            _edge = new Pen(Ui.Frozen(Color.FromArgb(0x26, 255, 255, 255)), 1);
            _edge.Freeze();
        }
        InvalidateVisual();
    }

    public void SetOutline(Geometry outline)
    {
        _outline = outline;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc) => dc.DrawGeometry(_fill, _edge, _outline);
}
