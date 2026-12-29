using System.Runtime.InteropServices;
using TouchFlow.Core;
using static TouchFlow.GestureEngine.Native;

namespace TouchFlow.GestureEngine;

public enum EngineStatus { Stopped, Running, NoTouchpad, Failed }

/// <summary>
/// Owns the input thread. Precision touchpad reports arrive through the Raw Input API; Windows keeps handling
/// pointer movement, clicks and scrolling itself. While a zone gesture is in progress a short-lived mouse hook
/// keeps the pointer still. When disabled, neither raw input nor the hook is registered.
/// </summary>
public sealed class TouchpadEngine(ILog log) : IDisposable
{
    private const uint MsgApply = WM_APP + 1, MsgStop = WM_APP + 2;
    private const nint TimerId = 1;
    private const int StaleMs = 300;

    private readonly Dictionary<nint, TouchpadDevice?> _devices = [];
    private Thread? _thread;
    private nint _hwnd, _hook;
    private WndProc? _wndProc;                   // kept alive for native code
    private HookProc? _hookProc;
    private GestureRecognizer? _recognizer;
    private nint _recognizerDevice;
    private volatile GestureSettings _settings = new();
    private volatile IGesturePolicy? _policy;
    private volatile bool _enabled;
    private bool _registered, _wasHolding, _swallowedRightDown, _touching;
    private long _lastFrame;
    private POINT _cursorAtLanding;
    private nint _buffer;
    private uint _bufferSize;
    private long _frames;
    private int _maxFingers;

    public event Action<GestureSignal>? Signal;
    /// <summary>Raised on the input thread for each frame, with the zone being tracked, if any.</summary>
    public event Action<TouchFrame, Zone?>? Frame;
    public event Action? StatusChanged;

    public EngineStatus Status { get; private set; } = EngineStatus.Stopped;
    public IReadOnlyList<TouchpadInfo> Touchpads { get; private set; } = [];
    public long FramesReceived => Interlocked.Read(ref _frames);
    public int MaxFingersSeen => _maxFingers;

    public static IReadOnlyList<TouchpadInfo> Detect()
    {
        var found = new List<TouchpadInfo>();
        foreach (var h in TouchpadDevice.FindHandles())
            if (TouchpadDevice.TryOpen(h) is { } d) { found.Add(d.Info); d.Dispose(); }
        return found;
    }

    public void Start(GestureSettings settings, IGesturePolicy policy, bool enabled)
    {
        (_settings, _policy, _enabled) = (settings, policy, enabled);
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { Name = "TouchFlow.Input", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        ready.Wait(5000);
    }

    /// <summary>Thread-safe; takes effect on the input thread.</summary>
    public void Configure(GestureSettings settings, IGesturePolicy policy, bool enabled)
    {
        (_settings, _policy, _enabled) = (settings, policy, enabled);
        if (_hwnd != 0) PostMessageW(_hwnd, MsgApply, 0, 0);
    }

    private void Run(ManualResetEventSlim ready)
    {
        const string cls = "TouchFlow.InputWindow";
        var instance = GetModuleHandleW(null);
        try
        {
            _wndProc = WindowProc;
            _hookProc = MouseHook;
            var wc = new WNDCLASS { WndProc = Marshal.GetFunctionPointerForDelegate(_wndProc), Instance = instance, ClassName = cls };
            RegisterClassW(ref wc);
            _hwnd = CreateWindowExW(0, cls, null, 0, 0, 0, 0, 0, -3 /* HWND_MESSAGE */, 0, instance, 0);
            if (_hwnd == 0) throw new InvalidOperationException($"CreateWindowEx failed ({Marshal.GetLastWin32Error()})");
            Apply();
        }
        catch (Exception ex)
        {
            log.Error("Gesture engine could not start", ex);
            SetStatus(EngineStatus.Failed);
            return;
        }
        finally { ready.Set(); }

        while (GetMessageW(out var msg, 0, 0, 0) > 0) DispatchMessageW(ref msg);

        Unhook();
        Register(false);
        DestroyWindow(_hwnd);
        _hwnd = 0;
        UnregisterClassW(cls, instance);
        CloseDevices();
        if (_buffer != 0) Marshal.FreeHGlobal(_buffer);
        (_buffer, _bufferSize) = (0, 0);
    }

    private nint WindowProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        // An exception must never cross back into native code.
        try
        {
            switch (msg)
            {
                case WM_INPUT: OnInput(lParam); break;
                case WM_INPUT_DEVICE_CHANGE: CloseDevices(); ScanDevices(); break;
                case WM_TIMER: OnTimer(); break;
                case MsgApply: Apply(); break;
                case MsgStop: PostQuitMessage(0); return 0;
            }
        }
        catch (Exception ex) { log.Error("Input processing failed", ex); }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void Apply()
    {
        if (_recognizer != null)
        {
            _recognizer.Settings = _settings;
            _recognizer.Policy = _policy!;
        }
        var wasRegistered = _registered;
        if (Register(_enabled) && !wasRegistered) ScanDevices();
        if (!_enabled) { Unhook(); DropRecognizer(); SetStatus(EngineStatus.Stopped); }
    }

    private bool Register(bool on)
    {
        if (on == _registered) return on;
        var d = new RAWINPUTDEVICE { UsagePage = 0x0D, Usage = 0x05, Flags = on ? RIDEV_INPUTSINK | RIDEV_DEVNOTIFY : RIDEV_REMOVE, Target = on ? _hwnd : 0 };
        if (!RegisterRawInputDevices([d], 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
        {
            log.Error($"RegisterRawInputDevices failed ({Marshal.GetLastWin32Error()})");
            if (on) SetStatus(EngineStatus.Failed);
            return false;
        }
        _registered = on;
        return on;
    }

    private void ScanDevices()
    {
        foreach (var h in TouchpadDevice.FindHandles()) _ = Device(h);
        var before = Touchpads;
        Touchpads = _devices.Values.OfType<TouchpadDevice>().Select(d => d.Info).ToArray();
        SetStatus(Touchpads.Count > 0 ? EngineStatus.Running : EngineStatus.NoTouchpad);
        foreach (var t in Touchpads.Except(before))
            log.Info($"Touchpad VID {t.VendorId:X4} PID {t.ProductId:X4}: {t.MaxContactsPerReport} fingers, {t.Size.WidthMm:0}x{t.Size.HeightMm:0} mm");
    }

    private TouchpadDevice? Device(nint handle)
    {
        if (!_devices.TryGetValue(handle, out var d)) _devices[handle] = d = TouchpadDevice.TryOpen(handle);
        return d;
    }

    private void CloseDevices()
    {
        foreach (var d in _devices.Values) d?.Dispose();
        _devices.Clear();
        DropRecognizer();
    }

    private void DropRecognizer()
    {
        _recognizer?.Reset();
        _recognizer = null;
        _recognizerDevice = 0;
        _wasHolding = _touching = false;
    }

    private void OnInput(nint handle)
    {
        var headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        GetRawInputData(handle, RID_INPUT, 0, ref size, headerSize);
        if (size == 0) return;
        if (size > _bufferSize)
        {
            if (_buffer != 0) Marshal.FreeHGlobal(_buffer);
            _buffer = Marshal.AllocHGlobal((int)size);
            _bufferSize = size;
        }
        if (GetRawInputData(handle, RID_INPUT, _buffer, ref size, headerSize) == uint.MaxValue) return;
        var header = Marshal.PtrToStructure<RAWINPUTHEADER>(_buffer);
        if (header.Type != 2 || Device(header.Device) is not { } device) return;

        var body = _buffer + (int)headerSize;
        var reportSize = Marshal.ReadInt32(body);
        var reports = Marshal.ReadInt32(body, 4);
        for (var i = 0; i < reports; i++)
            if (device.Read(body + 8 + i * reportSize, (uint)reportSize, Now) is { } frame)
                OnFrame(header.Device, device, frame);
    }

    private void OnFrame(nint handle, TouchpadDevice device, TouchFrame frame)
    {
        if (!_enabled || _policy is not { } policy) return;
        if (_recognizer is null || _recognizerDevice != handle)
        {
            _recognizer?.Reset();
            _recognizer = new GestureRecognizer(device.Info.Size, _settings, policy);
            _recognizer.Signal += s => Signal?.Invoke(s);
            _recognizerDevice = handle;
        }

        Interlocked.Increment(ref _frames);
        _lastFrame = frame.TimeMs;
        var down = frame.Contacts.Count(c => c.Tip);
        _maxFingers = Math.Max(_maxFingers, down);

        if (down > 0 && !_touching)
        {
            _touching = true;
            GetCursorPos(out _cursorAtLanding);
            _suppressed = _settings.Activation == ActivationMode.HoldModifier && !ModifierHeld();
            if (!_suppressed && frame.Contacts.Any(c => c.Tip && _recognizer.ZoneAt(c.X, c.Y) != null)) Hook();
            SetTimer(_hwnd, TimerId, 50, 0);
        }

        if (!_suppressed) _recognizer.Process(frame);
        if (_recognizer.HoldsPointer && !_wasHolding) SetCursorPos(_cursorAtLanding.X, _cursorAtLanding.Y);
        _wasHolding = _recognizer.HoldsPointer;
        // The second finger of a tap may be the one that lands in the zone.
        if (_recognizer.ClaimsRightClick(frame.TimeMs)) Hook();

        if (down == 0) _touching = false;
        Frame?.Invoke(frame, _recognizer.ActiveZone);
    }

    private bool _suppressed;                    // this touch started without the required modifier keys

    /// <summary>Millisecond clock. TickCount64 only advances every 15 ms, too coarse for swipe speed.</summary>
    private static long Now => System.Diagnostics.Stopwatch.GetTimestamp() * 1000 / System.Diagnostics.Stopwatch.Frequency;

    private static bool ModifierHeld() => GetAsyncKeyState(0x11) < 0 && GetAsyncKeyState(0x12) < 0;   // Ctrl+Alt

    private void OnTimer()
    {
        var now = Now;
        if (_touching && !_suppressed && _recognizer != null)
        {
            _recognizer.Tick(now);
            if (_recognizer.HoldsPointer && !_wasHolding) { SetCursorPos(_cursorAtLanding.X, _cursorAtLanding.Y); _wasHolding = true; }
        }
        if (!_touching && now - _lastFrame > 450)
        {
            Unhook();
            KillTimer(_hwnd, TimerId);
        }
        else if (_touching && now - _lastFrame > 5000)
        {
            // The pad went away mid-touch (sleep, driver reset). Never leave a gesture hanging.
            _recognizer?.Reset();
            _touching = _wasHolding = false;
        }
    }

    private void Hook()
    {
        if (_hook != 0) return;
        _hook = SetWindowsHookExW(WH_MOUSE_LL, _hookProc!, GetModuleHandleW(null), 0);
        if (_hook == 0) log.Warn($"Mouse hook unavailable ({Marshal.GetLastWin32Error()}); the pointer will move during gestures");
    }

    private void Unhook()
    {
        if (_hook != 0) UnhookWindowsHookEx(_hook);
        _hook = 0;
        _swallowedRightDown = false;
    }

    private nint MouseHook(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && _recognizer is { } r)
        {
            var now = Now;
            switch ((int)wParam)
            {
                // Once reports stop, let other mice through.
                case 0x0200 when r.HoldsPointer && now - _lastFrame < StaleMs: return 1;
                case 0x0204 when r.ClaimsRightClick(now): _swallowedRightDown = true; return 1;
                case 0x0205 when _swallowedRightDown: _swallowedRightDown = false; return 1;
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private void SetStatus(EngineStatus s)
    {
        if (Status == s) return;
        Status = s;
        StatusChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_hwnd != 0) PostMessageW(_hwnd, MsgStop, 0, 0);
        _thread?.Join(2000);
        _thread = null;
    }
}
