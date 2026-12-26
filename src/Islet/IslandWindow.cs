using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Islet.Controls;
using Islet.Services;
using Islet.Views;

namespace Islet;

/// <summary>
/// The island itself. A transparent, click-through-where-empty window that never resizes; the outline and
/// everything inside it are drawn from springs, one step per display frame. When every spring has
/// settled the frame loop stops, so an idle island costs nothing.
/// </summary>
internal sealed class IslandWindow : Window
{
    private const double StageWidth = 790, StageHeight = 470, Flare = 9;

    /// <summary>
    /// Where the resting pill's top sits inside the window. There is room on every side because the island
    /// can be dragged anywhere: at the bottom of the screen it opens upwards, at the sides inwards.
    /// </summary>
    private const double PillTop = 216;

    private sealed class Layer(IslandView view)
    {
        public IslandView View { get; } = view;
        public Spring Presence { get; } = new(0, 0.002);
        public MatrixTransform Transform { get; } = new();
        public BlurEffect? Blur { get; set; }
    }

    /// <summary>An element shared between views that travels instead of cross-fading.</summary>
    private sealed class Shared(FrameworkElement element, double baseSize)
    {
        public FrameworkElement Element { get; } = element;
        public double BaseSize { get; } = baseSize;
        public Spring X { get; } = new();
        public Spring Y { get; } = new();
        public Spring Size { get; } = new(baseSize);
        public Spring Radius { get; } = new(0, 0.001);
        public Spring Presence { get; } = new(0, 0.002);
        public MatrixTransform Transform { get; } = new();
        public IEnumerable<Spring> All => [X, Y, Size, Radius, Presence];
    }

    private readonly Model _model;
    private readonly Canvas _stage = new() { Width = StageWidth, Height = StageHeight };
    private readonly ShapeLayer _shape = new() { Width = StageWidth, Height = StageHeight };
    private readonly Canvas _content = new() { Width = StageWidth, Height = StageHeight };
    private readonly DropShadowEffect _shadow = new() { BlurRadius = 34, ShadowDepth = 9, Direction = 270, Color = Colors.Black, Opacity = 0, RenderingBias = RenderingBias.Performance };
    private readonly List<Layer> _layers = [];
    private readonly Dictionary<ActivityKind, CompactView> _compact = [];
    private readonly IdleView _idle;
    private readonly ExpandedView _expanded;
    private readonly Artwork _artwork = new();
    private readonly Equalizer _bars = new() { Width = 20, Height = 18 };
    private readonly Shared _sharedArt, _sharedBars;
    private readonly Bubble _bubble;
    private readonly PrivacyDot _dot = new();

    private readonly Spring _width = new(120), _height = new(36), _radius = new(18), _drop = new(1, 0.002), _bubbleIn = new(0, 0.002), _dotIn = new(0, 0.002), _open = new(0, 0.002), _shiftX = new(), _shiftY = new();
    private readonly Spring _windowX = new(0, 0.3), _windowY = new(0, 0.3), _grabX = new(), _grabY = new();
    private readonly DispatcherTimer _pointer, _deadline, _beat;

    private IslandView? _view;
    private TimeSpan _lastFrame;
    private bool _animating, _over, _hoverBlocked, _pinned, _pressed, _draggingOut, _closed, _dragging, _satellitesLeft;
    private TimeSpan? _overSince, _awaySince;
    private TimeSpan _lastDragOver;
    private MediaInfo? _lastTrack;
    private Native.POINT _pressedAt;
    private object? _pressedOn;
    private Rect _room = new(-5000, -5000, 10000, 10000);

    public nint Handle { get; private set; }
    public event Action? SettingsRequested;
    public event Action<Point>? MenuRequested;
    public event Action<nint, nint>? PowerMessage;
    public event Action? HotkeyPressed;
    /// <summary>The user dragged the island somewhere else.</summary>
    public event Action? Moved;

    public IslandWindow(Model model)
    {
        _model = model;
        Title = "Islet";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        UseLayoutRounding = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);

        _idle = new IdleView(model);
        _expanded = new ExpandedView(model) { OpenSettings = () => SettingsRequested?.Invoke(), DraggingOut = on => _draggingOut = on };
        _expanded.LayoutChanged += Retarget;
        _bubble = new Bubble(model);
        _sharedArt = new(_artwork, Artwork.Base);
        _sharedBars = new(_bars, 18);
        _bars.Loudness = () => _model.Settings.Motion == MotionFeel.Reduced ? 0.3 : _model.Audio.Peak();

        _stage.Children.Add(_bubble);
        _stage.Children.Add(_dot);
        _stage.Children.Add(_shape);
        _stage.Children.Add(_content);
        foreach (var s in new[] { _sharedArt, _sharedBars })
        {
            s.Element.RenderTransform = s.Transform;
            s.Element.Opacity = 0;
            Panel.SetZIndex(s.Element, 1);
            _content.Children.Add(s.Element);
        }
        Content = _stage;

        _stage.MouseEnter += (_, _) => StartPointer();
        _stage.MouseMove += (_, _) => StartPointer();
        _stage.MouseLeftButtonDown += OnPress;
        _stage.MouseLeftButtonUp += OnRelease;
        // Also hears releases that something inside already dealt with, so a press can never be left hanging.
        _stage.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler((_, _) => _pressed = false), true);
        _stage.LostMouseCapture += (_, _) => EndDrag();
        _stage.MouseRightButtonUp += (_, e) => { e.Handled = true; _hoverBlocked = true; MenuRequested?.Invoke(e.GetPosition(this)); };
        _stage.MouseWheel += OnWheel;
        _stage.AllowDrop = true;
        _stage.DragEnter += OnDragOver;
        _stage.DragOver += OnDragOver;
        _stage.Drop += OnDrop;

        _pointer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
        _pointer.Tick += (_, _) => TrackPointer();
        _deadline = new DispatcherTimer(DispatcherPriority.Normal);
        _deadline.Tick += (_, _) => { _deadline.Stop(); _model.State.Tick(Clock.Now); ScheduleDeadline(); };
        _beat = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(200) };
        _beat.Tick += (_, _) => Beat();

        model.State.Changed += p => { Present(p); ScheduleDeadline(); };
        model.Media.Changed += OnMedia;
        model.ClocksChanged += () => { RefreshVisible(); ScheduleBeat(); };
        model.SettingsChanged += ApplySettings;

        ApplySettings();
        SnapAll();
    }

    // ---- Window plumbing

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Handle = new WindowInteropHelper(this).Handle;
        var style = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
        Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, style | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        HwndSource.FromHwnd(Handle)!.AddHook(OnMessage);
        Reposition();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.BeginInvoke(Reposition);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        StopFrames();
        _pointer.Stop(); _deadline.Stop(); _beat.Stop();
        base.OnClosed(e);
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        switch (message)
        {
            case Native.WM_MOUSEACTIVATE:
                // Clicking the island must not take focus from whatever the user is typing in.
                handled = true;
                return 3;
            case Native.WM_DISPLAYCHANGE:
            case Native.WM_SETTINGCHANGE:
                Dispatcher.BeginInvoke(DispatcherPriority.Background, Reposition);
                break;
            case Native.WM_POWERBROADCAST:
                PowerMessage?.Invoke(wParam, lParam);
                if (wParam == Native.PBT_APMRESUMEAUTOMATIC) Dispatcher.BeginInvoke(DispatcherPriority.Background, Reposition);
                break;
            case Native.WM_HOTKEY:
                handled = true;
                HotkeyPressed?.Invoke();
                break;
        }
        return 0;
    }

    /// <summary>Notch only makes sense against the top edge; anywhere else it's a pill.</summary>
    private bool IsNotch => S.Style == IslandStyle.Notch && S.VerticalPosition is null && !_dragging;
    private double TopGap => IsNotch ? 0 : S.TopOffset;

    /// <summary>Puts the island where the settings say. Works in physical pixels, which is the only thing that is right with mixed scaling.</summary>
    public void Reposition() => MoveTo(glide: false);

    private void MoveTo(bool glide)
    {
        if (Handle == 0 || _closed || _dragging) return;
        var displays = Native.Displays();
        var d = displays.FirstOrDefault(x => x.Name == S.Display) ?? displays.FirstOrDefault(x => x.IsPrimary) ?? displays.FirstOrDefault();
        if (d is null) return;

        double k = d.Scale * S.Scale;
        double screenWidth = (d.Bounds.R - d.Bounds.L) / k, screenHeight = (d.Bounds.B - d.Bounds.T) / k;
        var (centre, top) = ScreenPlacement.Locate(S, screenWidth, screenHeight);
        double left = centre - StageWidth / 2, up = top - PillTop, margin = ScreenPlacement.Margin;
        _room = new Rect(margin - left, (S.VerticalPosition is null ? 0 : margin) - up, Math.Max(1, screenWidth - 2 * margin), Math.Max(1, screenHeight - margin - (S.VerticalPosition is null ? 0 : margin)));
        // Docked, the island slides away past the top edge. Cut it off there or it would show on a display above.
        _stage.Clip = S.VerticalPosition is null ? new RectangleGeometry(new Rect(-Flare, -up, StageWidth + 2 * Flare, StageHeight + up + Flare)) : null;

        double x = d.Bounds.L + left * k, y = d.Bounds.T + up * k;
        _windowX.Target = x;
        _windowY.Target = y;
        if (!glide) { _windowX.Snap(x); _windowY.Snap(y); }
        PlaceWindow((int)Math.Ceiling(Width * d.Scale), (int)Math.Ceiling(Height * d.Scale));
        Retarget();
    }

    private void PlaceWindow(int width = 0, int height = 0) =>
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, (int)Math.Round(_windowX.Value), (int)Math.Round(_windowY.Value), width, height,
            Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER | (width == 0 ? Native.SWP_NOSIZE : 0));

    /// <summary>Some apps make themselves topmost too; this puts the island back above them.</summary>
    public void KeepOnTop()
    {
        if (Handle != 0 && IsVisible && !MenuOpen) Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
    }

    // ---- Settings

    private Settings S => _model.Settings;

    private void ApplySettings()
    {
        Width = StageWidth * S.Scale;
        Height = StageHeight * S.Scale;
        _stage.LayoutTransform = new ScaleTransform(S.Scale, S.Scale);

        FontFamily fallback = new("Segoe UI Variable Display, Segoe UI Variable, Segoe UI, Inter");
        try { FontFamily = S.Font.Length > 0 ? new FontFamily($"{S.Font}, Segoe UI Variable Display, Segoe UI") : fallback; }
        catch (ArgumentException) { FontFamily = fallback; }

        Rgb.TryParse(S.Background, out var back);
        var fill = Ui.Of(back, S.Opacity);
        _shape.SetLook(fill, S.Border);
        _bubble.SetLook(fill, S.Border);
        _dot.SetLook(fill, S.Border);
        _shape.Effect = S.Shadow ? _shadow : null;

        var (response, damping) = S.Motion switch
        {
            MotionFeel.Snappy => (0.30, 0.82),
            MotionFeel.Bouncy => (0.46, 0.62),
            MotionFeel.Reduced => (0.22, 1.0),
            _ => (0.42, 0.78),
        };
        foreach (var s in new[] { _width, _height, _radius, _drop, _bubbleIn, _dotIn, _open, _shiftX, _shiftY }) s.Tune(response, damping);
        foreach (var s in new[] { _windowX, _windowY }) s.Tune(0.34, Math.Max(damping, 0.8));
        foreach (var s in new[] { _grabX, _grabY }) s.Tune(0.25, 1);
        _radius.Damping = _open.Damping = 1;
        foreach (var s in new[] { _sharedArt, _sharedBars })
        {
            foreach (var x in s.All) x.Tune(response, damping);
            s.Presence.Tune(0.28, 1);
        }

        foreach (var v in _compact.Values) v.Refresh();
        _expanded.Show(_expanded.Tab);
        _model.State.SetIdleHiding(S.WhenIdle == IdleBehaviour.Hide, false);
        Reposition();
        Present(_model.State.Current);
        ScheduleBeat();
    }

    // ---- What to show

    private void Present(Presentation p)
    {
        IslandView? next = p.Mode switch
        {
            PresentationMode.Expanded => _expanded,
            PresentationMode.Alert => AlertViewFor(p.Alert!),
            PresentationMode.Compact => Compact(p.Primary!.Value),
            PresentationMode.Idle => _idle,
            _ => null,
        };

        _drop.Target = next is null ? 0 : 1;
        if (next is null) { _expanded.SetDropHint(false); _over = false; _pinned = false; }
        else if (!ReferenceEquals(next, _view)) SwitchTo(next);
        _idle.SetShowing(ReferenceEquals(next, _idle));
        _view?.Refresh();

        bool side = p.Mode is PresentationMode.Compact && p.Secondary is not null;
        if (side) _bubble.Show(p.Secondary!.Value);
        _bubbleIn.Target = side ? 1 : 0;
        Retarget();
        ScheduleBeat();
        if (next is null || p.Mode == PresentationMode.Alert || _over) StartPointer();
    }

    private CompactView Compact(ActivityKind kind) => _compact.TryGetValue(kind, out var v) ? v : _compact[kind] = new CompactView(_model, kind);

    private IslandView AlertViewFor(Alert alert)
    {
        if (_view is AlertView current && (ReferenceEquals(current.Alert, alert) || current.TryUpdate(alert))) return current;
        return new AlertView(_model, alert, () => _model.State.Dismiss(Clock.Now));
    }

    private void SwitchTo(IslandView view)
    {
        bool still = S.Motion == MotionFeel.Reduced;
        foreach (var l in _layers)
        {
            l.Presence.Tune(still ? 0.12 : 0.22, 1);
            l.Presence.Target = 0;
            l.View.IsHitTestVisible = false;
        }
        var layer = _layers.FirstOrDefault(l => ReferenceEquals(l.View, view));
        if (layer is null)
        {
            layer = new Layer(view);
            view.RenderTransform = layer.Transform;
            view.Opacity = 0;
            _layers.Add(layer);
            _content.Children.Add(view);
        }
        layer.Presence.Tune(still ? 0.2 : 0.44, 1);
        layer.Presence.Target = 1;
        view.IsHitTestVisible = true;
        _view = view;
    }

    /// <summary>Points every spring at the current view's layout.</summary>
    private void Retarget()
    {
        if (_view is not { } v) return;
        bool open = ReferenceEquals(v, _expanded);
        bool swell = _over && !open && S.Motion != MotionFeel.Reduced;
        double squeeze = _pressed && !open ? 0.96 : 1;

        _width.Target = (v.Width + (swell ? 10 : 0)) * squeeze;
        _height.Target = (v.Height + (swell ? 3 : 0)) * squeeze;
        double natural = v.Radius ?? _height.Target / 2;
        _radius.Target = IsNotch ? Math.Min(natural, open ? 30 : 13) : Math.Min(natural, v.Height / 2 + 2);
        _open.Target = open ? 1 : _dragging ? 0.8 : v.Radius is not null ? 0.7 : 0;

        // Slide just enough to stay on screen. While being carried it simply stays under the pointer.
        double w = _width.Target, h = _height.Target;
        _shiftX.Target = _dragging ? 0 : ScreenPlacement.Shift((StageWidth - w) / 2, w, _room.Left, _room.Right);
        _shiftY.Target = _dragging ? 0 : ScreenPlacement.Shift(PillTop, h, _room.Top, _room.Bottom);
        double wanted = (_bubbleIn.Target > 0 ? S.Height + 8 : 0) + (_dotIn.Target > 0 ? 25 : 0);
        _satellitesLeft = (StageWidth + w) / 2 + _shiftX.Target + wanted > _room.Right;
        Place(_sharedArt, v.Art);
        Place(_sharedBars, v.Equalizer);

        var media = _model.Media.Current;
        _artwork.Set(media?.Art);
        _bars.Set(media?.IsPlaying == true, _sharedBars.Presence.Target > 0 && _drop.Target > 0, _model.Accent);
        Animate();
    }

    private static void Place(Shared s, Placement? at)
    {
        s.Presence.Target = at is null ? 0 : 1;
        if (at is not { } p) return;
        // Nothing to travel from if it wasn't visible, so appear in place.
        bool jump = s.Presence.Value < 0.05;
        void Go(Spring spring, double to) { if (jump) spring.Snap(to); else spring.Target = to; }
        Go(s.X, p.X); Go(s.Y, p.Y); Go(s.Size, p.Size); Go(s.Radius, p.Size > 0 ? p.Radius / p.Size : 0);
    }

    // ---- Animation

    private IEnumerable<Spring> Springs()
    {
        foreach (var s in new[] { _width, _height, _radius, _drop, _bubbleIn, _dotIn, _open, _shiftX, _shiftY }) yield return s;
        foreach (var s in _sharedArt.All) yield return s;
        foreach (var s in _sharedBars.All) yield return s;
        foreach (var l in _layers) yield return l.Presence;
    }

    private void Animate()
    {
        if (_animating || _closed) return;
        _animating = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopFrames()
    {
        if (!_animating) return;
        _animating = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void SnapAll()
    {
        foreach (var s in Springs()) s.Snap(s.Target);
        Draw();
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        // WPF can raise this more than once for the same frame.
        if (now == _lastFrame) return;
        double dt = _lastFrame == TimeSpan.Zero ? 1 / 120d : Math.Min((now - _lastFrame).TotalSeconds, 0.05);
        _lastFrame = now;

        bool moving = false;
        foreach (var s in Springs())
        {
            s.Step(dt);
            moving |= !s.IsSettled;
        }
        moving |= MoveWindow(dt);
        Draw();
        for (int i = _layers.Count - 1; i >= 0; i--)
        {
            var l = _layers[i];
            if (l.Presence.Target != 0 || !l.Presence.IsSettled) continue;
            _content.Children.Remove(l.View);
            l.View.Effect = null;
            _layers.RemoveAt(i);
        }
        if (!moving) StopFrames();
    }

    private Rect _outline;

    private void Draw()
    {
        bool notch = IsNotch, docked = S.VerticalPosition is null && !_dragging;
        double drop = _drop.Value, w = Math.Max(8, _width.Value), h = Math.Max(8, _height.Value);
        double top = PillTop + _shiftY.Value;
        if (docked) top -= (1 - drop) * (h + TopGap + 6);
        else
        {
            // Out in the open there's no edge to slide behind, so it shrinks and fades instead.
            double size = 0.6 + 0.4 * drop;
            (w, h, top) = (Math.Max(8, w * size), Math.Max(8, h * size), top + h * (1 - size) / 2);
        }
        _stage.Opacity = docked ? 1 : Smooth(drop);
        _outline = new Rect((StageWidth - w) / 2 + _shiftX.Value, top, w, h);

        var geometry = notch ? IslandGeometry.Notch(_outline, _radius.Value, Flare) : IslandGeometry.Island(_outline, _radius.Value);
        _shape.SetOutline(geometry);
        _content.Clip = geometry;
        _shadow.Opacity = Math.Clamp(_open.Value, 0, 1) * 0.55;
        // An invisible shadow still costs a blur pass, so take it off altogether.
        var wanted = S.Shadow && _open.Value > 0.01 ? _shadow : null;
        if (!ReferenceEquals(_shape.Effect, wanted)) _shape.Effect = wanted;

        foreach (var l in _layers) DrawLayer(l);
        DrawShared(_sharedArt, _outline.Left + _sharedArt.X.Value);
        DrawShared(_sharedBars, _outline.Right - _sharedBars.X.Value - 20 * _sharedBars.Size.Value / 18);
        _artwork.SetRadius(Math.Clamp(_sharedArt.Radius.Value, 0, 0.5));

        double small = S.Height, gap = notch ? Flare : 0, side = Smooth(_bubbleIn.Value), dotSize = 18;
        double bubbleOut = _bubbleIn.Value * (small + 8), dotOut = Math.Max(0, bubbleOut) + _dotIn.Value * (dotSize + 7);
        double bubbleX = _satellitesLeft ? _outline.Left - gap - bubbleOut : _outline.Right + gap - small + bubbleOut;
        double dotX = _satellitesLeft ? _outline.Left - gap - dotOut : _outline.Right + gap - dotSize + dotOut;
        DrawSatellite(_bubble, bubbleX, top + (h - small) / 2 + (notch ? 4 : 0), small, side, 0.55 + 0.45 * _bubbleIn.Value);
        DrawSatellite(_dot, dotX, top + (Math.Min(h, S.Height) - dotSize) / 2, dotSize, Smooth(_dotIn.Value) * Smooth(drop), 0.5 + 0.5 * _dotIn.Value);
    }

    private static double Smooth(double t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

    private void DrawLayer(Layer l)
    {
        double p = Math.Clamp(l.Presence.Value, 0, 1);
        bool leaving = l.Presence.Target == 0, still = S.Motion == MotionFeel.Reduced;
        // Arriving content waits for the shape to make room; leaving content gets out of the way at once.
        l.View.Opacity = leaving ? p * p : Smooth((p - 0.3) / 0.7);

        double vw = l.View.Width, vh = l.View.Height;
        double k = still ? 1 : 0.84 + 0.16 * p;
        // While settled, follow the shape's own swell and squeeze so text breathes with it.
        double breathe = ReferenceEquals(l.View, _view) && !ReferenceEquals(l.View, _expanded) ? Math.Clamp(_outline.Height / vh, 0.94, 1.1) : 1;
        double x = _outline.Left + _outline.Width / 2 - vw * k / 2;
        double y = _outline.Top + (Math.Min(_outline.Height, vh) - vh * k) / 2;
        if (breathe != 1 && p > 0.99) { k *= breathe; x = _outline.Left + _outline.Width / 2 - vw * k / 2; y = _outline.Top + (_outline.Height - vh * k) / 2; }
        l.Transform.Matrix = new Matrix(k, 0, 0, k, x, y);

        double blur = still ? 0 : (1 - p) * 14;
        if (blur < 0.35)
        {
            if (l.Blur is not null) { l.View.Effect = null; l.Blur = null; }
            return;
        }
        if (l.Blur is null) l.View.Effect = l.Blur = new BlurEffect { RenderingBias = RenderingBias.Performance, KernelType = KernelType.Gaussian };
        l.Blur.Radius = blur;
    }

    private void DrawShared(Shared s, double x)
    {
        double k = s.Size.Value / s.BaseSize * (0.8 + 0.2 * s.Presence.Value);
        double inset = s.Size.Value * 0.1 * (1 - s.Presence.Value);
        double centre = ReferenceEquals(_view, _expanded) ? 0 : (_outline.Height - _view?.Height ?? 0) / 2;
        s.Element.Opacity = Smooth(s.Presence.Value);
        s.Transform.Matrix = new Matrix(k, 0, 0, k, x + inset, _outline.Top + s.Y.Value + inset + centre);
    }

    private static void DrawSatellite(FrameworkElement e, double x, double y, double size, double opacity, double scale)
    {
        e.Opacity = opacity;
        e.IsHitTestVisible = opacity > 0.5;
        double k = scale * size / e.Width;
        e.RenderTransform = new MatrixTransform(k, 0, 0, k, x + size * (1 - scale) / 2, y + size * (1 - scale) / 2);
    }

    // ---- Time

    private void ScheduleDeadline()
    {
        _deadline.Stop();
        if (_model.State.NextDeadline is not { } due) return;
        _deadline.Interval = due - Clock.Now is var wait && wait > TimeSpan.FromMilliseconds(1) ? wait : TimeSpan.FromMilliseconds(1);
        _deadline.Start();
    }

    private void ScheduleBeat()
    {
        bool clockOnPill = _model.State.Current.Mode == PresentationMode.Idle && S.IdleShows == IdleContent.Clock;
        if (_model.NeedsBeat || clockOnPill || _model.State.IsExpanded) { if (!_beat.IsEnabled) _beat.Start(); }
        else _beat.Stop();
    }

    private void Beat()
    {
        _model.Beat();
        if (_model.State.Current.Mode != PresentationMode.Hidden) RefreshVisible();
        ScheduleBeat();
    }

    private void RefreshVisible()
    {
        _view?.Refresh();
        if (_bubbleIn.Target > 0) _bubble.Refresh();
    }

    private void OnMedia()
    {
        _model.SyncMedia();
        var now = S.Media ? _model.Media.Current : null;
        _expanded.MediaChanged();
        _bubble.InvalidateVisual();
        if (_compact.TryGetValue(ActivityKind.Media, out var pill)) pill.Refresh();
        Retarget();
        ScheduleBeat();

        // Announce a new song once it is actually playing, unless its name is already on the pill.
        if (now is { IsPlaying: true } && !now.SameTrack(_lastTrack))
        {
            _lastTrack = now;
            bool named = S.SongTitle == SongTitle.Always && _model.State.Current.Primary == ActivityKind.Media;
            if (S.SongTitle != SongTitle.Never && !named) _model.Post(new Alert(AlertKind.Track, now.Title, now.Artist));
        }
    }

    // ---- Pointer

    public void SetPrivacy(bool mic, bool camera)
    {
        bool on = S.PrivacyDots && (mic || camera);
        if (on) _dot.Set(camera ? Ui.Green : Ui.Orange, camera ? "Camera in use" : "Microphone in use");
        _dotIn.Target = on ? 1 : 0;
        Retarget();
    }

    public void ToggleExpanded()
    {
        if (_model.State.IsExpanded) { Collapse(); return; }
        _pinned = true;
        Expand();
    }

    public void ShowTab(Tab tab)
    {
        _pinned = true;
        Expand();
        _expanded.Show(tab);
    }

    private void Expand()
    {
        if (_model.State.Current.Mode == PresentationMode.Hidden && _model.State.Current.Alert is null && _suppressed) return;
        if (!_model.State.IsExpanded)
        {
            var p = _model.State.Current;
            _model.Shelf.Prune();
            _expanded.Show(p.Primary is ActivityKind.Timer or ActivityKind.Stopwatch ? Tab.Timer : Tab.Home);
        }
        _model.State.SetExpanded(true, Clock.Now);
        StartPointer();
    }

    public void Collapse()
    {
        _pinned = false;
        _expanded.SetDropHint(false);
        _model.State.SetExpanded(false, Clock.Now);
    }

    private bool _suppressed;

    public void SetSuppressed(bool on)
    {
        _suppressed = on;
        _model.State.SetSuppressed(on, Clock.Now);
    }

    private void StartPointer()
    {
        if (!_pointer.IsEnabled) _pointer.Start();
    }

    private Rect Resting => new((StageWidth - _width.Target) / 2 + _shiftX.Target, PillTop + _shiftY.Target, _width.Target, _height.Target);

    private bool PointerInside()
    {
        if (Handle == 0 || !Native.GetCursorPos(out var p) || PresentationSource.FromVisual(_stage) is null) return false;
        Point at;
        try { at = _stage.PointFromScreen(new Point(p.X, p.Y)); }
        catch (InvalidOperationException) { return false; }
        // Count both where the island is and where it is heading, or a moving edge would flicker.
        var area = Resting;
        area.Union(_outline);
        double margin = _model.State.IsExpanded ? 10 : 2;
        area.Inflate(margin, margin);
        if (S.VerticalPosition is null) area.Union(new Point(area.Left, PillTop - TopGap - 4));
        return area.Contains(at);
    }

    /// <summary>
    /// The single source of truth for hovering. Mouse enter/leave events can go missing around layered
    /// windows and drags, so while anything is happening this simply asks where the cursor is.
    /// </summary>
    private void TrackPointer()
    {
        if (_dragging) return;
        if (_pressed && S.DragToMove && Mouse.LeftButton == MouseButtonState.Pressed && Native.GetCursorPos(out var at)
            && Math.Max(Math.Abs(at.X - _pressedAt.X), Math.Abs(at.Y - _pressedAt.Y)) > 5 * Pixels) { BeginDrag(); return; }

        var now = Clock.Now;
        var mode = _model.State.Current.Mode;
        bool over = mode != PresentationMode.Hidden && PointerInside();
        bool dropping = now - _lastDragOver < TimeSpan.FromMilliseconds(300) && _lastDragOver > TimeSpan.Zero;
        if (_model.State.IsExpanded && !dropping) _expanded.SetDropHint(false);

        if (over != _over)
        {
            _over = over;
            _overSince = over ? now : null;
            _awaySince = over ? null : now;
            if (!over) { _hoverBlocked = false; _pressed = false; }
            Retarget();
        }
        _model.State.Hold(over && mode == PresentationMode.Alert, now);
        ScheduleDeadline();

        if (over)
        {
            _pinned = false;
            if (S.ExpandOn == ExpandTrigger.Hover && !_hoverBlocked && !_pressed && !MenuOpen && Mouse.RightButton == MouseButtonState.Released
                && mode is (PresentationMode.Idle or PresentationMode.Compact)
                && now - _overSince >= TimeSpan.FromMilliseconds(S.HoverDelayMs)) Expand();
            return;
        }

        if (_model.State.IsExpanded)
        {
            bool busy = _pinned || dropping || _draggingOut || MenuOpen || Mouse.Captured is not null;
            if (busy) _awaySince = now;
            else if (now - (_awaySince ??= now) >= TimeSpan.FromMilliseconds(S.CollapseDelayMs)) Collapse();
        }
        else if (mode != PresentationMode.Alert) _pointer.Stop();
    }

    public bool MenuOpen { get; set; }

    /// <summary>With auto-hide on, pointing at the top edge, or at the spot it was dragged to, brings the island back.</summary>
    public void WatchEdge()
    {
        if (S.WhenIdle != IdleBehaviour.Hide || _suppressed || _dragging || _model.State.IsExpanded) return;
        if (!Native.GetCursorPos(out var p) || PresentationSource.FromVisual(_stage) is null) return;
        var at = _stage.PointFromScreen(new Point(p.X, p.Y));
        bool showing = _model.State.Current.Mode == PresentationMode.Idle, docked = S.VerticalPosition is null;
        double edge = PillTop - TopGap, half = S.IdleWidth / 2 + (docked ? 30 : 8);
        double from = docked ? edge - 2 : PillTop - 8, to = docked && !showing ? edge + 2 : PillTop + S.Height + 8;
        _model.State.SetIdleHiding(true, Math.Abs(at.X - StageWidth / 2) < half && at.Y >= from && at.Y < to);
    }

    // ---- Dragging

    /// <summary>Physical pixels per stage unit on the display the window is on now.</summary>
    private double Pixels => VisualTreeHelper.GetDpi(this).DpiScaleX * S.Scale;

    private void BeginDrag()
    {
        if (!Native.GetWindowRect(Handle, out var window) || !Mouse.Capture(_stage)) return;
        double k = Pixels;
        _dragging = true;
        _hoverBlocked = true;
        _stage.Clip = null;

        Collapse();
        Retarget();

        // Picked up from the open island, the pill shrinks and slips under the pointer.
        double x = (_pressedAt.X - window.L) / k, y = (_pressedAt.Y - window.T) / k, half = _width.Target / 2 - 14;
        _grabX.Snap(x);
        _grabY.Snap(y);
        _grabX.Target = Math.Clamp(x, StageWidth / 2 - half, StageWidth / 2 + half);
        _grabY.Target = Math.Clamp(y, PillTop + 6, PillTop + S.Height - 6);
        Cursor = Cursors.SizeAll;
    }

    /// <summary>One frame of carrying the window, or of letting it settle. Returns whether there is more to do.</summary>
    private bool MoveWindow(double dt)
    {
        if (_dragging)
        {
            if (Mouse.LeftButton != MouseButtonState.Pressed) { EndDrag(); return true; }
            _grabX.Step(dt);
            _grabY.Step(dt);
            if (Native.GetCursorPos(out var p))
            {
                _windowX.Snap(p.X - _grabX.Value * Pixels);
                _windowY.Snap(p.Y - _grabY.Value * Pixels);
                PlaceWindow();
            }
            return true;
        }
        if (_windowX.IsSettled && _windowY.IsSettled) return false;
        _windowX.Step(dt);
        _windowY.Step(dt);
        PlaceWindow();
        return true;
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        _pressed = false;
        Cursor = null;
        if (_stage.IsMouseCaptured) _stage.ReleaseMouseCapture();

        // The screen under the middle of the pill is the one it was dropped on.
        double was = Pixels;
        double x = _windowX.Value + StageWidth / 2 * was, y = _windowY.Value + PillTop * was;
        var monitor = Native.MonitorFromPoint(new Native.POINT { X = (int)x, Y = (int)(y + S.Height / 2 * was) }, 2);
        if (Native.Describe(monitor) is { } d)
        {
            double k = d.Scale * S.Scale;
            S.Display = d.IsPrimary ? "" : d.Name;
            ScreenPlacement.Drop(S, (x - d.Bounds.L) / k, (y - d.Bounds.T) / k, (d.Bounds.R - d.Bounds.L) / k, (d.Bounds.B - d.Bounds.T) / k);
        }
        MoveTo(glide: S.Motion != MotionFeel.Reduced);
        StartPointer();
        Moved?.Invoke();
    }

    public void MoveHome()
    {
        S.VerticalPosition = null;
        S.HorizontalPosition = 50;
        MoveTo(glide: true);
        Moved?.Invoke();
    }

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        _pressed = Native.GetCursorPos(out _pressedAt);
        _pressedOn = e.OriginalSource;
        StartPointer();
        Retarget();
    }

    private void OnRelease(object sender, MouseButtonEventArgs e)
    {
        if (_dragging) { EndDrag(); return; }
        if (!_pressed) return;
        _pressed = false;
        var p = _model.State.Current;
        if (_pressedOn is Bubble && p.Secondary is { } side)
        {
            Expand();
            _expanded.Show(side == ActivityKind.Media ? Tab.Home : Tab.Timer);
        }
        else if (p.Mode == PresentationMode.Expanded)
        {
            // Clicks on empty parts of the open island do nothing; it closes when the pointer leaves.
        }
        else if (_view?.OnClick() != true) Expand();
        else _hoverBlocked = true;
        Retarget();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (!S.ScrollChangesVolume) return;
        e.Handled = true;
        _model.Audio.Nudge(Math.Sign(e.Delta) * 0.02);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_draggingOut || !e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.None; return; }
        e.Effects = (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy;
        _lastDragOver = Clock.Now;
        if (!_model.State.IsExpanded) Expand();
        if (_expanded.Tab != Tab.Shelf) _expanded.Show(Tab.Shelf);
        _expanded.SetDropHint(true);
        StartPointer();
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        _lastDragOver = TimeSpan.Zero;
        _expanded.SetDropHint(false);
        if (_draggingOut || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        // Report "copy" whatever was offered: answering "move" would make Explorer delete the original.
        e.Effects = DragDropEffects.Copy;
        _model.Shelf.Add(files);
    }
}

/// <summary>The second activity, as a small circle beside the island.</summary>
internal sealed class Bubble : FrameworkElement
{
    private const double Box = 36;
    private readonly Model _model;
    private Brush _fill = Brushes.Black;
    private Pen? _edge;
    private ActivityKind _kind;

    public Bubble(Model model)
    {
        _model = model;
        Width = Height = Box;
        Opacity = 0;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public void SetLook(Brush fill, bool border)
    {
        (_fill, _edge) = (fill, border ? new Pen(Ui.Frozen(Color.FromArgb(0x26, 255, 255, 255)), 1) : null);
        InvalidateVisual();
    }

    public void Show(ActivityKind kind) { _kind = kind; InvalidateVisual(); }
    public void Refresh() { if (_kind == ActivityKind.Timer) InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        var c = new Point(Box / 2, Box / 2);
        dc.DrawEllipse(_fill, _edge, c, Box / 2, Box / 2);
        if (_kind == ActivityKind.Media && _model.Media.Current?.Art is { } art)
        {
            dc.PushClip(new EllipseGeometry(c, 12, 12));
            dc.DrawImage(art, new Rect(c.X - 12, c.Y - 12, 24, 24));
            dc.Pop();
            return;
        }
        var (icon, brush) = _kind switch
        {
            ActivityKind.Media => (Icons.Music, Ui.Of(_model.Accent)),
            ActivityKind.Timer => (Icons.Timer, Ui.Of(Ui.Orange)),
            _ => (Icons.Stopwatch, Ui.Of(Ui.Orange)),
        };
        const double k = 18 / 256d;
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, c.X - 9, c.Y - 9));
        dc.DrawGeometry(brush, null, icon);
        dc.Pop();
    }
}

/// <summary>Orange while the microphone is in use, green for the camera.</summary>
internal sealed class PrivacyDot : FrameworkElement
{
    private Brush _fill = Brushes.Black, _dot = Brushes.Transparent;
    private Pen? _edge;

    public PrivacyDot()
    {
        Width = Height = 18;
        Opacity = 0;
    }

    public void SetLook(Brush fill, bool border)
    {
        (_fill, _edge) = (fill, border ? new Pen(Ui.Frozen(Color.FromArgb(0x26, 255, 255, 255)), 1) : null);
        InvalidateVisual();
    }

    public void Set(Rgb color, string name)
    {
        _dot = Ui.Of(color);
        System.Windows.Automation.AutomationProperties.SetName(this, name);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawEllipse(_fill, _edge, new(9, 9), 9, 9);
        dc.DrawEllipse(_dot, null, new(9, 9), 3.6, 3.6);
    }
}
