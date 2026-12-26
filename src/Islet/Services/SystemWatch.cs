using System.Windows.Threading;
using Microsoft.Win32;

namespace Islet.Services;

/// <summary>
/// One slow timer for the few things Windows has no usable event for: full-screen apps, the lock keys,
/// and microphone/camera use. Deliberately no keyboard hook, which anti-cheat software dislikes.
/// </summary>
public sealed class SystemWatch : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly nint _ownWindow;
    private int _tick;
    private bool? _caps, _num;
    private bool _scanning;

    public bool Fullscreen { get; private set; }
    public bool MicInUse { get; private set; }
    public bool CameraInUse { get; private set; }

    public event Action? Ticked;
    public event Action? FullscreenChanged;
    public event Action? PrivacyChanged;
    public event Action<bool, bool>? LockKeyChanged;

    public SystemWatch(nint ownWindow)
    {
        _ownWindow = ownWindow;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(200) };
        _timer.Tick += (_, _) => Tick();
    }

    public void Start() => _timer.Start();

    private void Tick()
    {
        try
        {
            CheckLockKeys();
            if (_tick % 2 == 0) CheckFullscreen();
            if (_tick++ % 8 == 0) CheckPrivacy();
            Ticked?.Invoke();
        }
        catch (Exception e) { Log.Error("watch", e); }
    }

    private void CheckLockKeys()
    {
        bool caps = (Native.GetKeyState(0x14) & 1) != 0, num = (Native.GetKeyState(0x90) & 1) != 0;
        if (_caps is { } c && c != caps) LockKeyChanged?.Invoke(true, caps);
        if (_num is { } n && n != num) LockKeyChanged?.Invoke(false, num);
        (_caps, _num) = (caps, num);
    }

    private void CheckFullscreen()
    {
        bool now = IsFullscreen();
        if (now == Fullscreen) return;
        Fullscreen = now;
        FullscreenChanged?.Invoke();
    }

    private bool IsFullscreen()
    {
        var window = Native.GetForegroundWindow();
        if (window == 0 || window == _ownWindow) return false;

        var monitor = Native.MonitorFromWindow(_ownWindow, 2);
        if (Native.MonitorFromWindow(window, 2) != monitor) return false;
        if (Native.SHQueryUserNotificationState(out var state) == 0 && state == 3) return true;

        Native.GetWindowThreadProcessId(window, out var pid);
        if (pid == Environment.ProcessId) return false;
        if (Native.ClassName(window) is "#32769" or "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow"
            or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "ForegroundStaging") return false;

        // A maximised window also covers the screen when the taskbar auto-hides; that isn't full screen.
        bool captioned = (Native.GetWindowLong(window, Native.GWL_STYLE) & Native.WS_CAPTION) == Native.WS_CAPTION;
        if (captioned && Native.IsZoomed(window)) return false;

        return Native.GetWindowRect(window, out var r) && Native.Describe(monitor) is { } d
            && ScreenArea.Covers((r.L, r.T, r.R, r.B), d.Bounds);
    }

    private async void CheckPrivacy()
    {
        if (_scanning) return;
        _scanning = true;
        try
        {
            var (mic, camera) = await Task.Run(() => (InUse("microphone"), InUse("webcam")));
            if (mic == MicInUse && camera == CameraInUse) return;
            (MicInUse, CameraInUse) = (mic, camera);
            PrivacyChanged?.Invoke();
        }
        catch (Exception e) { Log.Error("privacy", e); }
        finally { _scanning = false; }
    }

    /// <summary>Windows records a zero stop time for as long as an app holds the device.</summary>
    private static bool InUse(string device)
    {
        using var root = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{device}");
        return root is not null && Any(root, 2);

        static bool Any(RegistryKey key, int depth)
        {
            foreach (var name in key.GetSubKeyNames())
            {
                using var app = key.OpenSubKey(name);
                if (app is null) continue;
                if (app.GetValue("LastUsedTimeStart") is long start && start != 0 && app.GetValue("LastUsedTimeStop") is long stop && stop == 0) return true;
                if (depth > 1 && Any(app, depth - 1)) return true;
            }
            return false;
        }
    }

    public void Dispose() => _timer.Stop();
}
