using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;
using PlaybackStatus = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace Islet.Services;

/// <summary>
/// Now-playing info from the Windows media session API: Spotify, browsers, Apple Music, VLC, anything
/// that shows up in the volume flyout. Events only mark the state dirty; one loop on the UI thread
/// re-reads it, so events arriving on several threads at once can't race each other.
/// </summary>
public sealed class WindowsMedia : IMediaSource
{
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _safetyPoll;
    private SessionManager? _manager;
    private Session? _session;
    private bool _dirty, _busy, _artDirty = true, _disposed;
    private (string Track, BitmapSource? Image, Rgb Accent) _art = ("", null, Palette.Neutral);

    public MediaInfo? Current { get; private set; }
    public event Action? Changed;

    public WindowsMedia()
    {
        // Some players forget to announce changes.
        _safetyPoll = new DispatcherTimer(TimeSpan.FromSeconds(4), DispatcherPriority.Background, (_, _) => Invalidate(), _ui);
        _safetyPoll.Stop();
    }

    public async Task StartAsync()
    {
        _manager = await SessionManager.RequestAsync();
        _manager.CurrentSessionChanged += (_, _) => Invalidate();
        _manager.SessionsChanged += (_, _) => Invalidate();
        _safetyPoll.Start();
        Invalidate();
    }

    private void Invalidate(bool art = false) => _ui.BeginInvoke(async () =>
    {
        _dirty = true;
        _artDirty |= art;
        if (_busy || _disposed) return;
        _busy = true;
        try
        {
            while (_dirty && !_disposed)
            {
                _dirty = false;
                await RefreshAsync();
            }
        }
        catch (Exception e)
        {
            // A player that is shutting down fails its calls; the next event or poll recovers.
            Log.Error("media", e);
        }
        finally { _busy = false; }
    });

    private Session? Pick()
    {
        if (_manager is null) return null;
        var current = _manager.GetCurrentSession();
        if (IsPlaying(current)) return current;
        return _manager.GetSessions().FirstOrDefault(IsPlaying) ?? current;
    }

    private static bool IsPlaying(Session? s)
    {
        try { return s?.GetPlaybackInfo()?.PlaybackStatus == PlaybackStatus.Playing; }
        catch (Exception) { return false; }
    }

    private void Attach(Session? session)
    {
        if (_session?.SourceAppUserModelId == session?.SourceAppUserModelId && ReferenceEquals(_session, session)) return;
        Detach();
        _session = session;
        if (session is null) return;
        session.MediaPropertiesChanged += OnProperties;
        session.PlaybackInfoChanged += OnPlayback;
        session.TimelinePropertiesChanged += OnTimeline;
    }

    private void Detach()
    {
        if (_session is not { } s) return;
        try
        {
            s.MediaPropertiesChanged -= OnProperties;
            s.PlaybackInfoChanged -= OnPlayback;
            s.TimelinePropertiesChanged -= OnTimeline;
        }
        catch (Exception e) { Log.Error("media detach", e); }
        _session = null;
    }

    private void OnProperties(Session s, MediaPropertiesChangedEventArgs e) => Invalidate(art: true);
    private void OnPlayback(Session s, PlaybackInfoChangedEventArgs e) => Invalidate();
    private void OnTimeline(Session s, TimelinePropertiesChangedEventArgs e) => Invalidate();

    private async Task RefreshAsync()
    {
        Attach(Pick());
        if (_session is not { } s) { Publish(null); return; }

        var playback = s.GetPlaybackInfo();
        if (playback is null || playback.PlaybackStatus is PlaybackStatus.Closed or PlaybackStatus.Stopped) { Publish(null); return; }

        var props = await s.TryGetMediaPropertiesAsync();
        if (props is null || string.IsNullOrWhiteSpace(props.Title)) { Publish(null); return; }

        var track = $"{s.SourceAppUserModelId}\n{props.Title}\n{props.Artist}\n{props.AlbumTitle}";
        if (_artDirty || track != _art.Track)
        {
            _artDirty = false;
            var (image, accent) = await LoadArtAsync(props.Thumbnail);
            // Players often clear the thumbnail for an instant mid-track; keep what we have.
            if (image is not null || track != _art.Track) _art = (track, image, accent);
        }

        var line = s.GetTimelineProperties();
        var controls = playback.Controls;
        var rate = playback.PlaybackRate is > 0 and var r ? r : 1;
        var duration = line is null ? TimeSpan.Zero : line.EndTime - line.StartTime;
        var position = line is null ? TimeSpan.Zero : line.Position - line.StartTime;
        var now = Clock.Now;
        var stamp = now;
        if (line is not null && line.LastUpdatedTime.Year > 2000)
        {
            var age = DateTimeOffset.Now - line.LastUpdatedTime;
            if (age > TimeSpan.Zero && age < TimeSpan.FromHours(12)) stamp = now - age;
        }

        Publish(new MediaInfo(
            props.Title.Trim(), FirstNonEmpty(props.Artist, props.AlbumArtist, props.Subtitle), s.SourceAppUserModelId ?? "",
            playback.PlaybackStatus == PlaybackStatus.Playing, position, duration, stamp, rate,
            controls?.IsPlaybackPositionEnabled == true && duration > TimeSpan.Zero,
            controls?.IsNextEnabled == true, controls?.IsPreviousEnabled == true, _art.Image, _art.Accent));
    }

    private static string FirstNonEmpty(params string?[] options) => options.FirstOrDefault(o => !string.IsNullOrWhiteSpace(o))?.Trim() ?? "";

    private void Publish(MediaInfo? info)
    {
        if (_disposed) return;
        // The computed stamp jitters by microseconds; don't redraw for that.
        if (info is not null && Current is { } c && info with { Stamp = c.Stamp, Position = c.Position } == c
            && (info.PositionAt(Clock.Now) - c.PositionAt(Clock.Now)).Duration() < TimeSpan.FromMilliseconds(400)) return;
        if (info is null && Current is null) return;
        Current = info;
        Changed?.Invoke();
    }

    private static async Task<(BitmapSource?, Rgb)> LoadArtAsync(IRandomAccessStreamReference? reference)
    {
        if (reference is null) return (null, Palette.Neutral);
        try
        {
            using var stream = await reference.OpenReadAsync();
            if (stream.Size is 0 or > 20_000_000) return (null, Palette.Neutral);
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            var bytes = new byte[reader.UnconsumedBufferLength];
            reader.ReadBytes(bytes);
            return await Task.Run(() => Images.Decode(bytes));
        }
        catch (Exception e)
        {
            Log.Error("artwork", e);
            return (null, Palette.Neutral);
        }
    }

    private async void Command(Func<Session, Task> action)
    {
        if (_session is not { } s) return;
        try { await action(s); }
        catch (Exception e) { Log.Error("media command", e); }
        Invalidate();
    }

    public void TogglePlay() => Command(async s => await s.TryTogglePlayPauseAsync());
    public void Next() => Command(async s => await s.TrySkipNextAsync());
    public void Previous() => Command(async s => await s.TrySkipPreviousAsync());

    public void Seek(TimeSpan position)
    {
        if (Current is { } c)
        {
            // Show the new position now rather than after the player replies.
            Current = c with { Position = position, Stamp = Clock.Now };
            Changed?.Invoke();
        }
        Command(async s => await s.TryChangePlaybackPositionAsync(position.Ticks));
    }

    public void OpenApp()
    {
        if (Current?.AppId is { Length: > 0 } id) AppLauncher.Activate(id);
    }

    public void Dispose()
    {
        _disposed = true;
        _safetyPoll.Stop();
        Detach();
    }
}

internal static class AppLauncher
{
    /// <summary>Brings the app with this AppUserModelID to the front.</summary>
    public static void Activate(string appId)
    {
        try
        {
            var name = Path.GetFileNameWithoutExtension(appId.Split('!')[0].Split('_')[0]);
            var window = Process.GetProcesses()
                .Where(p => p.MainWindowHandle != 0 && (appId.Contains(p.ProcessName, StringComparison.OrdinalIgnoreCase) || p.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase)))
                .Select(p => p.MainWindowHandle).FirstOrDefault();
            if (window != 0)
            {
                if (Native.IsIconic(window)) Native.ShowWindow(window, 9);
                Native.SetForegroundWindow(window);
            }
            else if (appId.Contains('!'))
                Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { $"shell:AppsFolder\\{appId}" } });
        }
        catch (Exception e) { Log.Error("open app", e); }
    }
}
