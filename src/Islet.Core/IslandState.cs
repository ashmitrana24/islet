namespace Islet.Core;

/// <summary>Ongoing things that keep the island open in its compact form, most important first.</summary>
public enum ActivityKind { Timer, Stopwatch, Media }

public enum AlertKind
{
    Charging, Unplugged, LowBattery, Volume, Brightness, Device, CapsLock, NumLock, Track, Notification, TimerDone,
}

/// <summary>Something that appears for a moment and leaves.</summary>
public sealed record Alert(AlertKind Kind, string Title, string Detail = "", double Level = 0, bool On = false, object? Payload = null)
{
    /// <summary>Alerts sharing a channel update in place instead of queueing (holding a volume key, say).</summary>
    public string? Channel => Kind switch
    {
        AlertKind.Volume or AlertKind.Brightness => "level",
        AlertKind.CapsLock or AlertKind.NumLock => "lock",
        AlertKind.Charging or AlertKind.Unplugged => "power",
        AlertKind.Track => "track",
        AlertKind.Device => "device",
        _ => null,
    };

    /// <summary>Feedback for something the user just pressed: must appear at once, and is worthless later.</summary>
    public bool IsImmediate => Kind is AlertKind.Volume or AlertKind.Brightness or AlertKind.CapsLock or AlertKind.NumLock;

    public bool StaysUntilDismissed => Kind is AlertKind.TimerDone;
}

public enum PresentationMode { Hidden, Idle, Compact, Alert, Expanded }

public sealed record Presentation(PresentationMode Mode, ActivityKind? Primary = null, ActivityKind? Secondary = null, Alert? Alert = null);

/// <summary>
/// Decides what the island shows. No UI and no clock of its own: callers pass the time in, which keeps
/// every rule here testable.
/// </summary>
public sealed class IslandState
{
    private const int MaxQueue = 6;
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(20);

    private readonly record struct Queued(Alert Alert, TimeSpan Duration, TimeSpan PostedAt);

    private readonly SortedSet<ActivityKind> _activities = [];
    private readonly LinkedList<Queued> _queue = [];
    private Queued? _current;
    private TimeSpan _endsAt;
    private TimeSpan? _heldAt;
    private bool _expanded, _suppressed, _hideWhenIdle, _peeking;

    public Presentation Current { get; private set; } = new(PresentationMode.Idle);
    public event Action<Presentation>? Changed;

    public bool IsExpanded => _expanded;
    public IReadOnlyCollection<ActivityKind> Activities => _activities;

    /// <summary>When <see cref="Tick"/> next has something to do, or null if nothing is pending.</summary>
    public TimeSpan? NextDeadline => _current is { } c && !_expanded && !_suppressed && _heldAt is null && !c.Alert.StaysUntilDismissed ? _endsAt : null;

    public void SetActivity(ActivityKind kind, bool active)
    {
        if (active ? _activities.Add(kind) : _activities.Remove(kind)) Update();
    }

    public void SetExpanded(bool expanded, TimeSpan now)
    {
        if (_expanded == expanded) return;
        _expanded = expanded;
        if (expanded) DropCurrent();
        else Advance(now);
        Update();
    }

    /// <summary>Hides everything, e.g. while a full-screen app is in front.</summary>
    public void SetSuppressed(bool suppressed, TimeSpan now)
    {
        if (_suppressed == suppressed) return;
        _suppressed = suppressed;
        if (suppressed)
        {
            _expanded = false;
            // Momentary alerts are pointless once the user is back; a finished timer is not.
            if (_current is { Alert.StaysUntilDismissed: false }) _current = null;
        }
        else if (_current is null) Advance(now);
        Update();
    }

    public void SetIdleHiding(bool hide, bool peeking)
    {
        if (_hideWhenIdle == hide && _peeking == peeking) return;
        (_hideWhenIdle, _peeking) = (hide, peeking);
        Update();
    }

    /// <summary>Keeps the current alert up while the pointer rests on it.</summary>
    public void Hold(bool hold, TimeSpan now)
    {
        if (hold) _heldAt ??= now;
        else if (_heldAt is { } since)
        {
            _heldAt = null;
            _endsAt += now - since;
        }
    }

    public void Post(Alert alert, TimeSpan duration, TimeSpan now)
    {
        var item = new Queued(alert, duration, now);

        if (alert.StaysUntilDismissed)
        {
            _expanded = false;
            Requeue(now);
            Show(item, now);
        }
        else if (_expanded || _suppressed)
        {
            // The open island already shows the new song, so announcing it afterwards would be noise.
            if (!alert.IsImmediate && alert.Kind != AlertKind.Track) Enqueue(item);
        }
        else if (_current is null) Show(item, now);
        else if (alert.Channel is { } channel && channel == _current.Value.Alert.Channel) Show(item, now);
        else if (alert.IsImmediate && !_current.Value.Alert.StaysUntilDismissed)
        {
            Requeue(now);
            Show(item, now);
        }
        else if (!alert.IsImmediate) Enqueue(item);

        Update();
    }

    public void Dismiss(TimeSpan now)
    {
        if (_current is null) return;
        DropCurrent();
        Advance(now);
        Update();
    }

    public void Tick(TimeSpan now)
    {
        if (NextDeadline is not { } due || now < due) return;
        _current = null;
        Advance(now);
        Update();
    }

    private void Show(Queued item, TimeSpan now)
    {
        _current = item;
        _endsAt = now + item.Duration;
        if (_heldAt is not null) _heldAt = now;
    }

    private void Enqueue(Queued item)
    {
        if (item.Alert.Channel is { } channel)
        {
            for (var n = _queue.First; n is not null; n = n.Next)
                if (n.Value.Alert.Channel == channel) { n.Value = item; return; }
        }
        _queue.AddLast(item);
        if (_queue.Count > MaxQueue) _queue.RemoveFirst();
    }

    /// <summary>Puts an interrupted alert back at the front so the user still gets to read it.</summary>
    private void Requeue(TimeSpan now)
    {
        if (_current is { } c && !c.Alert.IsImmediate && _endsAt - now > TimeSpan.FromSeconds(0.75))
            _queue.AddFirst(c with { Duration = _endsAt - now });
        _current = null;
    }

    private void DropCurrent()
    {
        _current = null;
        _heldAt = null;
    }

    private void Advance(TimeSpan now)
    {
        while (!_expanded && !_suppressed && _current is null && _queue.First is { } next)
        {
            _queue.RemoveFirst();
            if (now - next.Value.PostedAt < StaleAfter) Show(next.Value, now);
        }
    }

    private void Update()
    {
        ActivityKind? primary = _activities.Count > 0 ? _activities.Min : null;
        ActivityKind? secondary = _activities.Count > 1 ? _activities.Skip(1).First() : null;

        var next =
            _suppressed ? new Presentation(PresentationMode.Hidden) :
            _expanded ? new Presentation(PresentationMode.Expanded, primary, secondary) :
            _current is { } c ? new Presentation(PresentationMode.Alert, primary, secondary, c.Alert) :
            primary is not null ? new Presentation(PresentationMode.Compact, primary, secondary) :
            _hideWhenIdle && !_peeking ? new Presentation(PresentationMode.Hidden) :
            new Presentation(PresentationMode.Idle);

        if (next == Current) return;
        Current = next;
        Changed?.Invoke(next);
    }
}
