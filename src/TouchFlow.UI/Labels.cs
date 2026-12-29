using TouchFlow.Core;

namespace TouchFlow.UI;

/// <summary>English names and icons for model values. Callers translate through <see cref="L"/>.</summary>
internal static class Labels
{
    public static string Of(TouchAction a) => a switch
    {
        TouchAction.None => "Do nothing",
        TouchAction.VolumeUp => "Volume up", TouchAction.VolumeDown => "Volume down", TouchAction.ToggleMute => "Mute / unmute",
        TouchAction.OpenAudioSettings => "Open sound settings",
        TouchAction.BrightnessUp => "Brightness up", TouchAction.BrightnessDown => "Brightness down",
        TouchAction.ToggleBrightnessOverlay => "Show / hide brightness", TouchAction.OpenDisplaySettings => "Open display settings",
        TouchAction.SeekBack => "Rewind", TouchAction.SeekForward => "Fast-forward",
        TouchAction.SeekBackLong => "Long rewind", TouchAction.SeekForwardLong => "Long fast-forward",
        TouchAction.PlayPause => "Play / pause", TouchAction.ContinuousSeek => "Slide to seek",
        TouchAction.PreviousTrack => "Previous track", TouchAction.NextTrack => "Next track",
        TouchAction.PreviousApp => "Previous app", TouchAction.NextApp => "Next app",
        TouchAction.ShowSwitcher => "App switcher", TouchAction.ShowAllApps => "Show all apps",
        TouchAction.TaskView => "Task View", TouchAction.ShowDesktop => "Show desktop",
        _ => "Keyboard shortcut…"
    };

    public static string Of(GestureKind k) => k switch
    {
        GestureKind.SwipeUp => "Swipe up", GestureKind.SwipeDown => "Swipe down",
        GestureKind.SwipeLeft => "Swipe left", GestureKind.SwipeRight => "Swipe right",
        GestureKind.FastSwipeLeft => "Fast swipe left", GestureKind.FastSwipeRight => "Fast swipe right",
        GestureKind.TwoFingerTap => "Two-finger tap", GestureKind.LongPress => "Long press",
        GestureKind.CircleClockwise => "Circle clockwise", _ => "Circle counterclockwise"
    };

    public static string Of(Zone z) => z switch { Zone.Left => "Left zone", Zone.Right => "Right zone", Zone.Top => "Top zone", _ => "Bottom zone" };

    public static string GlyphOf(TouchAction a) => a switch
    {
        TouchAction.VolumeUp or TouchAction.VolumeDown or TouchAction.OpenAudioSettings => "\uE995",
        TouchAction.ToggleMute => Glyphs.Mute,
        TouchAction.BrightnessUp or TouchAction.BrightnessDown or TouchAction.ToggleBrightnessOverlay or TouchAction.OpenDisplaySettings => Glyphs.Sun,
        TouchAction.SeekBack or TouchAction.SeekBackLong => Glyphs.Rewind,
        TouchAction.SeekForward or TouchAction.SeekForwardLong or TouchAction.ContinuousSeek => Glyphs.Forward,
        TouchAction.PlayPause => Glyphs.Play, TouchAction.PreviousTrack => Glyphs.Previous, TouchAction.NextTrack => Glyphs.Next,
        TouchAction.CustomShortcut => Glyphs.Keyboard,
        TouchAction.None => "",
        _ => Glyphs.Apps
    };

    /// <summary>Short caption for a zone on the trackpad drawing.</summary>
    public static string Category(TouchAction a) => a switch
    {
        TouchAction.None => "Off",
        <= TouchAction.OpenAudioSettings => "Volume",
        <= TouchAction.OpenDisplaySettings => "Brightness",
        <= TouchAction.NextTrack => "Movie seek",
        <= TouchAction.ShowDesktop => "Apps",
        _ => "Shortcuts"
    };

    /// <summary>Gestures that make physical sense in each zone.</summary>
    public static GestureKind[] KindsFor(Zone z) => z switch
    {
        Zone.Left => [GestureKind.SwipeUp, GestureKind.SwipeDown, GestureKind.SwipeRight, GestureKind.TwoFingerTap, GestureKind.LongPress, GestureKind.CircleClockwise, GestureKind.CircleCounterClockwise],
        Zone.Right => [GestureKind.SwipeUp, GestureKind.SwipeDown, GestureKind.SwipeLeft, GestureKind.TwoFingerTap, GestureKind.LongPress, GestureKind.CircleClockwise, GestureKind.CircleCounterClockwise],
        Zone.Top => [GestureKind.SwipeLeft, GestureKind.SwipeRight, GestureKind.FastSwipeLeft, GestureKind.FastSwipeRight, GestureKind.SwipeDown, GestureKind.TwoFingerTap, GestureKind.LongPress],
        _ => [GestureKind.SwipeLeft, GestureKind.SwipeRight, GestureKind.FastSwipeLeft, GestureKind.FastSwipeRight, GestureKind.SwipeUp, GestureKind.TwoFingerTap, GestureKind.LongPress]
    };
}
