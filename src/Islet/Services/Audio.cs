using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Islet.Services;

/// <summary>Default output device: its volume, mute, peak level, and when it changes.</summary>
public sealed class Audio : IDisposable
{
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly VolumeCallback _volumeCallback;
    private readonly DeviceCallback _deviceCallback;
    private IMMDeviceEnumerator? _devices;
    private IAudioEndpointVolume? _volume;
    private IAudioMeterInformation? _meter;
    private string _deviceId = "";
    private bool _disposed;

    public double Level { get; private set; }
    public bool Muted { get; private set; }
    public string DeviceName { get; private set; } = "";

    public event Action? VolumeChanged;
    /// <summary>Name of the new output and whether it is worn (headphones, earbuds, a headset).</summary>
    public event Action<string, bool>? DeviceChanged;

    public Audio()
    {
        _volumeCallback = new(this);
        _deviceCallback = new(this);
    }

    public void Start()
    {
        _devices = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
        _devices.RegisterEndpointNotificationCallback(_deviceCallback);
        Attach(announce: false);
    }

    private void Attach(bool announce)
    {
        if (_disposed || _devices is null) return;
        try
        {
            if (_devices.GetDefaultAudioEndpoint(0, 1, out var device) != 0 || device is null) { Detach(); _deviceId = ""; return; }
            device.GetId(out var id);
            if (id == _deviceId && _volume is not null) return;
            Detach();
            _deviceId = id;

            var iid = typeof(IAudioEndpointVolume).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(in iid, 23, 0, out var volume));
            _volume = (IAudioEndpointVolume)volume;
            _volume.RegisterControlChangeNotify(_volumeCallback);
            _volume.GetMasterVolumeLevelScalar(out var level);
            _volume.GetMute(out var muted);
            (Level, Muted) = (level, muted);

            iid = typeof(IAudioMeterInformation).GUID;
            if (device.Activate(in iid, 23, 0, out var meter) == 0) _meter = (IAudioMeterInformation)meter;

            var (name, worn) = Describe(device);
            DeviceName = name;
            if (announce && name.Length > 0) DeviceChanged?.Invoke(name, worn);
        }
        catch (Exception e) { Log.Error("audio device", e); }
    }

    private void Detach()
    {
        if (_volume is not null)
        {
            try { _volume.UnregisterControlChangeNotify(_volumeCallback); }
            catch (Exception e) when (e is COMException or InvalidComObjectException) { }
        }
        _volume = null;
        _meter = null;
    }

    private static (string, bool) Describe(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) != 0) return ("", false);
        string Text(string guid, int pid) { var key = new PROPERTYKEY { Id = new Guid(guid), Pid = pid }; return store.GetValue(in key, out var v) == 0 ? v.TakeString() : ""; }
        var name = Text("026e516e-b814-414b-83cd-856d6fef4822", 2);
        if (name.Length == 0) name = Text("a45c254e-df1c-4efd-8020-67d146a850e0", 14);
        var formKey = new PROPERTYKEY { Id = new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), Pid = 0 };
        uint form = store.GetValue(in formKey, out var f) == 0 ? f.UInt : 0;
        return (name, form is 3 or 5);
    }

    /// <summary>Loudness of what is playing right now, 0 to 1.</summary>
    public double Peak()
    {
        try { return _meter is not null && _meter.GetPeakValue(out var p) == 0 ? p : 0; }
        catch (Exception e) when (e is COMException or InvalidComObjectException) { return 0; }
    }

    public void Nudge(double delta)
    {
        if (_volume is null) return;
        try
        {
            var none = Guid.Empty;
            _volume.SetMasterVolumeLevelScalar((float)Math.Clamp(Level + delta, 0, 1), in none);
            if (Muted && delta > 0) _volume.SetMute(false, in none);
        }
        catch (COMException e) { Log.Error("set volume", e); }
    }

    private void OnVolume(double level, bool muted) => _ui.BeginInvoke(() =>
    {
        if (_disposed || (Math.Abs(level - Level) < 0.0005 && muted == Muted)) return;
        (Level, Muted) = (level, muted);
        VolumeChanged?.Invoke();
    });

    // The device list must not be touched from inside its own callback, hence BeginInvoke.
    private void OnDefaultDevice() => _ui.BeginInvoke(() => Attach(announce: true));

    public void Dispose()
    {
        _disposed = true;
        Detach();
        try { _devices?.UnregisterEndpointNotificationCallback(_deviceCallback); } catch (COMException) { }
        _devices = null;
    }

    private sealed class VolumeCallback(Audio owner) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(nint data)
        {
            bool muted = Marshal.ReadInt32(data, 16) != 0;
            float level = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, 20));
            owner.OnVolume(level, muted);
            return 0;
        }
    }

    private sealed class DeviceCallback(Audio owner) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string id, int state) => 0;
        public int OnDeviceAdded(string id) => 0;
        public int OnDeviceRemoved(string id) => 0;
        public int OnDefaultDeviceChanged(int flow, int role, string? id)
        {
            if (flow == 0 && role == 1) owner.OnDefaultDevice();
            return 0;
        }
        public int OnPropertyValueChanged(string id, PROPERTYKEY key) => 0;
    }

    // ---- COM

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROPERTYKEY { public Guid Id; public int Pid; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Pointer;
        [FieldOffset(8)] public uint UInt;

        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT v);

        public string TakeString()
        {
            var s = Type == 31 ? Marshal.PtrToStringUni(Pointer) ?? "" : "";
            PropVariantClear(ref this);
            return s;
        }
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out nint devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(in Guid iid, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(in PROPERTYKEY key, out PROPVARIANT value);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetMasterVolumeLevel(float db, in Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, in Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(int channel, float db, in Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, in Guid context);
        [PreserveSig] int GetChannelVolumeLevel(int channel, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, in Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    [ComVisible(true), Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(nint data);
    }

    [ComVisible(true), Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PROPERTYKEY key);
    }
}
