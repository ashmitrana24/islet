namespace Islet.Core;

public enum ClockState { Stopped, Running, Paused }

/// <summary>A countdown that survives sleep: it stores when it ends, not how many ticks are left.</summary>
public sealed class Countdown
{
    private TimeSpan _endsAt, _left;

    public ClockState State { get; private set; }
    public TimeSpan Duration { get; private set; } = TimeSpan.FromMinutes(5);

    public TimeSpan Remaining(TimeSpan now) => State switch
    {
        ClockState.Running => Max(_endsAt - now, TimeSpan.Zero),
        ClockState.Paused => _left,
        _ => Duration,
    };

    public double Progress(TimeSpan now) => Duration > TimeSpan.Zero ? Math.Clamp(Remaining(now) / Duration, 0, 1) : 0;

    public void SetDuration(TimeSpan duration)
    {
        if (State == ClockState.Stopped) Duration = Limit(duration);
    }

    public void Start(TimeSpan duration, TimeSpan now)
    {
        Duration = Limit(duration);
        _endsAt = now + Duration;
        State = ClockState.Running;
    }

    public void Pause(TimeSpan now)
    {
        if (State != ClockState.Running) return;
        _left = Remaining(now);
        State = ClockState.Paused;
    }

    public void Resume(TimeSpan now)
    {
        if (State != ClockState.Paused) return;
        _endsAt = now + _left;
        State = ClockState.Running;
    }

    public void Cancel() => State = ClockState.Stopped;

    /// <summary>True exactly once, when the countdown reaches zero.</summary>
    public bool CheckFinished(TimeSpan now)
    {
        if (State != ClockState.Running || now < _endsAt) return false;
        State = ClockState.Stopped;
        return true;
    }

    private static TimeSpan Limit(TimeSpan t) => t < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : t > TimeSpan.FromHours(24) ? TimeSpan.FromHours(24) : t;
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}

public sealed class StopwatchClock
{
    private TimeSpan _startedAt, _banked;

    public ClockState State { get; private set; }
    public TimeSpan Elapsed(TimeSpan now) => State == ClockState.Running ? _banked + (now - _startedAt) : _banked;

    public void Start(TimeSpan now)
    {
        if (State == ClockState.Running) return;
        _startedAt = now;
        State = ClockState.Running;
    }

    public void Pause(TimeSpan now)
    {
        if (State != ClockState.Running) return;
        _banked = Elapsed(now);
        State = ClockState.Paused;
    }

    public void Reset()
    {
        _banked = TimeSpan.Zero;
        State = ClockState.Stopped;
    }
}

public static class TimeText
{
    /// <summary>4:05, 12:30, 1:02:03. Countdowns round up so "0:00" only ever means finished.</summary>
    public static string Format(TimeSpan t, bool roundUp = false)
    {
        long s = Math.Max(0, (long)(roundUp ? Math.Ceiling(t.TotalSeconds) : Math.Floor(t.TotalSeconds)));
        return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
    }
}

public static class ScreenArea
{
    /// <summary>Whether a window rectangle covers a whole monitor, i.e. is genuinely full screen.</summary>
    public static bool Covers((int L, int T, int R, int B) window, (int L, int T, int R, int B) monitor) =>
        window.L <= monitor.L && window.T <= monitor.T && window.R >= monitor.R && window.B >= monitor.B;
}
