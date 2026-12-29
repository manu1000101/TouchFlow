namespace TouchFlow.Core;

[Flags]
public enum ShortcutModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

/// <summary>A parsed key combination such as "Ctrl+Alt+T".</summary>
public readonly record struct Shortcut(ShortcutModifiers Modifiers, ushort Key)
{
    private static readonly Dictionary<string, ushort> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Tab"] = 0x09, ["Enter"] = 0x0D, ["Esc"] = 0x1B, ["Space"] = 0x20, ["PageUp"] = 0x21, ["PageDown"] = 0x22,
        ["End"] = 0x23, ["Home"] = 0x24, ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28,
        ["Insert"] = 0x2D, ["Delete"] = 0x2E, ["Backspace"] = 0x08, ["PlayPause"] = 0xB3, ["NextTrack"] = 0xB0, ["PreviousTrack"] = 0xB1,
    };

    public static bool TryParse(string? text, out Shortcut shortcut)
    {
        shortcut = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var mods = ShortcutModifiers.None;
        ushort key = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= ShortcutModifiers.Ctrl; continue;
                case "alt": mods |= ShortcutModifiers.Alt; continue;
                case "shift": mods |= ShortcutModifiers.Shift; continue;
                case "win" or "windows": mods |= ShortcutModifiers.Win; continue;
            }
            if (key != 0) return false;
            if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0])) key = char.ToUpperInvariant(part[0]);
            else if (Named.TryGetValue(part, out var vk)) key = vk;
            else if ((part[0] is 'F' or 'f') && int.TryParse(part[1..], out var f) && f is >= 1 and <= 24) key = (ushort)(0x6F + f);
            else return false;
        }
        shortcut = new(mods, key);
        return key != 0;
    }
}
