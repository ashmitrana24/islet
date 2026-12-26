using System.IO;
using System.IO.Pipes;
using System.Media;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using Islet.Services;
using Islet.Views;

namespace Islet;

/// <summary>Wires the services to the island. Any single service may fail without taking the others down.</summary>
internal sealed class App : Application
{
    private readonly bool _demo;
    private readonly string[] _args;
    private readonly DispatcherTimer _save;
    private readonly CancellationTokenSource _stop = new();
    private Model _model = null!;
    private IslandWindow _island = null!;
    private SystemWatch _watch = null!;
    private Power _power = null!;
    private Audio _audio = null!;
    private Notifications? _notifications;
    private Hotkey _hotkey = null!;
    private bool _hotkeyOk = true;
    private System.Windows.Forms.NotifyIcon? _tray;
    private SettingsWindow? _settings;
    private ContextMenu? _menu;
    private SoundPlayer? _alarm;
    private bool _hidden, _lowWarned, _wantNotifications;

    private App(string[] args)
    {
        _args = args;
        _demo = args.Contains("--demo");
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Theme.xaml") });
        _save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _save.Tick += (_, _) => Save();
        DispatcherUnhandledException += (_, e) => { Log.Error("ui", e.Exception); e.Handled = true; };
    }

    [STAThread]
    private static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) Log.Error("fatal", x); };
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("task", e.Exception); e.SetObserved(); };

        var name = args.Contains("--demo") ? "Islet.Demo" : "Islet";
        using var single = new Mutex(true, $@"Local\{name}", out bool first);
        if (!first)
        {
            // Already running: pass the request along. Opening the app twice means "show me something".
            Send(name, args.Where(a => a != "--demo").DefaultIfEmpty("--settings").ToArray());
            return 0;
        }
        return new App(args).Run();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var folder = _demo ? Path.Combine(Path.GetTempPath(), "Islet-demo") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Islet");
        var store = new SettingsStore(folder);
        var settings = store.Load();

        _audio = new Audio();
        _power = new Power();
        IMediaSource media = _demo ? new DemoMedia() : new WindowsMedia();
        _model = new Model(settings, store, media, _audio, _power);

        _island = new IslandWindow(_model);
        _island.SettingsRequested += OpenSettings;
        _island.MenuRequested += _ => OpenMenu();
        _island.PowerMessage += _power.OnMessage;
        _island.HotkeyPressed += _island.ToggleExpanded;
        _island.Moved += () => { _save.Stop(); _save.Start(); _settings?.Reload(); };
        _island.Show();

        _hotkey = new Hotkey(_island.Handle);
        _watch = new SystemWatch(_island.Handle);
        _model.State.Changed += OnPresentation;
        _model.SettingsChanged += ApplySettings;

        Try("audio", StartAudio);
        Try("power", StartPower);
        Try("watch", StartWatch);
        Try("tray", StartTray);
        ApplySettings();
        _ = ListenAsync(_demo ? "Islet.Demo" : "Islet", _stop.Token);

        try { await media.StartAsync(); }
        catch (Exception x) { Log.Error("media start", x); }

        if (!store.Existed && !_demo) { Save(); _model.Post(new Alert(AlertKind.Notification, "Islet is ready", "Hover to open, right-click for options"), TimeSpan.FromSeconds(6)); }
        Handle(_args.Where(a => a != "--demo").ToArray());
    }

    private static void Try(string what, Action start)
    {
        try { start(); }
        catch (Exception e) { Log.Error(what, e); }
    }

    // ---- Services

    private void StartAudio()
    {
        _audio.VolumeChanged += () => { if (S.Volume) _model.Post(new Alert(AlertKind.Volume, "Volume", Level: _audio.Level, On: _audio.Muted), Short); };
        _audio.DeviceChanged += (name, worn) => { if (S.Devices) _model.Post(new Alert(AlertKind.Device, name, "Connected", On: worn)); };
        _audio.Start();
    }

    private void StartPower()
    {
        _power.PlugChanged += plugged =>
        {
            if (plugged) _lowWarned = false;
            if (S.Charging) _model.Post(new Alert(plugged ? AlertKind.Charging : AlertKind.Unplugged, plugged ? "Charging" : "On battery", Level: _power.Percent / 100d));
        };
        _power.PercentChanged += () =>
        {
            if (_power.Percent > S.LowBatteryPercent + 3) _lowWarned = false;
            if (!S.LowBattery || _lowWarned || _power.PluggedIn || _power.Percent > S.LowBatteryPercent) return;
            _lowWarned = true;
            _model.Post(new Alert(AlertKind.LowBattery, "Low battery", Level: _power.Percent / 100d), TimeSpan.FromSeconds(Math.Max(5, S.AlertSeconds)));
        };
        _power.BrightnessChanged += v => { if (S.Brightness) _model.Post(new Alert(AlertKind.Brightness, "Brightness", Level: v), Short); };
        _power.Start(_island.Handle);
    }

    private void StartWatch()
    {
        _watch.LockKeyChanged += (caps, on) => { if (S.LockKeys) _model.Post(new Alert(caps ? AlertKind.CapsLock : AlertKind.NumLock, caps ? "Caps Lock" : "Num Lock", On: on), Short); };
        _watch.FullscreenChanged += UpdateSuppressed;
        _watch.PrivacyChanged += () => _island.SetPrivacy(_watch.MicInUse, _watch.CameraInUse);
        int ticks = 0;
        _watch.Ticked += () => { CloseStrayMenu(); _island.WatchEdge(); if (++ticks % 10 == 0) { _island.KeepOnTop(); Tidy(); } };
        _watch.Start();
    }

    private long _tidied = GC.GetTotalMemory(false);

    /// <summary>
    /// Left alone, .NET lets tens of megabytes of finished animation frames pile up before clearing them,
    /// which is too much for something this small that runs all day. A quick sweep every few megabytes
    /// takes about a millisecond and keeps the footprint flat.
    /// </summary>
    private void Tidy()
    {
        if (GC.GetTotalMemory(false) - _tidied < 3_000_000) return;
        GC.Collect(1, GCCollectionMode.Forced);
        _tidied = GC.GetTotalMemory(false);
    }

    private async void ApplyNotifications()
    {
        if (_demo || S.Notifications == _wantNotifications) return;
        _wantNotifications = S.Notifications;
        try
        {
            if (!S.Notifications) { _notifications?.Stop(); return; }
            if (_notifications is null)
            {
                _notifications = new Notifications();
                _notifications.Arrived += t => { if (S.Notifications && !S.IsMuted(t.App)) _model.Post(new Alert(AlertKind.Notification, t.Title, t.Body, Payload: t), TimeSpan.FromSeconds(S.AlertSeconds + 2)); };
            }
            await _notifications.StartAsync();
            if (_notifications.Denied) Log.Info("Windows denied access to notifications");
        }
        catch (Exception e) { Log.Error("notifications start", e); }
    }

    private Settings S => _model.Settings;
    private TimeSpan Short => TimeSpan.FromSeconds(Math.Min(S.AlertSeconds, 1.8));

    private void UpdateSuppressed() => _island.SetSuppressed(_hidden || (S.HideInFullscreen && _watch.Fullscreen));

    private void ApplySettings()
    {
        _hotkeyOk = _hotkey.Set(S.HotkeyEnabled ? S.Hotkey : null);
        _model.SyncMedia();
        UpdateSuppressed();
        _island.SetPrivacy(_watch.MicInUse, _watch.CameraInUse);
        ApplyNotifications();
    }

    private void OnPresentation(Presentation p)
    {
        bool ringing = p.Alert?.Kind == AlertKind.TimerDone;
        if (ringing && _alarm is null && S.TimerSound)
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm05.wav");
            try
            {
                if (!File.Exists(file)) { SystemSounds.Exclamation.Play(); return; }
                var alarm = _alarm = new SoundPlayer(file);
                alarm.PlayLooping();
                // Don't ring forever at an empty chair.
                var limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
                limit.Tick += (_, _) => { limit.Stop(); alarm.Stop(); };
                limit.Start();
            }
            catch (Exception e) { Log.Error("alarm", e); }
        }
        else if (!ringing && _alarm is not null)
        {
            _alarm.Stop();
            _alarm.Dispose();
            _alarm = null;
        }
    }

    // ---- Settings, tray, menu

    private void SettingsEdited()
    {
        _model.ApplySettings();
        _save.Stop();
        _save.Start();
    }

    private void Save()
    {
        _save.Stop();
        try { _model.Store.Save(_model.Settings); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("save settings", e); }
    }

    private void OpenSettings()
    {
        _island.Collapse();
        if (_settings is null)
        {
            _settings = new SettingsWindow(_model, SettingsEdited, () => _hotkeyOk);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
        _settings.Activate();
    }

    private void StartTray()
    {
        using var stream = GetResourceStream(new Uri("pack://application:,,,/Assets/islet.ico")).Stream;
        _tray = new System.Windows.Forms.NotifyIcon { Text = "Islet", Icon = new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize), Visible = true };
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Right) OpenMenu();
            else if (e.Button == System.Windows.Forms.MouseButtons.Left) OpenSettings();
        };
    }

    private void OpenMenu()
    {
        if (_menu is not null) _menu.IsOpen = false;
        var menu = _menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        void Item(string text, Action click)
        {
            var i = new MenuItem { Header = text };
            i.Click += (_, _) => click();
            menu.Items.Add(i);
        }
        Item("Settings…", OpenSettings);
        Item("Start a 5 minute timer", () => _model.StartTimer(TimeSpan.FromMinutes(5)));
        if (S.VerticalPosition is not null || S.HorizontalPosition != 50) Item("Move back to the top", _island.MoveHome);
        Item(_hidden ? "Show the island" : "Hide the island", () => { _hidden = !_hidden; UpdateSuppressed(); });
        menu.Items.Add(new Separator());
        Item("Quit Islet", Quit);
        menu.Opened += (_, _) => _island.MenuOpen = true;
        menu.Closed += (_, _) => _island.MenuOpen = false;
        menu.IsOpen = true;
        // A menu only closes on an outside click if its window is in the foreground.
        if (PresentationSource.FromVisual(menu) is HwndSource source) Native.SetForegroundWindow(source.Handle);
    }

    /// <summary>Windows doesn't always tell a menu that the user has moved on to another app.</summary>
    private void CloseStrayMenu()
    {
        if (_menu is not { IsOpen: true } menu) return;
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out var pid);
        if (pid != Environment.ProcessId) menu.IsOpen = false;
    }

    private void Quit() => Shutdown();

    protected override void OnExit(ExitEventArgs e)
    {
        _stop.Cancel();
        if (_save.IsEnabled) Save();
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        foreach (var d in new IDisposable?[] { _alarm, _notifications, _watch, _power, _hotkey, _model?.Media, _audio })
            Try("shutdown", () => d?.Dispose());
        base.OnExit(e);
    }

    // ---- Command line

    private static void Send(string pipe, string[] args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(2000);
            using var writer = new StreamWriter(client);
            writer.WriteLine(JsonSerializer.Serialize(args));
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { Log.Error("send", e); }
    }

    private async Task ListenAsync(string pipe, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(stop);
                using var reader = new StreamReader(server);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(2000);
                if (await reader.ReadLineAsync(limit.Token) is { Length: < 8192 } line && JsonSerializer.Deserialize<string[]>(line) is { } args) Handle(args);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                Log.Error("listen", e);
                await Task.Delay(1000, CancellationToken.None);
            }
        }
    }

    private void Handle(string[] args)
    {
        string Arg(int i) => i < args.Length ? args[i] : "";
        switch (Arg(0))
        {
            case "--settings": OpenSettings(); break;
            case "--toggle": _island.ToggleExpanded(); break;
            case "--timer": if (double.TryParse(Arg(1), System.Globalization.CultureInfo.InvariantCulture, out var minutes) && minutes is > 0 and <= 1440) _model.StartTimer(TimeSpan.FromMinutes(minutes)); break;
            case "--notify": if (Arg(1).Length > 0) _model.Post(new Alert(AlertKind.Notification, Arg(1), Arg(2)), TimeSpan.FromSeconds(S.AlertSeconds + 2)); break;
            case "--quit": Quit(); break;
            case "--scene" when _demo: Scene(Arg(1), Arg(2)); break;
        }
    }

    /// <summary>Drives the demo from the command line, for screenshots and for checking every state.</summary>
    private void Scene(string name, string value)
    {
        double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var v);
        var demo = (DemoMedia)_model.Media;
        switch (name)
        {
            case "play": demo.Load((int)v); break;
            case "stop": demo.Stop(); break;
            case "volume": _model.Post(new Alert(AlertKind.Volume, "Volume", Level: v), Short); break;
            case "mute": _model.Post(new Alert(AlertKind.Volume, "Volume", Level: 0.4, On: true), Short); break;
            case "brightness": _model.Post(new Alert(AlertKind.Brightness, "Brightness", Level: v), Short); break;
            case "charging": _model.Post(new Alert(AlertKind.Charging, "Charging", Level: v)); break;
            case "low": _model.Post(new Alert(AlertKind.LowBattery, "Low battery", Level: 0.14)); break;
            case "caps": _model.Post(new Alert(AlertKind.CapsLock, "Caps Lock", On: v > 0)); break;
            case "device": _model.Post(new Alert(AlertKind.Device, value.Length > 0 ? value : "Studio Headphones", "Connected", On: true)); break;
            case "privacy": _island.SetPrivacy(true, v > 0); break;
            case "tab": _island.ShowTab((Tab)(int)v); break;
            case "stopwatch": _model.ToggleStopwatch(); break;
            case "cancel": _model.CancelTimer(); _model.ResetStopwatch(); break;
            case "dismiss": _model.State.Dismiss(Clock.Now); break;
            case "shelf": _model.Shelf.Clear(); _model.Shelf.Add(value.Split('|')); break;
            case "set": // name=value on any setting
                var pair = value.Split('=', 2);
                if (pair.Length == 2 && typeof(Settings).GetProperty(pair[0]) is { CanWrite: true } p)
                {
                    p.SetValue(S, System.ComponentModel.TypeDescriptor.GetConverter(p.PropertyType).ConvertFromInvariantString(pair[1]));
                    SettingsEdited();
                }
                break;
        }
    }
}
