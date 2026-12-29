namespace TouchFlow.Core;

public static class DefaultProfiles
{
    public const string DefaultId = "default";

    public static Dictionary<string, GestureBinding> StandardBindings() => new()
    {
        ["Left.SwipeUp"] = new(TouchAction.VolumeUp),
        ["Left.SwipeDown"] = new(TouchAction.VolumeDown),
        ["Left.TwoFingerTap"] = new(TouchAction.ToggleMute),
        ["Left.CircleClockwise"] = new(TouchAction.VolumeUp),
        ["Left.CircleCounterClockwise"] = new(TouchAction.VolumeDown),
        ["Left.LongPress"] = new(TouchAction.OpenAudioSettings),

        ["Right.SwipeUp"] = new(TouchAction.BrightnessUp),
        ["Right.SwipeDown"] = new(TouchAction.BrightnessDown),
        ["Right.TwoFingerTap"] = new(TouchAction.ToggleBrightnessOverlay),
        ["Right.LongPress"] = new(TouchAction.OpenDisplaySettings),

        ["Top.SwipeLeft"] = new(TouchAction.SeekBack),
        ["Top.SwipeRight"] = new(TouchAction.SeekForward),
        ["Top.FastSwipeLeft"] = new(TouchAction.SeekBackLong),
        ["Top.FastSwipeRight"] = new(TouchAction.SeekForwardLong),
        ["Top.TwoFingerTap"] = new(TouchAction.PlayPause),
        ["Top.LongPress"] = new(TouchAction.ContinuousSeek),

        ["Bottom.SwipeLeft"] = new(TouchAction.PreviousApp),
        ["Bottom.SwipeRight"] = new(TouchAction.NextApp),
        ["Bottom.TwoFingerTap"] = new(TouchAction.ShowSwitcher),
        ["Bottom.SwipeUp"] = new(TouchAction.ShowAllApps),
        ["Bottom.LongPress"] = new(TouchAction.TaskView),
    };

    public static List<AppProfile> Create() =>
    [
        new() { Id = DefaultId, Name = "Everyday", Bindings = StandardBindings() },
        new() { Id = "movies", Name = "Movies & entertainment", Apps = ["vlc", "microsoft.media.player", "video.ui", "mpc-hc64", "mpv", "netflix", "spotify"] },
        new()
        {
            Id = "productivity", Name = "Productivity",
            Apps = ["winword", "excel", "powerpnt", "onenote", "outlook", "olk", "code", "devenv", "notepad"],
            Bindings = new()
            {
                ["Top.SwipeLeft"] = new(TouchAction.CustomShortcut, "Ctrl+Shift+Tab"),
                ["Top.SwipeRight"] = new(TouchAction.CustomShortcut, "Ctrl+Tab"),
                ["Top.FastSwipeLeft"] = new(TouchAction.None),
                ["Top.FastSwipeRight"] = new(TouchAction.None),
                ["Top.LongPress"] = new(TouchAction.None),
            }
        },
        new() { Id = "browsing", Name = "Browsing", Apps = ["chrome", "msedge", "firefox", "brave", "opera"] },
        new() { Id = "gaming", Name = "Gaming", GesturesEnabled = false },
    ];
}

/// <summary>Immutable view of the profiles used to answer "what does this gesture do in this app?".</summary>
public sealed class ProfileResolver
{
    private readonly IReadOnlyList<AppProfile> _profiles;
    private readonly AppProfile _default;

    public ProfileResolver(IReadOnlyList<AppProfile> profiles)
    {
        _profiles = profiles;
        _default = profiles.FirstOrDefault(p => p.Id == DefaultProfiles.DefaultId)
                   ?? new AppProfile { Id = DefaultProfiles.DefaultId, Name = "Everyday", Bindings = DefaultProfiles.StandardBindings() };
    }

    public static string Normalize(string app)
    {
        app = app.Trim().ToLowerInvariant();
        return app.EndsWith(".exe") ? app[..^4] : app;
    }

    public AppProfile ForApp(string? processName)
    {
        if (string.IsNullOrEmpty(processName)) return _default;
        var name = Normalize(processName);
        return _profiles.FirstOrDefault(p => p.Apps.Contains(name)) ?? _default;
    }

    public GestureBinding Resolve(AppProfile profile, Zone zone, GestureKind kind)
    {
        if (!profile.GesturesEnabled) return None;
        var key = AppProfile.Key(zone, kind);
        return profile.Bindings.TryGetValue(key, out var b) ? b
            : _default.Bindings.TryGetValue(key, out b) ? b : None;
    }

    private static readonly GestureBinding None = new(TouchAction.None);
}
