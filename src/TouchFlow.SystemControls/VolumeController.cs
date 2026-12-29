using System.Runtime.InteropServices;
using TouchFlow.Core;

namespace TouchFlow.SystemControls;

/// <summary>
/// Windows Core Audio endpoint volume. The default output is looked up on every call (well under a
/// millisecond or two) so plugging in headphones never leaves us controlling the wrong device.
/// </summary>
public sealed class VolumeController : IVolumeController
{
    public double Volume
    {
        get => Use(v => { v.GetMasterVolumeLevelScalar(out var level); return level; });
        set => Use(v => { var ctx = Guid.Empty; return v.SetMasterVolumeLevelScalar((float)Math.Clamp(value, 0, 1), ref ctx); });
    }

    public bool Muted
    {
        get => Use(v => { v.GetMute(out var m); return m; });
        set => Use(v => { var ctx = Guid.Empty; return v.SetMute(value, ref ctx); });
    }

    public string DeviceName
    {
        get
        {
            var device = DefaultDevice();
            IPropertyStore? store = null;
            try
            {
                device.OpenPropertyStore(0, out store);
                var key = new PropertyKey { Format = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
                store.GetValue(ref key, out var value);
                var name = value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null;
                PropVariantClear(ref value);
                return name ?? "Default output";
            }
            finally
            {
                if (store != null) Marshal.ReleaseComObject(store);
                Marshal.ReleaseComObject(device);
            }
        }
    }

    private static T Use<T>(Func<IAudioEndpointVolume, T> action)
    {
        var device = DefaultDevice();
        object? o = null;
        try
        {
            var iid = typeof(IAudioEndpointVolume).GUID;
            device.Activate(ref iid, 23 /* CLSCTX_ALL */, 0, out o);
            return action((IAudioEndpointVolume)o);
        }
        finally
        {
            if (o != null) Marshal.ReleaseComObject(o);
            Marshal.ReleaseComObject(device);
        }
    }

    private static IMMDevice DefaultDevice()
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try { enumerator.GetDefaultAudioEndpoint(0 /* render */, 1 /* multimedia */, out var d); return d; }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant v);

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public int Id; }
    [StructLayout(LayoutKind.Sequential)] private struct PropVariant { public ushort Type, R1, R2, R3; public nint Pointer, Extra; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int mask, out nint devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        void OpenPropertyStore(int access, out IPropertyStore store);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out int count);
        void GetAt(int index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(nint notify);
        void UnregisterControlChangeNotify(nint notify);
        void GetChannelCount(out int count);
        void SetMasterVolumeLevel(float db, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        void GetMasterVolumeLevel(out float db);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(int channel, float db, ref Guid context);
        void SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);
        void GetChannelVolumeLevel(int channel, out float db);
        void GetChannelVolumeLevelScalar(int channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
