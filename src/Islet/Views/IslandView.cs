using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Islet.Controls;
using Islet.Services;
using Clock = Islet.Services.Clock;
using ClockState = Islet.Core.ClockState;

namespace Islet.Views;

/// <summary>Where a shared element (cover art, equaliser) sits inside a view.</summary>
internal readonly record struct Placement(double X, double Y, double Size, double Radius = 0);

/// <summary>
/// One layout the island can take. A view says how big it is and where the shared elements go; the window
/// does all the animating, which is why the artwork can fly from one view to the next.
/// </summary>
internal abstract class IslandView : Canvas
{
    protected IslandView(Model model)
    {
        Model = model;
        SnapsToDevicePixels = false;
        UseLayoutRounding = false;
    }

    protected Model Model { get; }

    /// <summary>Corner radius, or null for a pill.</summary>
    public virtual double? Radius => null;
    public virtual Placement? Art => null;
    /// <summary>Equaliser position, X measured from the right edge.</summary>
    public virtual Placement? Equalizer => null;

    public event Action? LayoutChanged;
    protected void OnLayoutChanged() => LayoutChanged?.Invoke();

    /// <summary>Called on every beat while visible.</summary>
    public virtual void Refresh() { }

    /// <summary>Returns true if the click was dealt with.</summary>
    public virtual bool OnClick() => false;

    protected static double WidthOf(UIElement e)
    {
        e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return e.DesiredSize.Width;
    }

    protected const double MaxPill = 380;

    /// <summary>Song and artist between the cover and the sound bars. Sets the width to fit them.</summary>
    protected StackPanel AddSong(string title, string artist, double narrowest)
    {
        double left = Height + 4, right = 44, most = MaxPill - left - right - 6;
        var song = Ui.Text(title, 13, weight: FontWeights.SemiBold);
        var by = Ui.Text(artist, 13, Ui.Secondary);
        by.Margin = new Thickness(6, 0, 0, 0);
        // The title gets the space first; the artist takes what is left, or is dropped if that is too little.
        double full = WidthOf(song);
        song.MaxWidth = artist.Length > 0 ? Math.Max(200, most - WidthOf(by)) : most;
        by.MaxWidth = Math.Max(0, most - Math.Min(full, song.MaxWidth));
        if (artist.Length == 0 || by.MaxWidth < 40) { by.Visibility = Visibility.Collapsed; song.MaxWidth = most; }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { song, by } };
        Width = Math.Clamp(left + WidthOf(row) + right + 6, narrowest, MaxPill);
        Middle(row, left);
        return row;
    }

    protected void Middle(FrameworkElement e, double? left = null, double? right = null)
    {
        e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        SetTop(e, (Height - e.DesiredSize.Height) / 2);
        if (left is { } l) SetLeft(e, l);
        if (right is { } r) SetRight(e, r);
        if (!Children.Contains(e)) Children.Add(e);
    }
}

/// <summary>The bare pill, or a clock with a slow light behind it. The digits roll over on the minute.</summary>
internal sealed class IdleView : IslandView
{
    private readonly Backdrop _backdrop = new();
    private readonly TextBlock _clock = Ui.Digits("", 13.5), _old = Ui.Digits("", 13.5);
    private readonly TranslateTransform _rise = new(), _leave = new();
    private bool _showing;

    public IdleView(Model model) : base(model)
    {
        Children.Add(_backdrop);
        _clock.RenderTransform = _rise;
        _old.RenderTransform = _leave;
        _old.Opacity = 0;
        Refresh();
    }

    /// <summary>Whether this is what the island is showing right now; otherwise nothing here moves.</summary>
    public void SetShowing(bool on)
    {
        _showing = on;
        Refresh();
    }

    public override void Refresh()
    {
        var s = Model.Settings;
        bool clock = s.IdleShows == IdleContent.Clock;
        bool still = s.Motion == MotionFeel.Reduced || Model.Power.SaverOn;
        _backdrop.Set(clock ? s.Backdrop : IdleBackdrop.None, _showing && !still);

        var text = clock ? DateTime.Now.ToString(s.Use24Hour ? "H:mm" : "h:mm") : "";
        if (text == _clock.Text && Width == s.IdleWidth && Height == s.Height) return;
        bool roll = _showing && !still && _clock.Text.Length > 0 && text.Length > 0 && text != _clock.Text;
        (Width, Height) = (s.IdleWidth, s.Height);
        (_backdrop.Width, _backdrop.Height) = (Width, Height);

        _old.Text = _clock.Text;
        _clock.Text = text;
        Middle(_old, (Width - WidthOf(_old)) / 2);
        Middle(_clock, (Width - WidthOf(_clock)) / 2);
        if (!roll) return;

        var time = TimeSpan.FromMilliseconds(420);
        DoubleAnimation Move(double from, double to) => new(from, to, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }, FillBehavior = FillBehavior.Stop };
        _rise.BeginAnimation(TranslateTransform.YProperty, Move(11, 0));
        _leave.BeginAnimation(TranslateTransform.YProperty, Move(0, -11));
        _clock.BeginAnimation(OpacityProperty, Move(0, 1));
        _old.BeginAnimation(OpacityProperty, Move(1, 0));
    }
}

/// <summary>The compact island: one thing on the left, one on the right, camera-width gap between.</summary>
internal sealed class CompactView : IslandView
{
    private readonly ActivityKind _kind;
    private readonly Ring _ring = new() { Width = 19, Height = 19 };
    private readonly Icon _icon = new() { Data = Icons.Stopwatch, Size = 19, Fill = Ui.Of(Ui.Orange) };
    private readonly TextBlock _time = Ui.Digits("", 13.5, Ui.Of(Ui.Orange));

    public CompactView(Model model, ActivityKind kind) : base(model)
    {
        _kind = kind;
        Refresh();
    }

    public static double WidthFor(Settings s) => s.IdleWidth + 2 * s.Height + 8;

    private double ArtSize => Height - 13;
    public override Placement? Art => _kind == ActivityKind.Media ? new(8, 6.5, ArtSize, ArtSize * 0.27) : null;
    public override Placement? Equalizer => _kind == ActivityKind.Media ? new(13, Height / 2 - 8, 18) : null;

    public override void Refresh()
    {
        if (_kind == ActivityKind.Media) { ShowSong(); return; }
        (Width, Height) = (WidthFor(Model.Settings), Model.Settings.Height);

        bool timer = _kind == ActivityKind.Timer;
        var now = Clock.Now;
        bool paused = (timer ? Model.Timer.State : Model.Stopwatch.State) == ClockState.Paused;
        _time.Text = timer ? TimeText.Format(Model.Timer.Remaining(now), roundUp: true) : TimeText.Format(Model.Stopwatch.Elapsed(now));
        _time.Opacity = paused ? 0.55 : 1;
        if (timer)
        {
            _ring.Set(Model.Timer.Progress(now), Ui.Orange);
            Middle(_ring, 10);
        }
        else Middle(_icon, 10);
        Middle(_time, right: 14);
    }

    private StackPanel? _song;
    private object? _shownSong;

    private void ShowSong()
    {
        var s = Model.Settings;
        var m = s.SongTitle == SongTitle.Always ? Model.Media.Current : null;
        var key = (m?.Title, m?.Artist, s.Height, s.IdleWidth, s.Font);
        if (Equals(key, _shownSong)) return;
        bool first = _shownSong is null;
        _shownSong = key;

        if (_song is not null) Children.Remove(_song);
        _song = null;
        (Width, Height) = (WidthFor(s), s.Height);
        if (m is null) return;
        _song = AddSong(m.Title, m.Artist, WidthFor(s));
        if (first || s.Motion == MotionFeel.Reduced) return;
        _song.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)));
    }
}
