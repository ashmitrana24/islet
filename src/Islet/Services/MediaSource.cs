using System.Windows.Media;

namespace Islet.Services;

public sealed record MediaInfo(
    string Title, string Artist, string AppId, bool IsPlaying,
    TimeSpan Position, TimeSpan Duration, TimeSpan Stamp, double Rate,
    bool CanSeek, bool CanNext, bool CanPrevious, ImageSource? Art, Rgb Accent)
{
    public TimeSpan PositionAt(TimeSpan now)
    {
        var p = IsPlaying ? Position + (now - Stamp) * Rate : Position;
        return p < TimeSpan.Zero ? TimeSpan.Zero : Duration > TimeSpan.Zero && p > Duration ? Duration : p;
    }

    public bool SameTrack(MediaInfo? other) => other is not null && Title == other.Title && Artist == other.Artist;
}

/// <summary>Whatever is playing. Everything here is called and raised on the UI thread.</summary>
public interface IMediaSource : IDisposable
{
    MediaInfo? Current { get; }
    event Action? Changed;
    Task StartAsync();
    void TogglePlay();
    void Next();
    void Previous();
    void Seek(TimeSpan position);
    void OpenApp();
}
