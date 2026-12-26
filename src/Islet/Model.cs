using System.IO;
using Islet.Services;

namespace Islet;

/// <summary>What the views read from and act on. Lives on the UI thread.</summary>
public sealed class Model(Settings settings, SettingsStore store, IMediaSource media, Audio audio, Power power)
{
    private TimeSpan? _pausedAt;

    public Settings Settings { get; set; } = settings;
    public SettingsStore Store { get; } = store;
    public IMediaSource Media { get; } = media;
    public Audio Audio { get; } = audio;
    public Power Power { get; } = power;
    public IslandState State { get; } = new();
    public Countdown Timer { get; } = new();
    public StopwatchClock Stopwatch { get; } = new();
    public Shelf Shelf { get; } = new(store.Folder);

    public event Action? SettingsChanged;
    public event Action? ClocksChanged;

    public Rgb Accent => Settings.Accent == AccentMode.Artwork && Media.Current is { } m
        ? m.Accent
        : Palette.Readable(Rgb.TryParse(Settings.AccentColor, out var c) ? c : Palette.Neutral);

    public TimeSpan AlertTime => TimeSpan.FromSeconds(Settings.AlertSeconds);

    public void Post(Alert alert, TimeSpan? duration = null) => State.Post(alert, duration ?? AlertTime, Clock.Now);

    public void ApplySettings()
    {
        Settings.Normalize();
        SettingsChanged?.Invoke();
    }

    public void StartTimer(TimeSpan duration) { Timer.Start(duration, Clock.Now); ClocksTouched(); }

    public void ToggleTimer()
    {
        if (Timer.State == ClockState.Running) Timer.Pause(Clock.Now);
        else if (Timer.State == ClockState.Paused) Timer.Resume(Clock.Now);
        else Timer.Start(Timer.Duration, Clock.Now);
        ClocksTouched();
    }

    public void CancelTimer() { Timer.Cancel(); ClocksTouched(); }

    public void ToggleStopwatch()
    {
        if (Stopwatch.State == ClockState.Running) Stopwatch.Pause(Clock.Now);
        else Stopwatch.Start(Clock.Now);
        ClocksTouched();
    }

    public void ResetStopwatch() { Stopwatch.Reset(); ClocksTouched(); }

    private void ClocksTouched()
    {
        State.SetActivity(ActivityKind.Timer, Timer.State != ClockState.Stopped);
        State.SetActivity(ActivityKind.Stopwatch, Stopwatch.State != ClockState.Stopped);
        ClocksChanged?.Invoke();
    }

    /// <summary>Called a few times a second while a clock runs or media is loaded.</summary>
    public void Beat()
    {
        if (Timer.CheckFinished(Clock.Now))
        {
            ClocksTouched();
            Post(new Alert(AlertKind.TimerDone, "Timer", TimeText.Format(Timer.Duration)));
        }
        SyncMedia();
    }

    /// <summary>Paused music leaves the compact island after half a minute, as it does on iOS.</summary>
    public void SyncMedia()
    {
        var m = Settings.Media ? Media.Current : null;
        if (m is null || m.IsPlaying) _pausedAt = null;
        else _pausedAt ??= Clock.Now;
        State.SetActivity(ActivityKind.Media, m is not null && (m.IsPlaying || (Clock.Now - _pausedAt < TimeSpan.FromSeconds(30) && State.Activities.Contains(ActivityKind.Media))));
    }

    public bool NeedsBeat => Timer.State == ClockState.Running || Stopwatch.State == ClockState.Running || State.Activities.Contains(ActivityKind.Media);
}

/// <summary>Files parked on the island. Keeps paths only; the files stay where they are.</summary>
public sealed class Shelf
{
    private const int Max = 24;
    private readonly string _file;
    private readonly List<string> _items = [];

    public IReadOnlyList<string> Items => _items;
    public event Action? Changed;

    public Shelf(string folder)
    {
        _file = Path.Combine(folder, "shelf.txt");
        try { if (File.Exists(_file)) _items.AddRange(File.ReadAllLines(_file).Where(Exists).Take(Max)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("shelf", e); }
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    public void Add(IEnumerable<string> paths)
    {
        var added = paths.Where(Exists).Distinct().ToList();
        _items.RemoveAll(added.Contains);
        _items.InsertRange(0, added);
        if (_items.Count > Max) _items.RemoveRange(Max, _items.Count - Max);
        Save();
    }

    public void Remove(string path) { _items.Remove(path); Save(); }
    public void Clear() { _items.Clear(); Save(); }

    /// <summary>Drops entries whose files have since been moved or deleted.</summary>
    public void Prune() { if (_items.RemoveAll(p => !Exists(p)) > 0) Save(); }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllLines(_file, _items);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("shelf", e); }
        Changed?.Invoke();
    }
}
