using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using TouchFlow.Core;

namespace TouchFlow.AppSwitcher;

/// <summary>Keeps one stable order while the user steps through windows, even though each switch reshuffles the z-order.</summary>
public sealed class SwitchRing(TimeSpan sessionLength)
{
    private List<nint> _order = [];
    private int _index;
    private DateTime _last;

    public nint? Step(IReadOnlyList<nint> zOrder, int direction, DateTime now)
    {
        if (zOrder.Count == 0) return null;
        // The foreground window is where the last step left it unless the user switched some other way.
        var continuing = now - _last < sessionLength && _order.Count > 0 && zOrder[0] == _order[_index]
                         && _order.Count == zOrder.Count && !_order.Except(zOrder).Any();
        if (!continuing) { _order = [.. zOrder]; _index = 0; }
        _last = now;
        if (_order.Count < 2) return null;
        _index = ((_index + direction) % _order.Count + _order.Count) % _order.Count;
        return _order[_index];
    }
}

public sealed class WindowSwitcher(ILog log) : IAppSwitcher
{
    private readonly SwitchRing _ring = new(TimeSpan.FromSeconds(5));

    public IReadOnlyList<AppWindow> GetWindows()
    {
        var handles = new List<nint>();
        EnumWindows((h, _) => { if (IsAppWindow(h)) handles.Add(h); return true; }, 0);
        return handles.Select(Describe).OfType<AppWindow>().Where(w => w.ProcessId != Environment.ProcessId).ToArray();
    }

    public AppWindow? Cycle(int direction)
    {
        var windows = GetWindows();
        // Minimized windows sit at the bottom of the z-order and stay reachable through the switcher panel.
        var open = windows.Where(w => !IsIconic(w.Handle)).ToArray();
        if (open.Length == 0) return null;
        var handles = open.Select(w => w.Handle).ToList();
        var target = _ring.Step(handles, direction, DateTime.UtcNow);
        if (open.Length == 1 && GetForegroundWindow() != open[0].Handle) target = open[0].Handle;
        var window = open.FirstOrDefault(w => w.Handle == target);
        return window != null && Activate(window) ? window : null;
    }

    public bool Activate(AppWindow window)
    {
        var h = window.Handle;
        if (!IsWindow(h)) return false;
        if (IsIconic(h)) ShowWindowAsync(h, 9 /* SW_RESTORE */);
        if (GetForegroundWindow() == h) return true;

        // Windows only lets the process that handled the latest input change the foreground window.
        // An empty mouse input satisfies that rule without having any visible effect.
        var input = new INPUT[1];
        SendInput(1, input, Marshal.SizeOf<INPUT>());
        SetForegroundWindow(h);
        for (var i = 0; i < 10; i++)
        {
            if (GetForegroundWindow() == h) return true;
            Thread.Sleep(15);
        }
        SwitchToThisWindow(h, true);
        Thread.Sleep(50);
        if (GetForegroundWindow() == h) return true;
        log.Warn("Windows refused to change the active window");
        return false;
    }

    private static bool IsAppWindow(nint h)
    {
        if (!IsWindowVisible(h) || GetWindowTextLengthW(h) == 0) return false;
        var ex = (long)GetWindowLongPtrW(h, -20);
        const long tool = 0x80, app = 0x40000, noActivate = 0x08000000;
        if ((ex & tool) != 0 || (ex & noActivate) != 0 && (ex & app) == 0) return false;
        if (GetWindow(h, 4 /* GW_OWNER */) != 0 && (ex & app) == 0) return false;
        // Suspended store apps and windows on other virtual desktops are "cloaked".
        return DwmGetWindowAttribute(h, 14, out var cloaked, 4) != 0 || cloaked == 0;
    }

    private static AppWindow? Describe(nint h)
    {
        var title = new StringBuilder(512);
        GetWindowTextW(h, title, title.Capacity);
        var (pid, path) = ForegroundWatcher.ProcessOf(h);
        if (path is null) return new(h, pid, "", title.ToString(), title.ToString(), null);
        var process = Path.GetFileNameWithoutExtension(path);
        if (process.Equals("explorer", StringComparison.OrdinalIgnoreCase) && title.ToString() == "Program Manager") return null;
        return new(h, pid, process.ToLowerInvariant(), AppName(path, process, title.ToString()), title.ToString(), path);
    }

    private static readonly Dictionary<string, string> Names = [];
    private static string AppName(string path, string process, string title)
    {
        if (process.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) return title;
        lock (Names)
        {
            if (Names.TryGetValue(path, out var name)) return name;
            try { name = FileVersionInfo.GetVersionInfo(path).FileDescription; } catch (Exception) { /* protected folder */ }
            return Names[path] = string.IsNullOrWhiteSpace(name) ? process : name.Trim();
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)] private struct INPUT { [FieldOffset(0)] public uint Type; }
    private delegate bool EnumProc(nint h, nint l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, nint l);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(nint h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint h, StringBuilder s, int max);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint h, uint cmd);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint h, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern void SwitchToThisWindow(nint h, bool alt);
    [DllImport("user32.dll")] private static extern uint SendInput(uint n, INPUT[] input, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint h, int attribute, out int value, int size);
}

/// <summary>Event-driven notification of the active app. Create it on a thread that pumps messages.</summary>
public sealed class ForegroundWatcher : IDisposable
{
    private readonly WinEventProc _proc;
    private readonly nint _hook;
    private volatile string? _process;

    /// <summary>Lower-case process name without extension.</summary>
    public string? ProcessName => _process;
    public event Action<string?>? Changed;

    public ForegroundWatcher()
    {
        _proc = (_, _, h, _, _, _, _) => Update(h);
        _hook = SetWinEventHook(3, 3 /* EVENT_SYSTEM_FOREGROUND */, 0, _proc, 0, 0, 0);
        Update(GetForegroundWindow());
    }

    private void Update(nint h)
    {
        var (pid, path) = ProcessOf(h);
        // Our own dashboard must not change which profile is active.
        if (h == 0 || pid == Environment.ProcessId) return;
        var name = path is null ? null : Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        if (name == _process) return;
        _process = name;
        Changed?.Invoke(name);
    }

    internal static (int Pid, string? Path) ProcessOf(nint h)
    {
        GetWindowThreadProcessId(h, out var pid);
        var path = PathOf(pid);
        if (path != null && path.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            // Store apps live inside a frame owned by another process.
            uint inner = 0;
            EnumChildWindows(h, (c, _) => { GetWindowThreadProcessId(c, out var p); if (p == pid) return true; inner = p; return false; }, 0);
            if (inner != 0 && PathOf(inner) is { } real) return ((int)inner, real);
        }
        return ((int)pid, path);
    }

    private static string? PathOf(uint pid)
    {
        var p = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (p == 0) return null;
        try
        {
            var sb = new StringBuilder(1024);
            var n = sb.Capacity;
            return QueryFullProcessImageNameW(p, 0, sb, ref n) ? sb.ToString() : null;
        }
        finally { CloseHandle(p); }
    }

    public void Dispose() => UnhookWinEvent(_hook);

    private delegate void WinEventProc(nint hook, uint ev, nint hwnd, int obj, int child, uint thread, uint time);
    private delegate bool EnumProc(nint h, nint l);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint h, EnumProc proc, nint l);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(nint p, uint flags, StringBuilder path, ref int size);
}
