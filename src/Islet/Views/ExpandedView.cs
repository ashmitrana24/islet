using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Islet.Controls;
using Islet.Services;
using Clock = Islet.Services.Clock;
using ClockState = Islet.Core.ClockState;

namespace Islet.Views;

internal enum Tab { Home, Timer, Shelf }

/// <summary>The opened island: a slim header with three tabs, and the tab's content.</summary>
internal sealed class ExpandedView : IslandView
{
    private const double W = 400, Pad = 22, Top = 48;

    private readonly Dictionary<Tab, Button> _tabs = [];
    private readonly TextBlock _clock = Ui.Digits("", 12.5, Ui.Secondary, FontWeights.Medium);
    private readonly TextBlock _battery = Ui.Digits("", 12.5, Ui.Secondary, FontWeights.Medium);
    private readonly BatteryGlyph _batteryGlyph = new() { Width = 23, Height = 11.5, Margin = new Thickness(5, 0, 0, 0) };
    private readonly Canvas _body = new() { Width = W };
    private Action? _refreshBody;
    private bool _bodyHasMedia;
    private bool _dropHint;

    public Tab Tab { get; private set; }
    public Action? OpenSettings { get; set; }
    /// <summary>Raised around dragging a file out, so the island stays open meanwhile.</summary>
    public Action<bool>? DraggingOut { get; set; }

    public ExpandedView(Model model) : base(model)
    {
        Width = W;
        Children.Add(_body.At(0, Top));

        double x = 15;
        foreach (var (tab, icon, name) in new[] { (Tab.Home, Icons.House, "Home"), (Tab.Timer, Icons.Timer, "Timer"), (Tab.Shelf, Icons.Tray, "Shelf") })
        {
            var b = Ui.Button(icon, 28, 16, name, () => Show(tab));
            _tabs[tab] = b;
            Children.Add(b.At(x, 11));
            x += 32;
        }

        var status = new StackPanel { Orientation = Orientation.Horizontal, Height = 28, Children = { _clock, _battery, _batteryGlyph } };
        _battery.Margin = new Thickness(12, 0, 0, 0);
        Children.Add(status.AtRight(50, 11));
        Children.Add(Ui.Button(Icons.Gear, 28, 16, "Settings", () => OpenSettings?.Invoke(), Ui.Secondary).AtRight(15, 11));

        model.Shelf.Changed += () => { if (Tab == Tab.Shelf) Show(Tab.Shelf); };
        model.ClocksChanged += () => { if (Tab == Tab.Timer) Show(Tab.Timer); };
        Show(Tab.Home);
    }

    public override double? Radius => Model.Settings.ExpandedRadius;

    private double ArtInset => Model.Media.Current?.IsPlaying == true ? 0 : 3;
    public override Placement? Art => _bodyHasMedia ? new(Pad + ArtInset, Top + 4 + ArtInset, 58 - 2 * ArtInset, 13) : null;
    public override Placement? Equalizer => _bodyHasMedia ? new(Pad + 2, Top + 22, 24) : null;

    public void Show(Tab tab)
    {
        bool switched = tab != Tab;
        Tab = tab;
        foreach (var (t, b) in _tabs)
        {
            b.Background = t == tab ? Ui.Fill : Brushes.Transparent;
            ((Icon)b.Content).Fill = t == tab ? Ui.White : Ui.Secondary;
        }

        _body.Children.Clear();
        _refreshBody = null;
        _bodyHasMedia = false;
        double height = tab switch { Tab.Timer => BuildClocks(), Tab.Shelf => BuildShelf(), _ => BuildHome() };
        Height = Top + height;
        if (switched && IsVisible && Model.Settings.Motion != MotionFeel.Reduced)
        {
            var t = new TranslateTransform();
            _body.RenderTransform = t;
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase() });
            _body.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }
        Refresh();
        OnLayoutChanged();
    }

    /// <summary>
    /// Rebuilds the home tab when something visible about the media changed. Waits for the mouse button to
    /// come up first, so a track change can't pull a button or the seek bar out from under the pointer.
    /// </summary>
    public void MediaChanged()
    {
        if (Tab != Tab.Home || Equals(MediaKey, _shownMedia)) return;
        if (Mouse.LeftButton == MouseButtonState.Pressed && IsVisible) return;
        Show(Tab.Home);
    }

    private object? _shownMedia;

    private object? MediaKey => Model.Settings.Media && Model.Media.Current is { } m
        ? (m.Title, m.Artist, m.IsPlaying, m.Duration > TimeSpan.Zero, m.Duration >= TimeSpan.FromHours(1), m.CanSeek, m.CanNext, m.CanPrevious)
        : null;

    public override void Refresh()
    {
        MediaChanged();
        _clock.Text = Time(DateTime.Now);
        var p = Model.Power;
        _battery.Visibility = _batteryGlyph.Visibility = p.HasBattery ? Visibility.Visible : Visibility.Collapsed;
        if (p.HasBattery)
        {
            _battery.Text = $"{p.Percent}%";
            _batteryGlyph.Set(p.Percent / 100d, p.PluggedIn ? Ui.Green : p.Percent <= Model.Settings.LowBatteryPercent ? Ui.Red : Palette.Neutral);
        }
        _refreshBody?.Invoke();
    }

    private string Time(DateTime t) => t.ToString(Model.Settings.Use24Hour ? "H:mm" : "h:mm tt", CultureInfo.CurrentCulture);

    // ---- Home

    private double BuildHome()
    {
        _shownMedia = MediaKey;
        if (Model.Settings.Media && Model.Media.Current is { } m) return BuildMedia(m);

        var now = DateTime.Now;
        var time = Ui.Digits("", 46, weight: FontWeights.SemiBold);
        var date = Ui.Text("", 14, Ui.Secondary);
        _body.Children.Add(time.At(Pad, -6));
        _body.Children.Add(date.At(Pad + 2, 54));
        _refreshBody = () =>
        {
            time.Text = DateTime.Now.ToString(Model.Settings.Use24Hour ? "H:mm" : "h:mm", CultureInfo.CurrentCulture);
            date.Text = DateTime.Now.ToString("dddd, d MMMM", CultureInfo.CurrentCulture);
        };

        // The week, with today marked.
        var culture = CultureInfo.CurrentCulture.DateTimeFormat;
        var start = now.Date.AddDays(-(((int)now.DayOfWeek - (int)culture.FirstDayOfWeek + 7) % 7));
        for (int i = 0; i < 7; i++)
        {
            var day = start.AddDays(i);
            bool today = day == now.Date;
            double x = W - Pad - 7 * 26 + i * 26;
            var letter = Ui.Text(culture.GetShortestDayName(day.DayOfWeek)[..1], 10.5, today ? Ui.White : Ui.Secondary, FontWeights.SemiBold);
            letter.Width = 24;
            letter.TextAlignment = TextAlignment.Center;
            _body.Children.Add(letter.At(x, 15));
            var number = Ui.Digits(day.Day.ToString(), 12, today ? Brushes.Black : Ui.White, FontWeights.SemiBold);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            _body.Children.Add(new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = today ? Ui.White : Brushes.Transparent, Child = number }.At(x, 33));
        }
        return 92;
    }

    private double BuildMedia(MediaInfo media)
    {
        _bodyHasMedia = true;
        var title = Ui.Text(media.Title, 15.5, weight: FontWeights.SemiBold);
        var artist = Ui.Text(media.Artist, 13.5, Ui.Secondary);
        title.Width = artist.Width = W - Pad * 2 - 58 - 14 - 40;
        artist.Margin = new Thickness(0, 1, 0, 0);
        var names = new StackPanel { Height = 58, Children = { new Border { Height = media.Artist.Length > 0 ? 10 : 19 }, title, artist } };
        _body.Children.Add(names.At(Pad + 58 + 14, 4));

        // Tapping the cover opens the player, as on iOS.
        var open = new Border { Width = 58, Height = 58, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        AutomationProperties.SetName(open, "Open player");
        open.MouseLeftButtonUp += (_, e) => { e.Handled = true; Model.Media.OpenApp(); };
        _body.Children.Add(open.At(Pad, 4));

        double y = 72;
        if (media.Duration > TimeSpan.Zero)
        {
            // Room for "-1:02:03" on long videos.
            double side = media.Duration >= TimeSpan.FromHours(1) ? 60 : 46;
            var bar = new Scrubber { Width = W - 2 * Pad - 2 * side, CanSeek = media.CanSeek };
            var elapsed = Ui.Digits("", 11.5, Ui.Secondary, FontWeights.Medium);
            var left = Ui.Digits("", 11.5, Ui.Secondary, FontWeights.Medium);
            elapsed.Width = left.Width = side;
            left.TextAlignment = TextAlignment.Right;
            _body.Children.Add(elapsed.At(Pad, y + 1));
            _body.Children.Add(left.AtRight(Pad, y + 1));
            _body.Children.Add(bar.At(Pad + side, y));
            void Times(double at)
            {
                var d = Model.Media.Current?.Duration ?? media.Duration;
                elapsed.Text = TimeText.Format(d * at);
                left.Text = "-" + TimeText.Format(d * (1 - at));
            }
            bar.Dragging += Times;
            bar.Seeked += v => Model.Media.Seek((Model.Media.Current?.Duration ?? media.Duration) * v);
            _refreshBody = () =>
            {
                if (bar.IsDragging || Model.Media.Current is not { } m || m.Duration <= TimeSpan.Zero) return;
                bar.Value = m.PositionAt(Clock.Now) / m.Duration;
                Times(bar.Value);
            };
            y += 24;
        }

        var previous = Ui.Button(Icons.Previous, 44, 25, "Previous track", Model.Media.Previous);
        var play = Ui.Button(media.IsPlaying ? Icons.Pause : Icons.Play, 48, 31, media.IsPlaying ? "Pause" : "Play", Model.Media.TogglePlay);
        var next = Ui.Button(Icons.Next, 44, 25, "Next track", Model.Media.Next);
        previous.IsEnabled = media.CanPrevious;
        next.IsEnabled = media.CanNext;
        _body.Children.Add(previous.At(W / 2 - 24 - 24 - 44, y + 2));
        _body.Children.Add(play.At(W / 2 - 24, y));
        _body.Children.Add(next.At(W / 2 + 24 + 24, y + 2));
        return y + 48 + 14;
    }

    // ---- Timer and stopwatch

    private bool _showStopwatch;

    private double BuildClocks()
    {
        bool sw = _showStopwatch;
        var orange = Ui.Of(Ui.Orange);
        TextBlock Mode(string name, bool active, bool toStopwatch)
        {
            var t = Ui.Text(name, 13, active ? orange : Ui.Secondary, FontWeights.SemiBold);
            t.Cursor = Cursors.Hand;
            t.Padding = new Thickness(0, 2, 14, 2);
            t.Background = Brushes.Transparent;
            t.MouseLeftButtonUp += (_, e) => { e.Handled = true; _showStopwatch = toStopwatch; Show(Tab.Timer); };
            return t;
        }
        _body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { Mode("Timer", !sw, false), Mode("Stopwatch", sw, true) } }.At(Pad, 0));

        var time = Ui.Digits("", 46, orange, FontWeights.SemiBold);
        _body.Children.Add(time.At(Pad - 1, 17));

        var state = sw ? Model.Stopwatch.State : Model.Timer.State;
        bool running = state == ClockState.Running, stopped = state == ClockState.Stopped;
        var main = Ui.Button(running ? Icons.Pause : Icons.Play, 50, 24, running ? "Pause" : "Start", sw ? Model.ToggleStopwatch : Model.ToggleTimer, orange, Ui.Of(Ui.Orange, 0.24));
        _body.Children.Add(main.AtRight(Pad, 22));
        if (!stopped)
        {
            var cancel = Ui.Button(sw ? Icons.Repeat : Icons.Close, 50, 20, sw ? "Reset" : "Cancel", sw ? Model.ResetStopwatch : Model.CancelTimer, background: Ui.Fill);
            _body.Children.Add(cancel.At(W - Pad - 50 - 12 - 50, 22));
        }

        _refreshBody = () => time.Text = sw
            ? TimeText.Format(Model.Stopwatch.Elapsed(Clock.Now))
            : TimeText.Format(Model.Timer.Remaining(Clock.Now), roundUp: true);

        if (sw) return 96;

        if (!stopped)
        {
            var bar = new LevelBar { Width = W - 2 * Pad, Height = 5, Fill = orange };
            _body.Children.Add(bar.At(Pad, 90));
            bar.Set(Model.Timer.Progress(Clock.Now), false);
            var text = _refreshBody;
            _refreshBody = () => { text(); bar.Set(Model.Timer.Progress(Clock.Now), true); };
            return 118;
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        void Chip(string label, string name, Action click, double width)
        {
            var b = new Button
            {
                Style = (Style)Application.Current.FindResource("IslandButton"), Width = width, Height = 30, Tag = 15d, Background = Ui.Fill,
                Content = Ui.Text(label, 13, weight: FontWeights.SemiBold), Margin = new Thickness(0, 0, 8, 0),
            };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => click();
            row.Children.Add(b);
        }
        void Step(int minutes)
        {
            var d = TimeSpan.FromMinutes(Math.Floor(Model.Timer.Duration.TotalMinutes) + minutes);
            Model.Timer.SetDuration(d < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : d);
            Refresh();
        }
        Chip("−", "One minute less", () => Step(-1), 38);
        Chip("+", "One minute more", () => Step(1), 38);
        foreach (int m in new[] { 1, 5, 10, 25 })
            Chip($"{m} min", $"Start a {m} minute timer", () => Model.StartTimer(TimeSpan.FromMinutes(m)), m >= 10 ? 62 : 56);
        _body.Children.Add(row.At(Pad, 84));
        return 84 + 30 + 20;
    }

    // ---- Shelf

    public void SetDropHint(bool on)
    {
        if (_dropHint == on) return;
        _dropHint = on;
        if (Tab == Tab.Shelf) Show(Tab.Shelf);
    }

    private double BuildShelf()
    {
        const double H = 104;
        var accent = Ui.Of(Model.Accent);
        if (Model.Shelf.Items.Count == 0 || _dropHint)
        {
            var box = new System.Windows.Shapes.Rectangle
            {
                Width = W - 2 * Pad, Height = H, RadiusX = 20, RadiusY = 20, StrokeThickness = 1.5, StrokeDashArray = [4, 4],
                Stroke = _dropHint ? accent : Ui.Track, Fill = _dropHint ? Ui.Of(Model.Accent, 0.12) : Brushes.Transparent,
            };
            _body.Children.Add(box.At(Pad, 0));
            var hint = new StackPanel
            {
                Width = W - 2 * Pad, IsHitTestVisible = false,
                Children = { new Icon { Data = Icons.Tray, Size = 26, Fill = _dropHint ? accent : Ui.Secondary }, Ui.Text(_dropHint ? "Drop to keep here" : "Drag files here to keep them handy", 13, _dropHint ? Ui.White : Ui.Secondary) },
            };
            ((TextBlock)hint.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
            ((TextBlock)hint.Children[1]).Margin = new Thickness(0, 6, 0, 0);
            _body.Children.Add(hint.At(Pad, 27));
            return H + 20;
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var path in Model.Shelf.Items) row.Children.Add(ShelfItem(path));
        var scroll = new ScrollViewer
        {
            Width = W - 2 * 12, Height = H, Content = row, Focusable = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        scroll.PreviewMouseWheel += (_, e) => { scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta); e.Handled = true; };
        _body.Children.Add(scroll.At(12, -4));

        var clear = Ui.Text($"{Model.Shelf.Items.Count} item{(Model.Shelf.Items.Count == 1 ? "" : "s")}  ·  Clear", 12, Ui.Secondary);
        clear.Cursor = Cursors.Hand;
        clear.Background = Brushes.Transparent;
        clear.Padding = new Thickness(4, 2, 4, 2);
        clear.MouseLeftButtonUp += (_, e) => { e.Handled = true; Model.Shelf.Clear(); };
        _body.Children.Add(clear.At(Pad - 4, H - 2));
        return H + 32;
    }

    private Border ShelfItem(string path)
    {
        var name = Ui.Text(Path.GetFileName(path.TrimEnd('\\')), 11.5);
        name.Width = 76;
        name.TextAlignment = TextAlignment.Center;
        name.Margin = new Thickness(0, 6, 0, 0);
        var image = new Image { Source = Images.ForFile(path), Width = 46, Height = 46, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var remove = Ui.Button(Icons.Close, 20, 10, "Remove from shelf", () => Model.Shelf.Remove(path), background: Ui.Frozen(Color.FromRgb(0x48, 0x48, 0x4C)));
        remove.HorizontalAlignment = HorizontalAlignment.Right;
        remove.VerticalAlignment = VerticalAlignment.Top;
        remove.Margin = new Thickness(0, -4, -4, 0);
        remove.Visibility = Visibility.Hidden;
        var item = new Border
        {
            Width = 88, Height = 90, Margin = new Thickness(3, 6, 3, 0), CornerRadius = new CornerRadius(16), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            Child = new Grid { Margin = new Thickness(6, 8, 6, 0), Children = { new StackPanel { Children = { image, name } }, remove } },
        };
        item.MouseEnter += (_, _) => { item.Background = Ui.Fill; remove.Visibility = Visibility.Visible; };
        item.MouseLeave += (_, _) => { item.Background = Brushes.Transparent; remove.Visibility = Visibility.Hidden; };

        Point? down = null;
        item.MouseLeftButtonDown += (_, e) => { down = e.GetPosition(item); e.Handled = true; };
        item.MouseMove += (_, e) =>
        {
            if (down is not { } start || e.LeftButton != MouseButtonState.Pressed) { down = null; return; }
            var moved = e.GetPosition(item) - start;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            down = null;
            DraggingOut?.Invoke(true);
            try { DragDrop.DoDragDrop(item, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
            catch (Exception x) { Log.Error("drag out", x); }
            finally { DraggingOut?.Invoke(false); }
            Dispatcher.BeginInvoke(Model.Shelf.Prune);
        };
        item.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (down is null) return;
            down = null;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception x) { Log.Error("open file", x); }
        };
        return item;
    }
}
