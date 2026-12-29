using System.Runtime.InteropServices;
using TouchFlow.Core;
using static TouchFlow.GestureEngine.Native;

namespace TouchFlow.GestureEngine;

public sealed record TouchpadInfo(
    string Path, uint VendorId, uint ProductId, int MaxContactsPerReport, SurfaceSize Size, bool SizeKnown,
    int LogicalWidth, int LogicalHeight);

/// <summary>Reads finger positions out of a precision touchpad's HID reports.</summary>
internal sealed class TouchpadDevice : IDisposable
{
    private const ushort PageDigitizer = 0x0D, PageGeneric = 0x01, PageButton = 0x09;
    private const ushort UsageTouchpad = 0x05, UsageTip = 0x42, UsageConfidence = 0x47, UsageContactId = 0x51, UsageContactCount = 0x54;
    private const ushort UsageX = 0x30, UsageY = 0x31;

    private readonly nint _preparsed;
    private readonly ushort[] _fingers;          // one link collection per finger slot
    private readonly ushort[] _usages = new ushort[32];
    private readonly HIDP_VALUE_CAPS _x, _y;
    private readonly FrameAssembler _assembler = new();

    public TouchpadInfo Info { get; }

    private TouchpadDevice(nint preparsed, TouchpadInfo info, ushort[] fingers, HIDP_VALUE_CAPS x, HIDP_VALUE_CAPS y)
        => (_preparsed, Info, _fingers, _x, _y) = (preparsed, info, fingers, x, y);

    public static List<nint> FindHandles()
    {
        uint count = 0, size = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
        GetRawInputDeviceList(null, ref count, size);
        var list = new RAWINPUTDEVICELIST[count];
        var n = GetRawInputDeviceList(list, ref count, size);
        return n == uint.MaxValue ? [] : list.Take((int)n).Where(d => d.Type == 2).Select(d => d.Device).ToList();
    }

    /// <summary>Returns null when the device is not a precision touchpad with usable coordinates.</summary>
    public static TouchpadDevice? TryOpen(nint handle)
    {
        uint size = 0;
        GetRawInputDeviceInfo(handle, RIDI_PREPARSEDDATA, 0, ref size);
        if (size == 0) return null;
        var pp = Marshal.AllocHGlobal((int)size);
        TouchpadDevice? device = null;
        try
        {
            if (GetRawInputDeviceInfo(handle, RIDI_PREPARSEDDATA, pp, ref size) == uint.MaxValue) return null;
            if (HidP_GetCaps(pp, out var caps) != HIDP_STATUS_SUCCESS || caps.UsagePage != PageDigitizer || caps.Usage != UsageTouchpad) return null;
            var n = caps.NumberInputValueCaps;
            var values = new HIDP_VALUE_CAPS[n];
            if (HidP_GetValueCaps(0, values, ref n, pp) != HIDP_STATUS_SUCCESS) return null;

            var xs = values.Where(v => v.UsagePage == PageGeneric && v.UsageMin == UsageX && v.LinkCollection != 0).ToArray();
            var ys = values.Where(v => v.UsagePage == PageGeneric && v.UsageMin == UsageY && v.LinkCollection != 0).ToArray();
            if (xs.Length == 0 || ys.Length == 0) return null;

            double? w = PhysicalMm(xs[0]), h = PhysicalMm(ys[0]);
            var known = w is > 20 and < 400 && h is > 15 and < 300;
            var pad = known ? new SurfaceSize(w!.Value, h!.Value) : new SurfaceSize(105, 65);
            var fingers = xs.Select(v => v.LinkCollection).Distinct().Order().ToArray();
            var (vid, pid) = Ids(handle);
            var info = new TouchpadInfo(Name(handle), vid, pid, fingers.Length, pad, known, xs[0].LogicalMax, ys[0].LogicalMax);
            return device = new TouchpadDevice(pp, info, fingers, xs[0], ys[0]);
        }
        finally { if (device is null) Marshal.FreeHGlobal(pp); }
    }

    public TouchFrame? Read(nint report, uint length, long timeMs)
    {
        if (HidP_GetUsageValue(0, PageDigitizer, 0, UsageContactCount, out var count, _preparsed, report, length) != HIDP_STATUS_SUCCESS) return null;
        var contacts = new List<Contact>(_fingers.Length);
        foreach (var link in _fingers)
        {
            if (HidP_GetUsageValue(0, PageDigitizer, link, UsageContactId, out var id, _preparsed, report, length) != HIDP_STATUS_SUCCESS ||
                HidP_GetUsageValue(0, PageGeneric, link, UsageX, out var x, _preparsed, report, length) != HIDP_STATUS_SUCCESS ||
                HidP_GetUsageValue(0, PageGeneric, link, UsageY, out var y, _preparsed, report, length) != HIDP_STATUS_SUCCESS) continue;
            var n = (uint)_usages.Length;
            bool tip = false, confident = false;
            if (HidP_GetUsages(0, PageDigitizer, link, _usages, ref n, _preparsed, report, length) == HIDP_STATUS_SUCCESS)
                for (var i = 0; i < n; i++) { tip |= _usages[i] == UsageTip; confident |= _usages[i] == UsageConfidence; }
            contacts.Add(new Contact((int)id, Scale(x, _x, Info.Size.WidthMm), Scale(y, _y, Info.Size.HeightMm), tip, confident));
        }
        var b = (uint)_usages.Length;
        var button = HidP_GetUsages(0, PageButton, 0, _usages, ref b, _preparsed, report, length) == HIDP_STATUS_SUCCESS && b > 0;
        return _assembler.Add((int)count, contacts, button, timeMs);
    }

    private static double Scale(uint raw, HIDP_VALUE_CAPS cap, double mm) =>
        ((int)raw - cap.LogicalMin) / (double)Math.Max(1, cap.LogicalMax - cap.LogicalMin) * mm;

    private static double? PhysicalMm(HIDP_VALUE_CAPS v)
    {
        var exponent = (int)(v.UnitsExp & 0xF);
        if (exponent > 7) exponent -= 16;                       // HID stores the exponent as a signed nibble
        double? unit = v.Units switch { 0x11 => 10, 0x13 => 25.4, _ => null };
        return unit * (v.PhysicalMax - v.PhysicalMin) * Math.Pow(10, exponent);
    }

    private static string Name(nint handle)
    {
        uint chars = 0;
        GetRawInputDeviceInfo(handle, RIDI_DEVICENAME, 0, ref chars);
        var p = Marshal.AllocHGlobal((int)chars * 2 + 2);
        try { GetRawInputDeviceInfo(handle, RIDI_DEVICENAME, p, ref chars); return Marshal.PtrToStringUni(p) ?? ""; }
        finally { Marshal.FreeHGlobal(p); }
    }

    private static (uint, uint) Ids(nint handle)
    {
        var info = new RID_DEVICE_INFO_HID { Size = 32 };
        uint size = 32;
        return GetRawInputDeviceInfo(handle, RIDI_DEVICEINFO, ref info, ref size) == uint.MaxValue ? (0, 0) : (info.VendorId, info.ProductId);
    }

    public void Dispose() => Marshal.FreeHGlobal(_preparsed);
}
