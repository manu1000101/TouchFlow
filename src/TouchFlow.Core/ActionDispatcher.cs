using System.Threading.Channels;

namespace TouchFlow.Core;

/// <summary>
/// Turns gesture signals into system actions on its own worker, so a slow monitor or media player
/// can never hold up trackpad input.
/// </summary>
public sealed class ActionDispatcher : IAsyncDisposable
{
    private const double PercentPerMm = 1.5;       // most of the pad's height covers most of the range, without big jumps
    private const double PercentPerDegree = 1 / 30.0;
    private const double ScrubSecondsPerMm = 1.5;

    private readonly IVolumeController _volume;
    private readonly IBrightnessController _brightness;
    private readonly IMediaController _media;
    private readonly IAppSwitcher _apps;
    private readonly ISwitcherView _switcher;
    private readonly IShell _shell;
    private readonly IOverlay _overlay;
    private readonly ILog _log;
    private readonly Func<AppSettings> _settings;
    private readonly Func<Zone, GestureKind, GestureBinding> _resolve;
    private readonly Channel<object> _queue =
        Channel.CreateUnbounded<object>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _worker;

    private double _level;                  // level being adjusted by the current slide, 0..100
    private TouchAction _levelOwner;        // VolumeUp or BrightnessUp while a slide is running
    private double _scrubSeconds;
    private MediaSnapshot? _scrubStart;
    private bool _brightnessPinned;

    /// <summary>Raised on the worker after an action ran.</summary>
    public event Action<TouchAction, bool>? ActionExecuted;

    public ActionDispatcher(IVolumeController volume, IBrightnessController brightness, IMediaController media,
        IAppSwitcher apps, ISwitcherView switcher, IShell shell, IOverlay overlay, ILog log,
        Func<AppSettings> settings, Func<Zone, GestureKind, GestureBinding> resolve)
    {
        (_volume, _brightness, _media, _apps, _switcher) = (volume, brightness, media, apps, switcher);
        (_shell, _overlay, _log, _settings, _resolve) = (shell, overlay, log, settings, resolve);
        _worker = Task.Run(RunAsync);
    }

    public static bool IsLevelAction(TouchAction a) =>
        a is TouchAction.VolumeUp or TouchAction.VolumeDown or TouchAction.BrightnessUp or TouchAction.BrightnessDown;

    /// <summary>Actions that put another window in front. Doing one by accident is the most disruptive mistake.</summary>
    public static bool IsAppAction(TouchAction a) =>
        a is TouchAction.PreviousApp or TouchAction.NextApp or TouchAction.ShowSwitcher or TouchAction.ShowAllApps
            or TouchAction.TaskView or TouchAction.ShowDesktop;

    public void Post(GestureSignal signal) => _queue.Writer.TryWrite(signal);

    /// <summary>Runs an action directly, for keyboard shortcuts and dashboard buttons.</summary>
    public void Post(GestureBinding binding) => _queue.Writer.TryWrite(binding);

    private async Task RunAsync()
    {
        object? held = null;
        while (held != null || await _queue.Reader.WaitToReadAsync())
        {
            object item;
            if (held != null) { item = held; held = null; }
            else if (!_queue.Reader.TryRead(out item!)) continue;

            if (item is GestureBinding direct)
            {
                try { await ExecuteAsync(direct); }
                catch (Exception ex) { _log.Error($"{direct.Action} failed", ex); }
                continue;
            }
            var s = (GestureSignal)item;

            // Fold a backlog of movement into one update instead of replaying it.
            while (s.Phase == GesturePhase.Changed && _queue.Reader.TryRead(out var next))
            {
                if (next is GestureSignal { Phase: GesturePhase.Changed } n && n.Zone == s.Zone && n.Kind == s.Kind)
                    s = n with { Delta = s.Delta + n.Delta };
                else { held = next; break; }
            }

            try { await HandleAsync(s); }
            catch (Exception ex) { _log.Error($"Action failed for {s.Zone}.{s.Kind}", ex); }
        }
    }

    public async Task HandleAsync(GestureSignal s)
    {
        if (s.Kind == GestureKind.LongPress && _resolve(s.Zone, s.Kind).Action == TouchAction.ContinuousSeek)
        {
            await ScrubAsync(s);
            return;
        }

        switch (s.Phase)
        {
            case GesturePhase.Began:
                _levelOwner = TouchAction.None;
                break;

            case GesturePhase.Changed when s.Delta != 0:
                var live = _resolve(s.Zone, DirectionOf(s));
                if (IsLevelAction(live.Action))
                {
                    var gain = IsCircle(s.Kind) ? PercentPerDegree : PercentPerMm;
                    AdjustLevel(live.Action, Math.Abs(s.Delta) * gain * _settings().Gestures[s.Zone].Sensitivity);
                }
                break;

            case GesturePhase.Ended:
                var binding = _resolve(s.Zone, s.Kind);
                if (binding.Action == TouchAction.None && s.Kind == GestureKind.FastSwipeLeft) binding = _resolve(s.Zone, GestureKind.SwipeLeft);
                if (binding.Action == TouchAction.None && s.Kind == GestureKind.FastSwipeRight) binding = _resolve(s.Zone, GestureKind.SwipeRight);

                var slides = s.Kind is not (GestureKind.TwoFingerTap or GestureKind.LongPress);
                if (IsLevelAction(binding.Action) && slides)
                {
                    // Already applied while the finger was moving.
                    if (_levelOwner != TouchAction.None) ActionExecuted?.Invoke(binding.Action, true);
                    _levelOwner = TouchAction.None;
                }
                else await ExecuteAsync(binding);
                break;

            case GesturePhase.Cancelled:
                _levelOwner = TouchAction.None;
                break;
        }
    }

    private static bool IsCircle(GestureKind k) => k is GestureKind.CircleClockwise or GestureKind.CircleCounterClockwise;

    /// <summary>A slide may reverse halfway, so the direction comes from the latest movement.</summary>
    private static GestureKind DirectionOf(GestureSignal s) => s.Kind switch
    {
        GestureKind.CircleClockwise or GestureKind.CircleCounterClockwise =>
            s.Delta > 0 ? GestureKind.CircleClockwise : GestureKind.CircleCounterClockwise,
        GestureKind.SwipeUp or GestureKind.SwipeDown => s.Delta > 0 ? GestureKind.SwipeUp : GestureKind.SwipeDown,
        _ => s.Delta > 0 ? GestureKind.SwipeRight : GestureKind.SwipeLeft
    };

    private void AdjustLevel(TouchAction action, double percent)
    {
        var isVolume = action is TouchAction.VolumeUp or TouchAction.VolumeDown;
        var owner = isVolume ? TouchAction.VolumeUp : TouchAction.BrightnessUp;
        if (_levelOwner != owner)
        {
            double? current = isVolume ? _volume.Volume * 100 : _brightness.Get();
            if (current is null) { BrightnessUnsupported(); return; }
            _level = current.Value;
            _levelOwner = owner;
        }

        var up = action is TouchAction.VolumeUp or TouchAction.BrightnessUp;
        _level = Math.Clamp(_level + (up ? percent : -percent), 0, 100);

        if (isVolume)
        {
            _volume.Volume = _level / 100;
            if (up && _volume.Muted) _volume.Muted = false;
            ShowVolume();
        }
        else if (_brightness.Set((int)Math.Round(_level))) ShowBrightness((int)Math.Round(_level));
        else BrightnessUnsupported();
    }

    private void ShowVolume()
    {
        var v = _volume.Volume;
        var muted = _volume.Muted;
        _overlay.Show(new(OverlayKind.Volume, muted ? "Muted" : $"{Math.Round(v * 100)}%", "Volume", v,
            muted || v < 0.005 ? Glyphs.Mute : v < 0.34 ? Glyphs.VolumeLow : v < 0.67 ? Glyphs.VolumeMid : Glyphs.VolumeHigh));
    }

    private void ShowBrightness(int percent, bool sticky = false) =>
        _overlay.Show(new(OverlayKind.Brightness, $"{percent}%", "Brightness", percent / 100.0, Glyphs.Sun, Sticky: sticky));

    private void BrightnessUnsupported() =>
        _overlay.Show(new(OverlayKind.Info, "Brightness unavailable", "This display doesn't allow software control", Glyph: Glyphs.Warning));

    private async Task ScrubAsync(GestureSignal s)
    {
        switch (s.Phase)
        {
            case GesturePhase.Began:
                _scrubSeconds = 0;
                _scrubStart = await _media.GetSnapshotAsync();
                ShowScrub();
                break;
            case GesturePhase.Changed:
                _scrubSeconds += s.Delta * ScrubSecondsPerMm * _settings().Gestures[s.Zone].Sensitivity;
                ShowScrub();
                break;
            case GesturePhase.Ended:
                if (Math.Abs(_scrubSeconds) >= 1) await SeekAsync(TouchAction.ContinuousSeek, _scrubSeconds);
                else _overlay.Hide();
                break;
            case GesturePhase.Cancelled:
                _overlay.Hide();
                break;
        }
    }

    private void ShowScrub()
    {
        if (_scrubStart is not { CanSeek: true } m)
        {
            _overlay.Show(new(OverlayKind.Media, FormatOffset(_scrubSeconds), "Slide to seek", Glyph: Glyphs.Seek(_scrubSeconds)));
            return;
        }
        var target = Math.Clamp(m.Position.TotalSeconds + _scrubSeconds, 0, m.Duration.TotalSeconds);
        _overlay.Show(new(OverlayKind.Media, FormatOffset(_scrubSeconds),
            $"{FormatTime(target)} / {FormatTime(m.Duration.TotalSeconds)}",
            m.Duration.TotalSeconds > 0 ? target / m.Duration.TotalSeconds : null, Glyphs.Seek(_scrubSeconds), Sticky: true));
    }

    public async Task ExecuteAsync(GestureBinding binding)
    {
        var s = _settings();
        var ok = true;
        switch (binding.Action)
        {
            case TouchAction.None: return;

            case TouchAction.VolumeUp or TouchAction.VolumeDown or TouchAction.BrightnessUp or TouchAction.BrightnessDown:
                _levelOwner = TouchAction.None;
                AdjustLevel(binding.Action, 5);
                _levelOwner = TouchAction.None;
                break;
            case TouchAction.ToggleMute: _volume.Muted = !_volume.Muted; ShowVolume(); break;
            case TouchAction.OpenAudioSettings: _shell.OpenUri("ms-settings:sound"); break;
            case TouchAction.OpenDisplaySettings: _shell.OpenUri("ms-settings:display"); break;
            case TouchAction.ToggleBrightnessOverlay:
                _brightnessPinned = !_brightnessPinned;
                if (!_brightnessPinned) _overlay.Hide();
                else if (_brightness.Get() is { } b) ShowBrightness(b, sticky: true);
                else { ok = _brightnessPinned = false; BrightnessUnsupported(); }
                break;

            case TouchAction.SeekBack: await SeekAsync(binding.Action, -s.SeekSeconds); return;
            case TouchAction.SeekForward: await SeekAsync(binding.Action, s.SeekSeconds); return;
            case TouchAction.SeekBackLong: await SeekAsync(binding.Action, -s.FastSeekSeconds); return;
            case TouchAction.SeekForwardLong: await SeekAsync(binding.Action, s.FastSeekSeconds); return;
            case TouchAction.PlayPause: ok = ShowMedia(await _media.PlayPauseAsync(), null); break;
            case TouchAction.PreviousTrack: ok = ShowMedia(await _media.SkipAsync(false), Glyphs.Previous); break;
            case TouchAction.NextTrack: ok = ShowMedia(await _media.SkipAsync(true), Glyphs.Next); break;

            case TouchAction.PreviousApp or TouchAction.NextApp:
                var dir = binding.Action == TouchAction.NextApp ? 1 : -1;
                if (_switcher.IsOpen) { _switcher.Move(dir); break; }
                if (_apps.Cycle(dir) is { } w) _overlay.Show(new(OverlayKind.App, w.AppName, w.Title, App: w));
                else { ok = false; _overlay.Show(new(OverlayKind.Info, "No other apps open", Glyph: Glyphs.Apps)); }
                break;
            case TouchAction.ShowSwitcher:
                if (_switcher.IsOpen) _switcher.Commit(); else _switcher.Open(false);
                break;
            case TouchAction.ShowAllApps: _switcher.Open(true); break;
            case TouchAction.TaskView: ok = _shell.SendShortcut("Win+Tab"); break;
            case TouchAction.ShowDesktop: ok = _shell.SendShortcut("Win+D"); break;
            case TouchAction.CustomShortcut:
                ok = !string.IsNullOrWhiteSpace(binding.Shortcut) && _shell.SendShortcut(binding.Shortcut);
                _overlay.Show(new(OverlayKind.Info, ok ? binding.Shortcut! : "Shortcut not valid", Glyph: Glyphs.Keyboard));
                break;
        }
        ActionExecuted?.Invoke(binding.Action, ok);
    }

    private async Task SeekAsync(TouchAction action, double seconds)
    {
        var result = await _media.SeekByAsync(TimeSpan.FromSeconds(seconds));
        if (!result.Ok) _overlay.Show(new(OverlayKind.Info, "Can't seek here", result.Message, Glyph: Glyphs.Warning));
        else
        {
            var m = result.Snapshot;
            var hasTimeline = m is { Duration.TotalSeconds: > 0 };
            _overlay.Show(new(OverlayKind.Media, FormatOffset(seconds),
                hasTimeline ? $"{FormatTime(m!.Position.TotalSeconds)} / {FormatTime(m.Duration.TotalSeconds)}" : result.Message,
                hasTimeline ? m!.Position / m.Duration : null, Glyphs.Seek(seconds)));
        }
        ActionExecuted?.Invoke(action, result.Ok);
    }

    private bool ShowMedia(MediaResult r, string? glyph)
    {
        if (!r.Ok) _overlay.Show(new(OverlayKind.Info, "No media to control", r.Message, Glyph: Glyphs.Warning));
        else
        {
            var playing = r.Snapshot?.IsPlaying;
            _overlay.Show(new(OverlayKind.Media, glyph != null ? r.Message : playing switch { true => "Playing", false => "Paused", _ => "Play / pause" },
                r.Snapshot?.App ?? "", r.Snapshot is { Duration.TotalSeconds: > 0 } m ? m.Position / m.Duration : null,
                glyph ?? (playing == false ? Glyphs.Pause : Glyphs.Play)));
        }
        return r.Ok;
    }

    public static string FormatOffset(double s) => $"{(s < 0 ? "−" : "+")}{Math.Abs(Math.Round(s))} s";
    public static string FormatTime(double s)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, s));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }

    public async ValueTask DisposeAsync()
    {
        _queue.Writer.TryComplete();
        await Task.WhenAny(_worker, Task.Delay(1000));
    }
}

/// <summary>Code points shared by Segoe Fluent Icons (Windows 11) and Segoe MDL2 Assets (Windows 10).</summary>
public static class Glyphs
{
    public const string Mute = "\uE74F", VolumeLow = "\uE993", VolumeMid = "\uE994", VolumeHigh = "\uE995";
    public const string Sun = "\uE706", Play = "\uE768", Pause = "\uE769", Previous = "\uE892", Next = "\uE893";
    public const string Rewind = "\uEB9E", Forward = "\uEB9D", Warning = "\uE7BA", Apps = "\uE71D", Keyboard = "\uE765";
    public static string Seek(double s) => s < 0 ? Rewind : Forward;
}
