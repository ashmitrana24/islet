using System.Windows.Input;
using Microsoft.Win32;

namespace Islet.Services;

/// <summary>Launch at sign-in, through the per-user Run key (no admin, visible in Task Manager).</summary>
internal static class Autostart
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Islet";

    public static bool Enabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue(Name) is string s && s.Contains(Environment.ProcessPath ?? "?", StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (value) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue(Name, false);
        }
    }
}

/// <summary>One global shortcut.</summary>
internal sealed class Hotkey(nint window) : IDisposable
{
    private const int Id = 1;

    /// <summary>False when the shortcut couldn't be read or another app already owns it.</summary>
    public bool Set(string? text)
    {
        Native.UnregisterHotKey(window, Id);
        if (text is null) return true;
        return Parse(text) is { } p && Native.RegisterHotKey(window, Id, p.Modifiers | 0x4000, p.Key);
    }

    public static (uint Modifiers, uint Key)? Parse(string text)
    {
        uint modifiers = 0, key = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl": modifiers |= 2; break;
                case "alt": modifiers |= 1; break;
                case "shift": modifiers |= 4; break;
                case "win": modifiers |= 8; break;
                default:
                    if (!Enum.TryParse<Key>(part.Length == 1 && char.IsDigit(part[0]) ? "D" + part : part, true, out var k)) return null;
                    key = (uint)KeyInterop.VirtualKeyFromKey(k);
                    break;
            }
        }
        return key != 0 && modifiers is not (0 or 4) ? (modifiers, key) : null;
    }

    public static string? Describe(Key key, ModifierKeys modifiers)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.None) return null;
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key is >= Key.D0 and <= Key.D9 ? key.ToString()[1..] : key.ToString());
        var text = string.Join("+", parts);
        return Parse(text) is null ? null : text;
    }

    public void Dispose() => Native.UnregisterHotKey(window, Id);
}
