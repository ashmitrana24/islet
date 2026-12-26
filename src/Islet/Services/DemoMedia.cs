using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Islet.Services;

/// <summary>A pretend player for <c>--demo</c>: lets you see every state without playing anything.</summary>
internal sealed class DemoMedia : IMediaSource
{
    private readonly (string Title, string Artist, double Seconds, MediaInfo? Info)[] _tracks =
    [
        ("Slow Tide", "Paper Lanterns", 214, null),
        ("Midnight Ferry", "North Pier", 187, null),
        ("A Very Long Title That Has To Be Trimmed Somewhere", "The Extremely Verbose Orchestra", 3725, null),
    ];
    private int _index;

    public MediaInfo? Current { get; private set; }
    public event Action? Changed;

    public Task StartAsync() => Task.CompletedTask;

    public void Load(int index)
    {
        _index = (index + _tracks.Length) % _tracks.Length;
        var t = _tracks[_index];
        var art = Cover(_index);
        Set(new MediaInfo(t.Title, t.Artist, "demo", true, TimeSpan.FromSeconds(t.Seconds * 0.31), TimeSpan.FromSeconds(t.Seconds), Clock.Now, 1, true, true, true, art, Images.AccentOf(art)));
    }

    public void Stop() => Set(null);
    private void Set(MediaInfo? info) { Current = info; Changed?.Invoke(); }

    public void TogglePlay() { if (Current is { } c) Set(c with { IsPlaying = !c.IsPlaying, Position = c.PositionAt(Clock.Now), Stamp = Clock.Now }); }
    public void Next() => Load(_index + 1);
    public void Previous() => Load(_index - 1);
    public void Seek(TimeSpan position) { if (Current is { } c) Set(c with { Position = position, Stamp = Clock.Now }); }
    public void OpenApp() { }
    public void Dispose() { }

    private static RenderTargetBitmap Cover(int i)
    {
        var (a, b, c) = i switch
        {
            0 => (Color.FromRgb(0xFF, 0x8A, 0x5C), Color.FromRgb(0x5B, 0x2A, 0x86), Color.FromRgb(0xFF, 0xD9, 0xA0)),
            1 => (Color.FromRgb(0x1B, 0x3A, 0x6B), Color.FromRgb(0x2E, 0xC4, 0xB6), Color.FromRgb(0xF4, 0xF1, 0xDE)),
            _ => (Color.FromRgb(0xE8, 0x3F, 0x6F), Color.FromRgb(0x32, 0x36, 0x6E), Color.FromRgb(0xFF, 0xBF, 0x00)),
        };
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(a, b, 70), null, new Rect(0, 0, 256, 256));
            dc.DrawEllipse(new SolidColorBrush(c), null, new Point(168, 96), 46, 46);
            for (int k = 0; k < 4; k++)
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(50 + k * 34), b.R, b.G, b.B)), null, new Rect(0, 142 + k * 30, 256, 120));
        }
        var bmp = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        return bmp;
    }
}
