using TouchFlow.Core;
using Windows.Media.Control;

namespace TouchFlow.MediaControls;

/// <summary>
/// Controls players through Windows' system media sessions (the same source as the volume flyout). Browsers
/// publish YouTube, Netflix and similar pages there, so no extension is needed; whether a page allows
/// seeking is reported by the session itself and never guessed.
/// VLC 3 publishes no session, so it and mpv fall back to their own documented hotkeys, and only while they
/// are the active window.
/// </summary>
public sealed class MediaController(IShell shell, Func<string?> foregroundProcess, ILog log) : IMediaController
{
    /// <summary>Player process, key for each step, seconds per step.</summary>
    private static readonly Dictionary<string, (string Back, string Forward, int Seconds, string PlayPause)> HotkeyPlayers = new()
    {
        ["vlc"] = ("Alt+Left", "Alt+Right", 10, "Space"),
        ["mpv"] = ("Left", "Right", 5, "Space"),
    };

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private (string App, TimeSpan Target, DateTimeOffset At)? _lastSeek;

    private async Task<GlobalSystemMediaTransportControlsSession?> SessionAsync()
    {
        _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        var sessions = _manager.GetSessions();
        if (sessions.Count == 0) return null;
        // Active window first, then whatever is playing, then Windows' own choice.
        var fg = foregroundProcess();
        return (fg is null ? null : sessions.FirstOrDefault(s => Matches(s.SourceAppUserModelId, fg)))
               ?? sessions.FirstOrDefault(IsPlaying)
               ?? _manager.GetCurrentSession() ?? sessions[0];
    }

    public static bool Matches(string appId, string process) =>
        appId.Contains(process, StringComparison.OrdinalIgnoreCase)
        || process.Equals("firefox", StringComparison.OrdinalIgnoreCase) && appId.StartsWith("308046B0AF4A39CB", StringComparison.OrdinalIgnoreCase);

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession s) =>
        s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

    private MediaSnapshot Describe(GlobalSystemMediaTransportControlsSession s, string title = "")
    {
        var info = s.GetPlaybackInfo();
        var t = s.GetTimelineProperties();
        var playing = IsPlaying(s);
        var duration = t.EndTime - t.StartTime;
        var position = t.Position - t.StartTime;
        // Players report their position only now and then, so carry it forward to the present.
        if (playing && t.LastUpdatedTime.Year > 2000) position += (DateTimeOffset.Now - t.LastUpdatedTime) * (info.PlaybackRate ?? 1);
        if (_lastSeek is { } seek && seek.App == s.SourceAppUserModelId && DateTimeOffset.Now - seek.At < TimeSpan.FromSeconds(1.5))
            position = seek.Target + (playing ? DateTimeOffset.Now - seek.At : TimeSpan.Zero);
        if (duration > TimeSpan.Zero && position > duration) position = duration;
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        return new(FriendlyName(s.SourceAppUserModelId), title, playing,
            info.Controls.IsPlaybackPositionEnabled && duration > TimeSpan.Zero, position, duration);
    }

    public static string FriendlyName(string appId)
    {
        foreach (var (key, name) in new[] { ("msedge", "Microsoft Edge"), ("chrome", "Google Chrome"), ("brave", "Brave"), ("308046B0AF4A39CB", "Firefox"),
                     ("spotify", "Spotify"), ("vlc", "VLC"), ("ZuneMusic", "Media Player"), ("netflix", "Netflix") })
            if (appId.Contains(key, StringComparison.OrdinalIgnoreCase)) return name;
        // Store apps look like Publisher.App_hash!Entry.
        var id = appId.Split('!')[0];
        if (id.Length > 14 && id[^14] == '_') id = id[..^14].Split('.')[^1];
        return id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? id[..^4] : id;
    }

    public async Task<MediaSnapshot?> GetSnapshotAsync()
    {
        try
        {
            if (await SessionAsync() is not { } s) return null;
            var title = "";
            try { title = (await s.TryGetMediaPropertiesAsync())?.Title ?? ""; } catch (Exception) { /* some players publish none */ }
            return Describe(s, title);
        }
        catch (Exception ex) { log.Error("Reading the media session failed", ex); return null; }
    }

    public async Task<MediaResult> SeekByAsync(TimeSpan offset)
    {
        try
        {
            var session = await SessionAsync();
            var fg = foregroundProcess();
            var hasKeys = HotkeyPlayers.TryGetValue(fg ?? "", out var keys);
            if (session != null && !(hasKeys && !Matches(session.SourceAppUserModelId, fg!)))
            {
                var now = Describe(session);
                if (now.CanSeek)
                {
                    var target = TimeSpan.FromTicks(Math.Clamp((now.Position + offset).Ticks, 0, now.Duration.Ticks));
                    if (await session.TryChangePlaybackPositionAsync((session.GetTimelineProperties().StartTime + target).Ticks))
                    {
                        _lastSeek = (session.SourceAppUserModelId, target, DateTimeOffset.Now);
                        return new(true, now.App, now with { Position = target });
                    }
                }
                if (!hasKeys) return new(false, $"{now.App} doesn't allow seeking for this content", now);
            }

            if (!hasKeys) return new(false, "Play something first");
            var presses = Math.Max(1, (int)Math.Round(Math.Abs(offset.TotalSeconds) / keys.Seconds));
            var ok = true;
            for (var i = 0; i < Math.Min(presses, 60) && ok; i++) ok = shell.SendShortcut(offset < TimeSpan.Zero ? keys.Back : keys.Forward);
            return new(ok, FriendlyName(fg!));
        }
        catch (Exception ex) { log.Error("Seek failed", ex); return new(false, "The player didn't respond"); }
    }

    public async Task<MediaResult> PlayPauseAsync()
    {
        try
        {
            var session = await SessionAsync();
            var fg = foregroundProcess();
            if (HotkeyPlayers.TryGetValue(fg ?? "", out var keys) && (session is null || !Matches(session.SourceAppUserModelId, fg!)))
                return new(shell.SendShortcut(keys.PlayPause), FriendlyName(fg!));
            if (session is null) return new(false, "Open a video or song first");
            var before = Describe(session);
            return await session.TryTogglePlayPauseAsync()
                ? new(true, before.App, before with { IsPlaying = !before.IsPlaying })
                : new(false, $"{before.App} didn't accept play/pause", before);
        }
        catch (Exception ex) { log.Error("Play/pause failed", ex); return new(false, "The player didn't respond"); }
    }

    public async Task<MediaResult> SkipAsync(bool next)
    {
        try
        {
            if (await SessionAsync() is not { } s) return new(false, "Open a video or song first");
            var ok = next ? await s.TrySkipNextAsync() : await s.TrySkipPreviousAsync();
            return new(ok, ok ? (next ? "Next track" : "Previous track") : "There's no other track", Describe(s));
        }
        catch (Exception ex) { log.Error("Skip failed", ex); return new(false, "The player didn't respond"); }
    }
}
