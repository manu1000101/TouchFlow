using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using TouchFlow.Core;

namespace TouchFlow.UI;

/// <summary>Global shortcuts through RegisterHotKey, so TouchFlow never sees any other keystroke.</summary>
internal sealed class HotkeyManager : IDisposable
{
    private readonly HwndSource _window = new(new HwndSourceParameters("TouchFlow.Hotkeys") { ParentWindow = -3, WindowStyle = 0 });
    private readonly Dictionary<int, Action> _actions = [];
    private readonly ILog _log;
    private string _current = "";
    private List<string> _failed = [];

    public HotkeyManager(ILog log) { _log = log; _window.AddHook(Hook); }

    /// <summary>Replaces all shortcuts and returns the ones Windows refused.</summary>
    public List<string> Register(IReadOnlyList<(string Keys, Action Action)> map)
    {
        var signature = string.Join("|", map.Select(m => m.Keys));
        if (signature == _current) return _failed;
        Clear();
        _current = signature;
        _failed = [];
        foreach (var (keys, action) in map)
        {
            var id = _actions.Count + 1;
            const uint noRepeat = 0x4000;
            var repeat = keys.EndsWith("Up") || keys.EndsWith("Down") ? 0 : noRepeat;
            if (Shortcut.TryParse(keys, out var s) && s.Modifiers != 0 && RegisterHotKey(_window.Handle, id, (uint)s.Modifiers | repeat, s.Key))
                _actions[id] = action;
            else if (!string.IsNullOrWhiteSpace(keys)) { _failed.Add(keys); _log.Warn($"Shortcut {keys} could not be registered"); }
        }
        return _failed;
    }

    private nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 0x0312 && _actions.TryGetValue((int)wParam, out var action)) { action(); handled = true; }
        return 0;
    }

    private void Clear()
    {
        foreach (var id in _actions.Keys) UnregisterHotKey(_window.Handle, id);
        _actions.Clear();
    }

    public void Dispose() { Clear(); _window.Dispose(); }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
}

internal static class ThemeManager
{
    private static AppTheme? _applied;

    public static bool IsLight(AppTheme t) => t == AppTheme.Light || t == AppTheme.System &&
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is 1;

    public static void Apply(AppTheme theme)
    {
        if (_applied == theme) return;
        _applied = theme;
        var uri = new Uri($"Themes/{(IsLight(theme) ? "Light" : "Midnight")}.xaml", UriKind.Relative);
        // Slot 0 holds the colours; the control styles after it refer to them dynamically.
        System.Windows.Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = uri };
    }
}

/// <summary>A soft click generated in memory.</summary>
internal static class Tick
{
    private static readonly SoundPlayer Player = Create();

    public static void Play() => Player.Play();

    private static SoundPlayer Create()
    {
        const int rate = 44100, samples = rate * 35 / 1000;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + samples * 2); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(samples * 2);
        for (var i = 0; i < samples; i++)
        {
            var t = i / (double)rate;
            w.Write((short)(Math.Sin(2 * Math.PI * 1300 * t) * Math.Exp(-t * 160) * 5000));
        }
        ms.Position = 0;
        var p = new SoundPlayer(ms);
        p.Load();
        return p;
    }
}

internal sealed class TrayIcon : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly AppHost _host;

    public TrayIcon(AppHost host, Action<string?> open, Action exit)
    {
        _host = host;
        using var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/TouchFlow.ico"))!.Stream;
        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize),
            Visible = true,
            ContextMenuStrip = new System.Windows.Forms.ContextMenuStrip()
        };
        _icon.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) open(null); };
        _icon.ContextMenuStrip.Opening += (_, e) =>
        {
            var menu = _icon.ContextMenuStrip.Items;
            menu.Clear();
            menu.Add(L.T("Open dashboard"), null, (_, _) => open(null));
            menu.Add(new System.Windows.Forms.ToolStripMenuItem(L.T("Gestures on"), null, (_, _) => host.Enabled = !host.Enabled) { Checked = host.Enabled });
            if (host.IsPaused) menu.Add(L.T("Resume gestures"), null, (_, _) => host.Resume());
            else if (host.Enabled) menu.Add(L.T("Pause for 10 minutes"), null, (_, _) => host.PauseFor(TimeSpan.FromMinutes(10)));
            menu.Add(L.T("Settings"), null, (_, _) => open("settings"));
            menu.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Add(L.T("Exit TouchFlow"), null, (_, _) => exit());
            e.Cancel = false;
        };
        host.PropertyChanged += (_, _) => Update();
        Update();
    }

    private void Update() => _icon.Text = "TouchFlow: " + L.T(
        !_host.Enabled ? "off" : _host.IsPaused ? "paused" : _host.Status == GestureEngine.EngineStatus.NoTouchpad ? "no compatible trackpad" : "on");

    public void Dispose() { _icon.Visible = false; _icon.Dispose(); }
}
