using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Islet.Controls;

/// <summary>The dancing bars. Follows real output loudness; settles into dots when paused.</summary>
internal sealed class Equalizer : FrameworkElement
{
    private const int Bars = 5;
    private readonly double[] _height = new double[Bars];
    private readonly DispatcherTimer _timer;
    private Brush _brush = Ui.White;
    private bool _playing, _shown;
    private double _time, _loud;

    public Func<double>? Loudness { get; set; }
    public bool Reactive { get; set; } = true;

    public Equalizer()
    {
        IsHitTestVisible = false;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => Step();
    }

    public void Set(bool playing, bool shown, Rgb color)
    {
        (_playing, _shown) = (playing, shown);
        _brush = Ui.Of(color);
        InvalidateVisual();
        if (shown) _timer.Start();
    }

    private void Step()
    {
        if (!_shown) { _timer.Stop(); return; }
        _time += 0.033;
        double peak = _playing ? Loudness?.Invoke() ?? 0 : 0;
        // Playing on another device, or muted: there's nothing to measure, so breathe gently instead.
        double loud = peak > 0.004 ? Math.Pow(peak, 0.55) : 0.72;
        _loud += (loud - _loud) * (loud > _loud ? 0.55 : 0.18);

        bool moving = false;
        for (int i = 0; i < Bars; i++)
        {
            double wave = 0.5 + 0.28 * Math.Sin(_time * (7.1 + i * 1.7) + i * 2.1) + 0.22 * Math.Sin(_time * (11.3 - i * 1.3) + i * 4.7);
            double shape = i is 0 or Bars - 1 ? 0.62 : i == Bars / 2 ? 1 : 0.85;
            double target = _playing ? Math.Clamp(_loud * shape * (0.35 + 0.9 * wave), 0.08, 1) : 0;
            double d = target - _height[i];
            _height[i] += d * 0.42;
            moving |= Math.Abs(d) > 0.004;
        }
        if (!_playing && !moving) _timer.Stop();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth / (Bars * 2 - 1);
        for (int i = 0; i < Bars; i++)
        {
            double h = w + (ActualHeight - w) * _height[i];
            dc.DrawRoundedRectangle(_brush, null, new Rect(i * 2 * w, (ActualHeight - h) / 2, w, h), w / 2, w / 2);
        }
    }
}

/// <summary>A rounded bar that glides to its value.</summary>
internal sealed class LevelBar : FrameworkElement
{
    private static readonly DependencyProperty ShownProperty = DependencyProperty.Register("Shown", typeof(double), typeof(LevelBar),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Fill { get; set; } = Ui.White;

    public void Set(double value, bool animate)
    {
        if (!animate) { BeginAnimation(ShownProperty, null); SetValue(ShownProperty, value); return; }
        BeginAnimation(ShownProperty, new DoubleAnimation(value, TimeSpan.FromMilliseconds(140)) { EasingFunction = new QuadraticEase() });
    }

    protected override void OnRender(DrawingContext dc)
    {
        double r = ActualHeight / 2, w = ActualWidth * Math.Clamp((double)GetValue(ShownProperty), 0, 1);
        dc.DrawRoundedRectangle(Ui.Track, null, new Rect(RenderSize), r, r);
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize), r, r));
        if (w > 0) dc.DrawRectangle(Fill, null, new Rect(0, 0, w, ActualHeight));
        dc.Pop();
    }
}

/// <summary>A circular progress ring, optionally with an icon in the middle.</summary>
internal sealed class Ring : FrameworkElement
{
    private double _value;
    private Brush _brush = Ui.White, _track = Ui.Track;

    public double Thickness { get; set; } = 2.5;

    public Ring() => IsHitTestVisible = false;

    public void Set(double value, Rgb color)
    {
        _value = Math.Clamp(value, 0, 1);
        _brush = Ui.Of(color);
        _track = Ui.Of(color, 0.28);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double r = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(_track, Thickness), c, r, r);
        if (_value <= 0.001) return;
        var pen = new Pen(_brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (_value >= 0.999) { dc.DrawEllipse(null, pen, c, r, r); return; }
        double a = 2 * Math.PI * _value;
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new(c.X, c.Y - r), false, false);
            x.ArcTo(new(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new(r, r), 0, _value > 0.5, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, pen, g);
    }
}

/// <summary>The iOS battery outline.</summary>
internal sealed class BatteryGlyph : FrameworkElement
{
    private double _level = 1;
    private Brush _brush = Ui.White;

    public BatteryGlyph()
    {
        Width = 27;
        Height = 13;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public void Set(double level, Rgb color)
    {
        _level = Math.Clamp(level, 0, 1);
        _brush = Ui.Of(color);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double body = ActualWidth - 3, h = ActualHeight;
        dc.DrawRoundedRectangle(null, new Pen(Ui.Frozen(Color.FromArgb(0x73, 255, 255, 255)), 1), new Rect(0.5, 0.5, body - 1, h - 1), 3.8, 3.8);
        dc.DrawRoundedRectangle(Ui.Frozen(Color.FromArgb(0x73, 255, 255, 255)), null, new Rect(body + 1, h / 2 - 2, 1.6, 4), 0.8, 0.8);
        double w = (body - 4) * _level;
        if (w > 0.5) dc.DrawRoundedRectangle(_brush, null, new Rect(2, 2, Math.Max(w, 2), h - 4), Math.Min(2.4, w / 2), Math.Min(2.4, h / 2));
    }
}

/// <summary>The playback bar: thickens under the pointer, drags to seek.</summary>
internal sealed class Scrubber : FrameworkElement
{
    private static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register("Thickness", typeof(double), typeof(Scrubber),
        new FrameworkPropertyMetadata(5d, FrameworkPropertyMetadataOptions.AffectsRender));

    private double _value, _drag;
    private bool _dragging;

    public Scrubber()
    {
        Height = 18;
        Cursor = Cursors.Hand;
    }

    public bool CanSeek { get => IsHitTestVisible; set => IsHitTestVisible = value; }
    public bool IsDragging => _dragging;
    public double Value { get => _dragging ? _drag : _value; set { if (Math.Abs(_value - value) > 1e-5) { _value = value; InvalidateVisual(); } } }

    public event Action<double>? Dragging;
    public event Action<double>? Seeked;

    private void Grow(double to) => BeginAnimation(ThicknessProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase() });

    private double At(MouseEventArgs e) => ActualWidth > 0 ? Math.Clamp(e.GetPosition(this).X / ActualWidth, 0, 1) : 0;

    protected override void OnMouseEnter(MouseEventArgs e) => Grow(9);
    protected override void OnMouseLeave(MouseEventArgs e) { if (!_dragging) Grow(5); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!CaptureMouse()) return;
        _dragging = true;
        Move(At(e));
    }

    protected override void OnMouseMove(MouseEventArgs e) { if (_dragging) Move(At(e)); }

    private void Move(double to)
    {
        _drag = to;
        InvalidateVisual();
        Dragging?.Invoke(to);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_dragging) return;
        _value = _drag;
        _dragging = false;
        ReleaseMouseCapture();
        Seeked?.Invoke(_value);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _dragging = false;
        if (!IsMouseOver) Grow(5);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double t = (double)GetValue(ThicknessProperty), y = (ActualHeight - t) / 2, w = ActualWidth * Value;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawRoundedRectangle(Ui.Track, null, new Rect(0, y, ActualWidth, t), t / 2, t / 2);
        dc.PushClip(new RectangleGeometry(new Rect(0, y, ActualWidth, t), t / 2, t / 2));
        if (w > 0) dc.DrawRectangle(Ui.White, null, new Rect(0, y, w, t));
        dc.Pop();
    }
}

/// <summary>Cover art that cross-fades between tracks. Drawn at a fixed size and scaled by its transform.</summary>
internal sealed class Artwork : FrameworkElement
{
    public const double Base = 64;

    private static readonly Brush Empty = MakeEmpty();
    private static readonly DependencyProperty FadeProperty = DependencyProperty.Register("Fade", typeof(double), typeof(Artwork),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    private ImageSource? _image, _previous;
    private double _radius = 14;

    public Artwork()
    {
        Width = Height = Base;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public void Set(ImageSource? image)
    {
        if (ReferenceEquals(image, _image)) return;
        (_previous, _image) = (_image, image);
        BeginAnimation(FadeProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)));
    }

    /// <summary>Corner radius as a fraction of the size.</summary>
    public void SetRadius(double fraction)
    {
        double r = fraction * Base;
        if (Math.Abs(r - _radius) < 0.02) return;
        _radius = r;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var box = new Rect(0, 0, Base, Base);
        double fade = (double)GetValue(FadeProperty);
        dc.PushClip(IslandGeometry.Island(box, _radius));
        if (fade < 1) Draw(dc, _previous, box);
        dc.PushOpacity(fade);
        Draw(dc, _image, box);
        dc.Pop();
        dc.Pop();
    }

    private static void Draw(DrawingContext dc, ImageSource? image, Rect box)
    {
        if (image is not null) { dc.DrawImage(image, box); return; }
        dc.DrawRectangle(Empty, null, box);
        dc.PushTransform(new MatrixTransform(0.13, 0, 0, 0.13, 32 - 16.6, 32 - 16.6));
        dc.DrawGeometry(Ui.Secondary, null, Icons.Music);
        dc.Pop();
    }

    private static Brush MakeEmpty()
    {
        var b = new LinearGradientBrush(Color.FromRgb(0x3A, 0x3A, 0x3E), Color.FromRgb(0x24, 0x24, 0x27), 90);
        b.Freeze();
        return b;
    }
}
