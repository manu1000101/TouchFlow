using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using TouchFlow.Core;

namespace TouchFlow.SystemControls;

public sealed class WindowsShell(ILog log) : IShell
{
    public void OpenUri(string uri)
    {
        try { using var _ = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception ex) { log.Error($"Could not open {uri}", ex); }
    }

    /// <summary>Sends a key combination to the foreground window. Windows blocks this for apps running as administrator.</summary>
    public bool SendShortcut(string text)
    {
        if (!Shortcut.TryParse(text, out var s)) { log.Warn("Ignored a shortcut that could not be parsed"); return false; }
        var wanted = new List<ushort>();
        if (s.Modifiers.HasFlag(ShortcutModifiers.Ctrl)) wanted.Add(0x11);
        if (s.Modifiers.HasFlag(ShortcutModifiers.Shift)) wanted.Add(0x10);
        if (s.Modifiers.HasFlag(ShortcutModifiers.Alt)) wanted.Add(0x12);
        if (s.Modifiers.HasFlag(ShortcutModifiers.Win)) wanted.Add(0x5B);

        // Keys held to activate a gesture must not leak into the shortcut.
        var held = new ushort[] { 0x11, 0x10, 0x12, 0x5B }.Where(k => GetAsyncKeyState(k) < 0).ToArray();
        var input = new List<INPUT>();
        foreach (var k in held.Except(wanted)) input.Add(Key(k, true));
        var press = wanted.Except(held).ToArray();
        foreach (var k in press) input.Add(Key(k, false));
        input.Add(Key(s.Key, false));
        input.Add(Key(s.Key, true));
        foreach (var k in press.Reverse()) input.Add(Key(k, true));

        var sent = SendInput((uint)input.Count, [.. input], Marshal.SizeOf<INPUT>());
        if (sent != input.Count) log.Warn($"SendInput sent {sent}/{input.Count} events ({Marshal.GetLastWin32Error()})");
        return sent == input.Count;
    }

    private static INPUT Key(ushort vk, bool up)
    {
        var extended = vk is >= 0x21 and <= 0x28 or 0x2D or 0x2E or 0x5B or >= 0xA6 and <= 0xB7;
        return new INPUT { Type = 1, Vk = vk, Flags = (up ? 2u : 0) | (extended ? 1u : 0) };
    }

    // Keyboard view of INPUT, padded to the size of the union on 64-bit Windows.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Vk;
        [FieldOffset(12)] public uint Flags;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] input, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
}

/// <summary>"Start with Windows" through the per-user Run key, so no administrator rights are needed.</summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "TouchFlow";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Name) is string;
    }

    public static void Set(bool enabled, string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(Name, $"\"{exePath}\" --background");
        else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}
