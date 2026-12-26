using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Islet.Controls;
using Islet.Services;

namespace Islet;

/// <summary>Every option, applied live so the real island is the preview.</summary>
internal sealed class SettingsWindow : Window
{
    private readonly Model _model;
    private readonly Action _changed;
    private readonly Func<bool> _hotkeyOk;
    private readonly ScrollViewer _page = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    private readonly Func<StackPanel>[] _pages;
    private int _current;
    private StackPanel _panel = new();
    private StackPanel _card = new();

    private Settings S => _model.Settings;
    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    public SettingsWindow(Model model, Action changed, Func<bool> hotkeyOk)
    {
        (_model, _changed, _hotkeyOk) = (model, changed, hotkeyOk);
        Title = "Islet Settings";
        (Width, Height, MinWidth, MinHeight) = (780, 620, 640, 420);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Res("Page");
        Foreground = Res("Ink");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Inter");
        FontSize = 13.5;
        UseLayoutRounding = true;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/islet.ico"));

        var nav = new StackPanel { Margin = new Thickness(10, 14, 10, 10) };
        (string Name, Geometry Icon, Func<StackPanel> Build)[] sections =
        [
            ("Appearance", Icons.Palette, Appearance), ("Behaviour", Icons.Cursor, Behaviour),
            ("Activities", Icons.Pulse, Activities), ("About", Icons.Info, About),
        ];
        _pages = [.. sections.Select(s => s.Build)];
        for (int i = 0; i < sections.Length; i++)
        {
            int index = i;
            var item = new RadioButton
            {
                Style = (Style)FindResource("Nav"), GroupName = "nav", IsChecked = i == 0,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Icon { Data = sections[i].Icon, Size = 17, Margin = new Thickness(0, 0, 10, 0) }, new TextBlock { Text = sections[i].Name } } },
            };
            AutomationProperties.SetName(item, sections[i].Name);
            item.Checked += (_, _) => Go(index);
            nav.Children.Add(item);
        }
        var side = new Border { Width = 178, Background = Res("Side"), Child = nav };
        DockPanel.SetDock(side, Dock.Left);
        Content = new DockPanel { Children = { side, _page } };
        Go(0);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        int dark = 1;
        Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, in dark, sizeof(int));
    }

    private void Go(int index)
    {
        _current = index;
        _page.Content = _pages[index]();
        _page.ScrollToTop();
    }

    public void Reload()
    {
        double at = _page.VerticalOffset;
        _page.Content = _pages[_current]();
        _page.ScrollToVerticalOffset(at);
    }

    // ---- Pages

    private StackPanel Appearance()
    {
        Begin("Appearance");
        Card("Shape");
        Choice("Style", "A floating pill, or a notch attached to the top edge", S.Style, v => { S.Style = v; Dispatcher.BeginInvoke(Reload); }, ("Island", IslandStyle.Island), ("Notch", IslandStyle.Notch));
        Range("Width", S.IdleWidth, 80, 260, 2, v => S.IdleWidth = v, v => $"{v:0}");
        Range("Height", S.Height, 28, 48, 1, v => S.Height = v, v => $"{v:0}");
        Range("Overall size", S.Scale * 100, 75, 175, 5, v => S.Scale = v / 100, v => $"{v:0}%");
        if (S.Style == IslandStyle.Island)
        {
            Range("Corner radius when open", S.ExpandedRadius, 16, 48, 1, v => S.ExpandedRadius = v, v => $"{v:0}");
            if (S.VerticalPosition is null) Range("Distance from top", S.TopOffset, 0, 60, 1, v => S.TopOffset = v, v => $"{v:0}");
        }
        Range("Position across the screen", S.HorizontalPosition, 0, 100, 1, v => S.HorizontalPosition = v, v => Math.Abs(v - 50) < 0.5 ? "Centre" : $"{v:0}%");

        if (S.VerticalPosition is { } y) Range("Position down the screen", y, 0, 100, 1, v => S.VerticalPosition = v, v => $"{v:0}%");
        Toggle("Drag to move", "Hold the island and drag it anywhere. Drop it near the top edge to dock it", S.DragToMove, v => S.DragToMove = v);
        if (S.VerticalPosition is not null || S.HorizontalPosition != 50)
            Row("Back to the top", null, Push("Reset position", () => { S.VerticalPosition = null; S.HorizontalPosition = 50; _changed(); Reload(); }));

        Card("Colour");
        ColorRow("Background", S.Background, v => S.Background = v, "#000000", "#1C1C1E", "#0B1D33", "#1E1033", "#0E2A1F", "#33120E");
        Range("Opacity", S.Opacity * 100, 50, 100, 1, v => S.Opacity = v / 100, v => $"{v:0}%");
        Toggle("Hairline border", "Keeps the edge visible on dark wallpapers", S.Border, v => S.Border = v);
        Toggle("Shadow when open", null, S.Shadow, v => S.Shadow = v);
        Choice("Accent colour", "Used for the sound bars", S.Accent, v => { S.Accent = v; Dispatcher.BeginInvoke(Reload); }, ("From artwork", AccentMode.Artwork), ("My colour", AccentMode.Custom));
        if (S.Accent == AccentMode.Custom) ColorRow("My colour", S.AccentColor, v => S.AccentColor = v, "#0A84FF", "#30D158", "#FF9F0A", "#FF375F", "#BF5AF2", "#FFFFFF");

        Card("Text");
        var fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Order().ToList();
        List("Font", ["System default", .. fonts], S.Font.Length > 0 ? S.Font : "System default", v => S.Font = v == "System default" ? "" : v);
        Toggle("24-hour clock", null, S.Use24Hour, v => S.Use24Hour = v);

        Card("Motion");
        Choice("Feel", null, S.Motion, v => S.Motion = v, ("Smooth", MotionFeel.Smooth), ("Snappy", MotionFeel.Snappy), ("Bouncy", MotionFeel.Bouncy), ("Reduced", MotionFeel.Reduced));
        return _panel;
    }

    private StackPanel Behaviour()
    {
        Begin("Behaviour");
        Card("Opening");
        Choice("Open the island on", null, S.ExpandOn, v => { S.ExpandOn = v; Dispatcher.BeginInvoke(Reload); }, ("Hover", ExpandTrigger.Hover), ("Click", ExpandTrigger.Click));
        if (S.ExpandOn == ExpandTrigger.Hover) Range("Hover delay", S.HoverDelayMs, 0, 1000, 20, v => S.HoverDelayMs = (int)v, v => $"{v:0} ms");
        Range("Close after leaving", S.CollapseDelayMs, 100, 2000, 50, v => S.CollapseDelayMs = (int)v, v => $"{v:0} ms");
        Toggle("Scroll to change volume", "While the pointer is on the island", S.ScrollChangesVolume, v => S.ScrollChangesVolume = v);

        Card("When nothing is happening");
        Choice("The island", "Hidden: touch the top edge of the screen to bring it back", S.WhenIdle, v => S.WhenIdle = v, ("Stays visible", IdleBehaviour.Show), ("Hides", IdleBehaviour.Hide));
        Choice("Shows", null, S.IdleShows, v => { S.IdleShows = v; Dispatcher.BeginInvoke(Reload); }, ("Nothing", IdleContent.Nothing), ("Clock", IdleContent.Clock));
        if (S.IdleShows == IdleContent.Clock)
            Choice("Behind the clock", "Colours follow the time of day", S.Backdrop, v => S.Backdrop = v, ("Aurora", IdleBackdrop.Aurora), ("Stars", IdleBackdrop.Stars), ("Waves", IdleBackdrop.Waves), ("Plain", IdleBackdrop.None));

        Card("Screen");
        var displays = Native.Displays();
        string Label(Display d, int i) => $"Display {i + 1} ({d.Bounds.R - d.Bounds.L} × {d.Bounds.B - d.Bounds.T}){(d.IsPrimary ? ", main" : "")}";
        var labels = displays.Select(Label).ToList();
        int chosen = displays.ToList().FindIndex(d => d.Name == S.Display);
        List("Show on", ["Main display", .. labels], chosen < 0 ? "Main display" : labels[chosen], v => S.Display = labels.IndexOf(v) is >= 0 and var i ? displays[i].Name : "");
        Toggle("Hide in full-screen apps", "Games, videos and presentations", S.HideInFullscreen, v => S.HideInFullscreen = v);

        Card("System");
        Toggle("Start with Windows", null, Autostart.Enabled, v => Autostart.Enabled = v);
        Toggle("Keyboard shortcut", "Opens and closes the island from anywhere", S.HotkeyEnabled, v => { S.HotkeyEnabled = v; Dispatcher.BeginInvoke(Reload); });
        if (S.HotkeyEnabled) HotkeyRow();
        return _panel;
    }

    private StackPanel Activities()
    {
        Begin("Activities");
        Card("Music and sound");
        Toggle("Now playing", "Any player Windows knows about, browsers included", S.Media, v => S.Media = v);
        Choice("Song name on the pill", null, S.SongTitle, v => S.SongTitle = v, ("Always", SongTitle.Always), ("When it starts", SongTitle.Briefly), ("Never", SongTitle.Never));
        Toggle("Volume", null, S.Volume, v => S.Volume = v);
        Toggle("Headphones and speakers", "When the sound output changes", S.Devices, v => S.Devices = v);

        Card("Power and screen");
        Toggle("Charging", null, S.Charging, v => S.Charging = v);
        Toggle("Low battery", null, S.LowBattery, v => { S.LowBattery = v; Dispatcher.BeginInvoke(Reload); });
        if (S.LowBattery) Range("Warn at", S.LowBatteryPercent, 5, 50, 5, v => S.LowBatteryPercent = (int)v, v => $"{v:0}%");
        Toggle("Brightness", null, S.Brightness, v => S.Brightness = v);

        Card("Notifications");
        Toggle("Show notifications", "Needs Settings › Privacy & security › Notifications to be on", S.Notifications, v => S.Notifications = v);
        TextRow("Ignore these apps", "Separate names with commas", S.MutedApps, v => S.MutedApps = v);

        Card("Other");
        Toggle("Caps Lock and Num Lock", null, S.LockKeys, v => S.LockKeys = v);
        Toggle("Microphone and camera dots", "Orange for the microphone, green for the camera", S.PrivacyDots, v => S.PrivacyDots = v);
        Toggle("Sound when a timer ends", null, S.TimerSound, v => S.TimerSound = v);
        Range("Keep alerts up for", S.AlertSeconds, 1.5, 10, 0.5, v => S.AlertSeconds = v, v => $"{v:0.0} s");
        return _panel;
    }

    private StackPanel About()
    {
        Begin("About");
        Card(null);
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        Row("Islet", $"Version {version?.ToString(3)}. Open source, MIT licence. No accounts, no telemetry, no network access.", null);
        Row("Settings file", "Plain JSON you can back up or edit", Push("Open folder", () => Open(_model.Store.Folder)));
        Row("Log", "Errors only, kept on this PC", Push("Open folder", () => Open(Log.Folder)));
        Row("Start over", "Puts every option back to its default", Push("Reset", () =>
        {
            if (MessageBox.Show(this, "Put every option back to its default?", "Reset Islet", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            _model.Settings = new Settings();
            _changed();
        }));
        return _panel;
    }

    private static void Open(string folder)
    {
        System.IO.Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
    }

    // ---- Building blocks

    private void Begin(string title)
    {
        _panel = new StackPanel { Margin = new Thickness(26, 20, 26, 26), MaxWidth = 620 };
        _panel.Children.Add(new TextBlock { Text = title, FontSize = 23, FontWeight = FontWeights.SemiBold });
    }

    private void Card(string? title)
    {
        if (title is not null) _panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(2, 20, 0, 7) });
        _card = new StackPanel();
        _panel.Children.Add(new Border { Background = Res("Card"), CornerRadius = new CornerRadius(11), Padding = new Thickness(15, 2, 15, 2), Child = _card, Margin = new Thickness(0, title is null ? 18 : 0, 0, 0) });
    }

    private void Row(string label, string? hint, FrameworkElement? control)
    {
        if (_card.Children.Count > 0) _card.Children.Add(new Border { Height = 1, Background = Res("Line") });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap } } };
        if (hint is not null) text.Children.Add(new TextBlock { Text = hint, FontSize = 12, Foreground = Res("Quiet"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
        var row = new DockPanel { MinHeight = 44, Margin = new Thickness(0, 5, 0, 5) };
        if (control is not null)
        {
            AutomationProperties.SetName(control, label);
            control.VerticalAlignment = VerticalAlignment.Center;
            control.Margin = new Thickness(16, 0, 0, 0);
            DockPanel.SetDock(control, Dock.Right);
            row.Children.Add(control);
        }
        row.Children.Add(text);
        _card.Children.Add(row);
    }

    private Button Push(string text, Action click)
    {
        var b = new Button { Content = text, Style = (Style)FindResource("PushButton") };
        b.Click += (_, _) => click();
        return b;
    }

    private void Toggle(string label, string? hint, bool value, Action<bool> set)
    {
        var box = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = value };
        box.Click += (_, _) => { set(box.IsChecked == true); _changed(); };
        Row(label, hint, box);
    }

    private void Range(string label, double value, double min, double max, double step, Action<double> set, Func<double, string> show)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, SmallChange = step, LargeChange = step * 5, TickFrequency = step, IsSnapToTickEnabled = true, Width = 190 };
        var text = new TextBlock { Width = 58, TextAlignment = TextAlignment.Right, Foreground = Res("Quiet"), VerticalAlignment = VerticalAlignment.Center, Text = show(value) };
        slider.ValueChanged += (_, _) => { text.Text = show(slider.Value); set(slider.Value); _changed(); };
        AutomationProperties.SetName(slider, label);
        Row(label, null, new StackPanel { Orientation = Orientation.Horizontal, Children = { slider, text } });
    }

    private void Choice<T>(string label, string? hint, T value, Action<T> set, params (string Name, T Value)[] options) where T : struct, Enum
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var o in options)
        {
            var b = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = label, Content = o.Name, IsChecked = EqualityComparer<T>.Default.Equals(o.Value, value) };
            b.Checked += (_, _) => { set(o.Value); _changed(); };
            row.Children.Add(b);
        }
        Row(label, hint, new Border { Background = Res("Page"), CornerRadius = new CornerRadius(8), Child = row });
    }

    private void List(string label, IReadOnlyList<string> options, string value, Action<string> set)
    {
        var box = new ComboBox { Width = 230, ItemsSource = options, SelectedItem = value };
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is string s) { set(s); _changed(); } };
        Row(label, null, box);
    }

    private void TextRow(string label, string hint, string value, Action<string> set)
    {
        var box = new TextBox { Width = 230, Text = value };
        box.TextChanged += (_, _) => { set(box.Text); _changed(); };
        Row(label, hint, box);
    }

    private void ColorRow(string label, string value, Action<string> set, params string[] swatches)
    {
        var hex = new TextBox { Width = 84, Text = value, MaxLength = 7, VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var rings = new List<(string Color, Border Ring)>();
        void Mark(string to) { foreach (var (c, r) in rings) r.BorderBrush = string.Equals(c, to, StringComparison.OrdinalIgnoreCase) ? Res("Tint") : Brushes.Transparent; }
        foreach (var s in swatches)
        {
            Rgb.TryParse(s, out var c);
            var b = new Button { Style = (Style)FindResource("PushButton"), Padding = new Thickness(0), Background = Brushes.Transparent, Focusable = true };
            var ring = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), BorderThickness = new Thickness(2), Padding = new Thickness(2), Child = new Border { CornerRadius = new CornerRadius(9), Background = Ui.Of(c), BorderBrush = Res("Control"), BorderThickness = new Thickness(1) } };
            b.Content = ring;
            AutomationProperties.SetName(b, $"{label} {s}");
            b.Click += (_, _) => hex.Text = s;
            rings.Add((s, ring));
            row.Children.Add(b);
        }
        Mark(value);
        hex.Margin = new Thickness(8, 0, 0, 0);
        hex.TextChanged += (_, _) =>
        {
            bool ok = hex.Text.Trim().TrimStart('#').Length == 6 && Rgb.TryParse(hex.Text, out _);
            hex.Foreground = ok ? Res("Ink") : Ui.Of(Ui.Red);
            if (!ok) return;
            Rgb.TryParse(hex.Text, out var c);
            Mark(c.ToString());
            set(c.ToString());
            _changed();
        };
        AutomationProperties.SetName(hex, label + " hex value");
        row.Children.Add(hex);
        Row(label, null, row);
    }

    private void HotkeyRow()
    {
        var box = new TextBox { Width = 150, Text = S.Hotkey, IsReadOnly = true, TextAlignment = TextAlignment.Center, IsReadOnlyCaretVisible = false };
        var note = new TextBlock { Text = "Click, then press the keys", FontSize = 12, Foreground = Res("Quiet"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        void Check()
        {
            bool ok = _hotkeyOk();
            note.Text = ok ? "Click, then press the keys" : "Another app is using this one";
            note.Foreground = ok ? Res("Quiet") : Ui.Of(Ui.Orange);
        }
        box.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab) return;
            e.Handled = true;
            if (Hotkey.Describe(key, Keyboard.Modifiers) is not { } text) return;
            box.Text = S.Hotkey = text;
            _changed();
            Check();
        };
        Check();
        Row("Shortcut", null, new StackPanel { Orientation = Orientation.Horizontal, Children = { note, box } });
    }
}
