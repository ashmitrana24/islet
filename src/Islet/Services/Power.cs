using System.Runtime.InteropServices;

namespace Islet.Services;

/// <summary>Battery, charger and screen brightness, all delivered as power-setting messages to our window.</summary>
public sealed class Power : IDisposable
{
    private static readonly Guid AcDcSource = new("5d3e9a59-e9d5-4b00-a6bd-ff34ff516548");
    private static readonly Guid BatteryPercent = new("a7ad8041-b45a-4cae-87a3-eecbb468a9e1");
    private static readonly Guid DisplayBrightness = new("8ffee2c6-2d01-46be-adb9-398addc5b4ff");

    private readonly List<nint> _registrations = [];
    private int _brightness = -1;

    public bool HasBattery { get; private set; }
    public bool PluggedIn { get; private set; } = true;
    /// <summary>Windows' battery saver, when decoration should stop moving.</summary>
    public bool SaverOn { get; private set; }
    public int Percent { get; private set; } = 100;

    public event Action<bool>? PlugChanged;
    public event Action? PercentChanged;
    public event Action<double>? BrightnessChanged;

    public void Start(nint window)
    {
        Read();
        foreach (var setting in new[] { AcDcSource, BatteryPercent, DisplayBrightness })
        {
            var handle = Native.RegisterPowerSettingNotification(window, in setting, 0);
            if (handle != 0) _registrations.Add(handle);
        }
    }

    private void Read()
    {
        if (!Native.GetSystemPowerStatus(out var s)) return;
        HasBattery = (s.BatteryFlag & 128) == 0 && s.BatteryLifePercent <= 100;
        PluggedIn = s.ACLineStatus != 0;
        SaverOn = s.SystemStatusFlag == 1;
        if (HasBattery) Percent = s.BatteryLifePercent;
    }

    public void OnMessage(nint wParam, nint lParam)
    {
        bool wasPlugged = PluggedIn;
        int was = Percent;
        Read();
        if (HasBattery && PluggedIn != wasPlugged) PlugChanged?.Invoke(PluggedIn);
        if (HasBattery && Percent != was) PercentChanged?.Invoke();

        if (wParam != Native.PBT_POWERSETTINGCHANGE || lParam == 0) return;
        if (Marshal.PtrToStructure<Guid>(lParam) != DisplayBrightness || Marshal.ReadInt32(lParam, 16) < 4) return;
        int value = Math.Clamp(Marshal.ReadInt32(lParam, 20), 0, 100);
        // Windows reports the current value on registration; only later ones are changes.
        if (_brightness >= 0 && value != _brightness) BrightnessChanged?.Invoke(value / 100d);
        _brightness = value;
    }

    public void Dispose()
    {
        foreach (var r in _registrations) Native.UnregisterPowerSettingNotification(r);
        _registrations.Clear();
    }
}
