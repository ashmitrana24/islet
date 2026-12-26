using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Islet.Controls;

/// <summary>
/// The slow light behind the idle clock. Colours follow the time of day, and the light leans towards the
/// pointer. It redraws one small pill fifteen times a second from brushes made once, and
/// nothing at all when hidden, so it stays cheap enough to leave on.
/// </summary>
internal sealed class Backdrop : FrameworkElement
{
    private const double Step = 1 / 15d; // slow drift, so more frames would only cost power
    private readonly DispatcherTimer _timer;
    private readonly (double X, double Y, double Phase, double Size)[] _stars;
    private IdleBackdrop _style;
    private Brush[] _lights = [], _waves = [];
    private int _paletteHour = -1;
    private double _time = Random.Shared.NextDouble() * 100, _lean;
    private Point _pointer;

    public Backdrop()
    {
        IsHitTestVisible = false;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromSeconds(Step) };
        _timer.Tick += (_, _) => Advance();
        var random = new Random(11);
        _stars = [.. Enumerable.Range(0, 26).Select(_ => (random.NextDouble(), random.NextDouble(), random.NextDouble() * 6.28, 0.35 + random.NextDouble() * 0.6))];
    }

    /// <param name="moving">False draws one still frame, for reduced motion, battery saver or when hidden.</param>
    public void Set(IdleBackdrop style, bool moving)
    {
        moving &= style != IdleBackdrop.None;
        if (style != _style) { _style = style; InvalidateVisual(); }
        if (_paletteHour != DateTime.Now.Hour) InvalidateVisual();
        if (moving == _timer.IsEnabled) return;
        if (moving) _timer.Start();
        else _timer.Stop();
    }

    private void Advance()
    {
        _time += Step;
        bool near = Parent is UIElement { IsMouseOver: true };
        if (near) _pointer = Mouse.GetPosition(this);
        _lean += ((near ? 1 : 0) - _lean) * 0.14;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_style == IdleBackdrop.None || ActualWidth <= 0) return;
        LoadPalette();
        switch (_style)
        {
            case IdleBackdrop.Aurora: Aurora(dc); break;
            case IdleBackdrop.Stars: Stars(dc); break;
            case IdleBackdrop.Waves: Waves(dc); break;
        }
    }

    private void Aurora(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        for (int i = 0; i < _lights.Length; i++)
        {
            // Speeds that never line up, so the pattern doesn't visibly repeat.
            double x = w * (0.5 + 0.46 * Math.Sin(_time * (0.23 + i * 0.071) + i * 2.1));
            double y = h * (0.55 + 0.5 * Math.Cos(_time * (0.31 - i * 0.053) + i * 1.7));
            x += (_pointer.X - x) * _lean * 0.6;
            y += (_pointer.Y - y) * _lean * 0.6;
            double swell = 1 + 0.16 * Math.Sin(_time * 0.4 + i * 2.6);
            dc.DrawEllipse(_lights[i], null, new Point(x, y), w * 0.40 * swell, h * 0.95 * swell);
        }
    }

    private void Stars(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawEllipse(_lights[0], null, new Point(w * 0.5, h * 1.15), w * 0.62, h * 0.9);
        foreach (var (sx, sy, phase, size) in _stars)
        {
            double x = (sx * w + _time * size * 1.1) % w;
            double glow = 0.5 + 0.5 * Math.Sin(_time * (0.7 + size) + phase);
            dc.DrawEllipse(Twinkle[(int)(glow * glow * (Twinkle.Length - 1))], null, new Point(x, 3 + sy * (h - 6)), size, size);
        }

        // A shooting star every eleven seconds or so.
        double t = _time % 11 / 0.9;
        if (t >= 1) return;
        double seed = Math.Floor(_time / 11) * 0.37 % 0.5;
        var head = new Point(w * (seed + 0.55 * t), h * (0.12 + 0.6 * t));
        dc.PushOpacity(Math.Sin(t * Math.PI) * 0.9);
        dc.DrawLine(Trail, head - new Vector(w * 0.13, h * 0.142 / 0.55 * 0.6), head);
        dc.Pop();
    }

    // Ready-made brightness levels are far cheaper than an opacity layer per star.
    private static readonly Brush[] Twinkle = [.. Enumerable.Range(0, 16).Select(i => Ui.Frozen(Color.FromArgb((byte)(38 + i * 12), 255, 255, 255)))];
    private static readonly Pen Trail = MakeTrail();

    private static Pen MakeTrail()
    {
        var brush = new LinearGradientBrush(Color.FromArgb(0, 255, 255, 255), Colors.White, new Point(0, 0), new Point(1, 1));
        var pen = new Pen(brush, 1.2) { EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    private void Waves(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        const double Over = 16; // spill past the edges so the hover swell never shows a gap
        for (int i = 0; i < _waves.Length; i++)
        {
            double level = h * (0.52 + i * 0.13), height = h * (0.13 + 0.05 * _lean);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(-Over, h + Over), true, true);
                for (double x = -Over; x <= w + Over; x += 6)
                    c.LineTo(new Point(x, level + height * Math.Sin(x / w * (5 + i) + _time * (0.75 - i * 0.17) + i * 1.9)), false, true);
                c.LineTo(new Point(w + Over, h + Over), false, false);
            }
            g.Freeze();
            dc.DrawGeometry(_waves[i], null, g);
        }
    }

    private void LoadPalette()
    {
        int hour = DateTime.Now.Hour;
        if (hour == _paletteHour) return;
        _paletteHour = hour;
        string[] colors = hour switch
        {
            >= 5 and < 9 => ["#FF6F91", "#FFB35C", "#9B7BFF"],   // dawn
            >= 9 and < 17 => ["#2E9BFF", "#29D3E0", "#3CE0A0"],  // day
            >= 17 and < 20 => ["#FF6B4A", "#E0449A", "#6B4DFF"], // dusk
            _ => ["#4B3FE4", "#9A3FFC", "#0FB5BA"],              // night
        };
        _lights = [.. colors.Select(c => Light(c))];
        _waves = [.. colors.Select(c => { Rgb.TryParse(c, out var rgb); return Ui.Of(rgb, 0.42); })];
    }

    private static Brush Light(string hex)
    {
        Rgb.TryParse(hex, out var c);
        Color At(double alpha) => Color.FromArgb((byte)(alpha * 255), c.R, c.G, c.B);
        var brush = new RadialGradientBrush { GradientStops = [new(At(0.74), 0), new(At(0.42), 0.45), new(At(0.11), 0.78), new(At(0), 1)] };
        brush.Freeze();
        return brush;
    }
}
