namespace TouchFlow.Core;

public enum Zone { Left, Right, Top, Bottom }

public enum GestureKind
{
    SwipeUp, SwipeDown, SwipeLeft, SwipeRight,
    FastSwipeLeft, FastSwipeRight,
    TwoFingerTap, LongPress,
    CircleClockwise, CircleCounterClockwise
}

public enum GesturePhase { Began, Changed, Ended, Cancelled }

public enum TouchAction
{
    None,
    VolumeUp, VolumeDown, ToggleMute, OpenAudioSettings,
    BrightnessUp, BrightnessDown, ToggleBrightnessOverlay, OpenDisplaySettings,
    SeekBack, SeekForward, SeekBackLong, SeekForwardLong, PlayPause, ContinuousSeek, PreviousTrack, NextTrack,
    PreviousApp, NextApp, ShowSwitcher, ShowAllApps, TaskView, ShowDesktop,
    CustomShortcut
}

/// <summary>One finger, in millimetres from the top-left corner of the trackpad.</summary>
public readonly record struct Contact(int Id, double X, double Y, bool Tip = true, bool Confident = true);

/// <summary>Every finger on the pad at one instant.</summary>
public sealed record TouchFrame(long TimeMs, IReadOnlyList<Contact> Contacts, bool ButtonDown = false);

public readonly record struct SurfaceSize(double WidthMm, double HeightMm);

/// <summary>
/// Output of the recognizer. For swipes Delta/Total are millimetres (positive = up or right);
/// for circles they are degrees (positive = clockwise).
/// </summary>
public sealed record GestureSignal(
    Zone Zone, GestureKind Kind, GesturePhase Phase,
    double Delta = 0, double Total = 0, double SpeedMmPerSec = 0, long DurationMs = 0);

public sealed class GestureBinding
{
    public TouchAction Action { get; set; }
    /// <summary>Only used with <see cref="TouchAction.CustomShortcut"/>, for example "Ctrl+Shift+Tab".</summary>
    public string? Shortcut { get; set; }

    public GestureBinding() { }
    public GestureBinding(TouchAction action, string? shortcut = null) { Action = action; Shortcut = shortcut; }
}

public sealed class ZoneSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Strip thickness as a fraction of the pad's width (left/right) or height (top/bottom).</summary>
    public double Size { get; set; } = 0.14;
    public double Sensitivity { get; set; } = 1.0;
}

public enum ActivationMode { EdgeStrips, HoldModifier }

public sealed class GestureSettings
{
    public ActivationMode Activation { get; set; } = ActivationMode.EdgeStrips;
    public ZoneSettings Left { get; set; } = new();
    public ZoneSettings Right { get; set; } = new();
    public ZoneSettings Top { get; set; } = new() { Size = 0.18 };
    public ZoneSettings Bottom { get; set; } = new() { Size = 0.18 };
    public double SwipeDistanceMm { get; set; } = 7;
    public double FastSwipeSpeed { get; set; } = 220;
    public int LongPressMs { get; set; } = 700;
    public int TapMaxMs { get; set; } = 250;
    public int CooldownMs { get; set; } = 150;

    public ZoneSettings this[Zone z] => z switch
    {
        Zone.Left => Left, Zone.Right => Right, Zone.Top => Top, _ => Bottom
    };
}

public enum OverlayPosition { TopLeft, TopCenter, TopRight, MiddleLeft, MiddleRight, BottomLeft, BottomCenter, BottomRight }
public enum AppTheme { System, Midnight, Light }

public sealed class AppSettings
{
    public bool Enabled { get; set; } = true;
    public GestureSettings Gestures { get; set; } = new();
    public int SeekSeconds { get; set; } = 10;
    public int FastSeekSeconds { get; set; } = 30;
    public bool ControlExternalMonitors { get; set; }
    public bool LaunchAtStartup { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public string ToggleHotkey { get; set; } = "Ctrl+Alt+T";
    public bool FallbackHotkeys { get; set; }
    public bool GestureSounds { get; set; }
    public bool VisualFeedback { get; set; } = true;
    public OverlayPosition OverlayPosition { get; set; } = OverlayPosition.BottomCenter;
    public int OverlayMs { get; set; } = 1500;
    public string Language { get; set; } = "en";
    public AppTheme Theme { get; set; } = AppTheme.Midnight;
}

public sealed class AppProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    /// <summary>Executable names without extension, lower case.</summary>
    public List<string> Apps { get; set; } = [];
    public bool GesturesEnabled { get; set; } = true;
    /// <summary>Keyed "Zone.Gesture". Anything missing falls back to the default profile.</summary>
    public Dictionary<string, GestureBinding> Bindings { get; set; } = [];

    public static string Key(Zone z, GestureKind k) => $"{z}.{k}";
}

public sealed record MediaSnapshot(string App, string Title, bool IsPlaying, bool CanSeek, TimeSpan Position, TimeSpan Duration);
public sealed record MediaResult(bool Ok, string Message, MediaSnapshot? Snapshot = null);
public sealed record AppWindow(nint Handle, int ProcessId, string ProcessName, string AppName, string Title, string? ExePath);
public sealed record MonitorBrightness(string Name, bool IsInternal, bool Supported, int Percent);
