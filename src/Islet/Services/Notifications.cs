using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Storage.Streams;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Islet.Services;

public sealed record Toast(uint Id, string App, string AppId, string Title, string Body, ImageSource? Icon);

/// <summary>
/// Mirrors notifications from other apps. Windows only raises change events for packaged apps, so this
/// checks the list every couple of seconds instead. Nothing is stored.
/// </summary>
public sealed class Notifications : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<string, ImageSource?> _icons = [];
    private UserNotificationListener? _listener;
    private HashSet<uint>? _seen;
    private bool _busy;

    public event Action<Toast>? Arrived;
    public bool Denied { get; private set; }

    public Notifications()
    {
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.5) };
        _timer.Tick += async (_, _) => await PollAsync();
    }

    public async Task StartAsync()
    {
        _listener = UserNotificationListener.Current;
        Denied = await _listener.RequestAccessAsync() != UserNotificationListenerAccessStatus.Allowed;
        if (Denied) return;
        _seen = null;
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    private async Task PollAsync()
    {
        if (_busy || _listener is null) return;
        _busy = true;
        try
        {
            var all = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            var ids = all.Select(n => n.Id).ToHashSet();
            if (_seen is not null)
                foreach (var n in all.Where(n => !_seen.Contains(n.Id)).OrderBy(n => n.CreationTime).TakeLast(4))
                    if (await ReadAsync(n) is { } toast) Arrived?.Invoke(toast);
            _seen = ids;
        }
        catch (Exception e) { Log.Error("notifications", e); }
        finally { _busy = false; }
    }

    private async Task<Toast?> ReadAsync(UserNotification n)
    {
        var lines = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements()
            .Select(t => t.Text?.Trim() ?? "").Where(t => t.Length > 0).ToList();
        if (lines is null or { Count: 0 }) return null;

        string app = "", id = "";
        ImageSource? icon = null;
        try
        {
            app = n.AppInfo?.DisplayInfo?.DisplayName ?? "";
            id = n.AppInfo?.AppUserModelId ?? "";
            icon = await IconAsync(n, id.Length > 0 ? id : app);
        }
        catch (Exception e) { Log.Error("notification app", e); }
        return new Toast(n.Id, app, id, lines[0], string.Join(" ", lines.Skip(1)).ReplaceLineEndings(" "), icon);
    }

    private async Task<ImageSource?> IconAsync(UserNotification n, string key)
    {
        if (_icons.TryGetValue(key, out var known)) return known;
        ImageSource? icon = null;
        try
        {
            var logo = n.AppInfo?.DisplayInfo?.GetLogo(new Windows.Foundation.Size(64, 64));
            if (logo is not null)
            {
                using var stream = await logo.OpenReadAsync();
                using var reader = new DataReader(stream.GetInputStreamAt(0));
                await reader.LoadAsync((uint)stream.Size);
                var bytes = new byte[reader.UnconsumedBufferLength];
                reader.ReadBytes(bytes);
                icon = Images.Decode(bytes).Item1;
            }
        }
        catch (Exception e) { Log.Error("notification icon", e); }
        return _icons[key] = icon;
    }

    public void Dispose() => Stop();
}
