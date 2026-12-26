using System.Text.Json;
using System.Text.Json.Serialization;

namespace Islet.Core;

public enum IslandStyle { Island, Notch }
public enum AccentMode { Artwork, Custom }
public enum ExpandTrigger { Hover, Click }
public enum IdleBehaviour { Show, Hide }
public enum IdleContent { Nothing, Clock }
public enum SongTitle { Always, Briefly, Never }
public enum IdleBackdrop { Aurora, Stars, Waves, None }
public enum MotionFeel { Smooth, Snappy, Bouncy, Reduced }

/// <summary>Everything the user can change. Serialised as-is to settings.json.</summary>
public sealed class Settings
{
    // Look
    public IslandStyle Style { get; set; } = IslandStyle.Island;
    public double IdleWidth { get; set; } = 124;
    public double Height { get; set; } = 36;
    public double Scale { get; set; } = 1;
    public double ExpandedRadius { get; set; } = 40;
    public double TopOffset { get; set; } = 8;
    public double HorizontalPosition { get; set; } = 50;
    /// <summary>How far down the screen the island was dragged, 0 to 100. Null means docked at the top.</summary>
    public double? VerticalPosition { get; set; }
    public bool DragToMove { get; set; } = true;
    public string Background { get; set; } = "#000000";
    public double Opacity { get; set; } = 1;
    public bool Border { get; set; } = true;
    public bool Shadow { get; set; } = true;
    public AccentMode Accent { get; set; } = AccentMode.Artwork;
    public string AccentColor { get; set; } = "#0A84FF";
    public string Font { get; set; } = "";

    // Behaviour
    public ExpandTrigger ExpandOn { get; set; } = ExpandTrigger.Hover;
    public int HoverDelayMs { get; set; } = 160;
    public int CollapseDelayMs { get; set; } = 350;
    public IdleBehaviour WhenIdle { get; set; } = IdleBehaviour.Show;
    public IdleContent IdleShows { get; set; } = IdleContent.Nothing;
    public IdleBackdrop Backdrop { get; set; } = IdleBackdrop.Aurora;
    public bool HideInFullscreen { get; set; } = true;
    public bool ScrollChangesVolume { get; set; } = true;
    public string Display { get; set; } = "";
    public bool HotkeyEnabled { get; set; } = true;
    public string Hotkey { get; set; } = "Ctrl+Alt+I";
    public MotionFeel Motion { get; set; } = MotionFeel.Smooth;
    public bool Use24Hour { get; set; } = false;

    // Activities
    public bool Media { get; set; } = true;
    public SongTitle SongTitle { get; set; } = SongTitle.Always;
    public bool Volume { get; set; } = true;
    public bool Brightness { get; set; } = true;
    public bool Charging { get; set; } = true;
    public bool LowBattery { get; set; } = true;
    public int LowBatteryPercent { get; set; } = 20;
    public bool Devices { get; set; } = true;
    public bool LockKeys { get; set; } = true;
    public bool Notifications { get; set; } = true;
    public string MutedApps { get; set; } = "";
    public bool PrivacyDots { get; set; } = true;
    public bool TimerSound { get; set; } = true;
    public double AlertSeconds { get; set; } = 3;

    [JsonIgnore]
    public IEnumerable<string> MutedAppList =>
        MutedApps.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    public bool IsMuted(string app) =>
        MutedAppList.Any(m => app.Contains(m, StringComparison.OrdinalIgnoreCase));

    /// <summary>Forces every value into a range the UI can draw, so a hand-edited file can't break it.</summary>
    public Settings Normalize()
    {
        var d = new Settings();
        IdleWidth = Clamp(IdleWidth, 80, 260, d.IdleWidth);
        Height = Clamp(Height, 28, 48, d.Height);
        Scale = Clamp(Scale, 0.75, 1.75, d.Scale);
        ExpandedRadius = Clamp(ExpandedRadius, 16, 48, d.ExpandedRadius);
        TopOffset = Clamp(TopOffset, 0, 60, d.TopOffset);
        HorizontalPosition = Clamp(HorizontalPosition, 0, 100, d.HorizontalPosition);
        if (VerticalPosition is { } y) VerticalPosition = double.IsFinite(y) ? Math.Clamp(y, 0, 100) : null;
        Opacity = Clamp(Opacity, 0.5, 1, d.Opacity);
        AlertSeconds = Clamp(AlertSeconds, 1.5, 10, d.AlertSeconds);
        HoverDelayMs = Math.Clamp(HoverDelayMs, 0, 1000);
        CollapseDelayMs = Math.Clamp(CollapseDelayMs, 100, 2000);
        LowBatteryPercent = Math.Clamp(LowBatteryPercent, 5, 50);
        if (!Rgb.TryParse(Background, out _)) Background = d.Background;
        if (!Rgb.TryParse(AccentColor, out _)) AccentColor = d.AccentColor;
        Style = Known(Style); Accent = Known(Accent); ExpandOn = Known(ExpandOn);
        WhenIdle = Known(WhenIdle); IdleShows = Known(IdleShows); Backdrop = Known(Backdrop); SongTitle = Known(SongTitle); Motion = Known(Motion);
        Font ??= ""; Display ??= ""; MutedApps ??= "";
        if (string.IsNullOrWhiteSpace(Hotkey)) Hotkey = d.Hotkey;
        return this;
    }

    private static double Clamp(double v, double min, double max, double fallback) =>
        double.IsFinite(v) ? Math.Clamp(v, min, max) : fallback;

    private static T Known<T>(T value) where T : struct, Enum =>
        Enum.IsDefined(value) ? value : default;
}

/// <summary>Loads and saves settings.json. Writes go to a temp file first so a crash can't truncate it.</summary>
public sealed class SettingsStore(string folder)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Folder { get; } = folder;
    public string FilePath => Path.Combine(Folder, "settings.json");
    public bool Existed { get; private set; }

    public Settings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new Settings();
            Existed = true;
            return (JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings()).Normalize();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the unreadable file so nothing the user wrote is lost.
            try { File.Copy(FilePath, FilePath + ".broken", true); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
            return new Settings();
        }
    }

    public void Save(Settings settings)
    {
        Directory.CreateDirectory(Folder);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
        File.Move(temp, FilePath, true);
    }
}
