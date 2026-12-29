using System.Management;
using System.Runtime.InteropServices;
using TouchFlow.Core;

namespace TouchFlow.SystemControls;

/// <summary>
/// Internal panels use WMI (WmiMonitorBrightness). External monitors use DDC/CI through dxva2, which only
/// works when the monitor, cable and dock all pass it through, so each monitor is probed separately.
/// </summary>
public sealed class BrightnessController(ILog log, Func<bool> controlExternal) : IBrightnessController
{
    private readonly Lock _gate = new();
    // The panel ramps, and its reported value can lag a change by half a second.
    private (int Percent, long At) _lastSet = (0, long.MinValue / 2);

    /// <summary>What the hardware reports right now, without the memory of our own last change.</summary>
    public int? ReadHardware() { lock (_gate) return Wmi(); }

    public int? Get()
    {
        lock (_gate)
        {
            if (Environment.TickCount64 - _lastSet.At < 1500) return _lastSet.Percent;
            if (Wmi() is { } p) return p;
            if (!controlExternal()) return null;
            int? result = null;
            ForEachExternal((_, ok, percent, _, _, _) => { if (ok) result ??= percent; });
            return result;
        }
    }

    public bool Set(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        lock (_gate)
        {
            var any = SetWmi(percent);
            if (controlExternal())
                ForEachExternal((handle, ok, _, min, max, _) =>
                {
                    if (ok) any |= SetMonitorBrightness(handle, (uint)(min + (max - min) * percent / 100.0));
                });
            if (any) _lastSet = (percent, Environment.TickCount64);
            return any;
        }
    }

    public IReadOnlyList<MonitorBrightness> GetMonitors()
    {
        lock (_gate)
        {
            var list = new List<MonitorBrightness>();
            if (Wmi() is { } p) list.Add(new("Built-in display", true, true, p));
            ForEachExternal((_, ok, percent, _, _, name) =>
            {
                // The internal panel also shows up here without DDC/CI; WMI already covers it.
                if (ok || list.Count == 0 || !_internalSkipped) list.Add(new(name, false, ok, percent));
            }, skipFirstUnsupported: list.Count > 0);
            return list;
        }
    }

    private bool _internalSkipped;

    private int? Wmi()
    {
        try
        {
            using var search = new ManagementObjectSearcher("root\\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE");
            foreach (var o in search.Get()) using (o) return Convert.ToInt32(o["CurrentBrightness"]);
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { /* no internal panel */ }
        return null;
    }

    private bool SetWmi(int percent)
    {
        try
        {
            var done = false;
            using var search = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE");
            foreach (var o in search.Get().Cast<ManagementObject>())
                using (o) { o.InvokeMethod("WmiSetBrightness", [0u, (byte)percent]); done = true; }
            return done;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            log.Warn($"Built-in display refused a brightness change: {ex.Message}");
            return false;
        }
    }

    private delegate void Visitor(nint handle, bool supported, int percent, uint min, uint max, string name);

    private void ForEachExternal(Visitor visit, bool skipFirstUnsupported = false)
    {
        _internalSkipped = false;
        var monitors = new List<nint>();
        EnumDisplayMonitors(0, 0, (m, _, _, _) => { monitors.Add(m); return true; }, 0);
        foreach (var m in monitors)
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(m, out var n) || n == 0) continue;
            var physical = new PHYSICAL_MONITOR[n];
            if (!GetPhysicalMonitorsFromHMONITOR(m, n, physical)) continue;
            foreach (var p in physical)
            {
                var ok = GetMonitorBrightness(p.Handle, out var min, out var current, out var max) && max > min;
                if (!ok && skipFirstUnsupported && !_internalSkipped) _internalSkipped = true;
                else visit(p.Handle, ok, ok ? (int)Math.Round((current - min) * 100.0 / (max - min)) : 0, min, max, p.Description);
            }
            DestroyPhysicalMonitors(n, physical);
        }
    }

    private delegate bool MonitorProc(nint monitor, nint dc, nint rect, nint data);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR { public nint Handle; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description; }
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorProc proc, nint data);
    [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, out uint count);
    [DllImport("dxva2.dll", CharSet = CharSet.Unicode)] private static extern bool GetPhysicalMonitorsFromHMONITOR(nint monitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll", CharSet = CharSet.Unicode)] private static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(nint monitor, out uint min, out uint current, out uint max);
    [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(nint monitor, uint value);
}
