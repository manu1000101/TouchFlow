using Microsoft.Data.Sqlite;
using TouchFlow.AppSwitcher;
using TouchFlow.Configuration;
using TouchFlow.MediaControls;

namespace TouchFlow.Tests;

internal sealed class NullLog : ILog
{
    public List<string> Problems { get; } = [];
    public void Info(string message) { }
    public void Warn(string message) => Problems.Add(message);
    public void Error(string message, Exception? ex = null) => Problems.Add($"{message} {ex?.Message}");
}

public class DispatcherTests
{
    private sealed class Fake : IVolumeController, IBrightnessController, IMediaController, IAppSwitcher, ISwitcherView, IShell, IOverlay
    {
        public List<string> Calls { get; } = [];
        public List<OverlayMessage> Shown { get; } = [];
        public int? Level = 50;
        public MediaSnapshot? Now = new("Player", "", true, true, TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(1000));
        public double Volume { get; set; } = 0.5;
        public bool Muted { get; set; }
        public string DeviceName => "fake";
        public IReadOnlyList<MonitorBrightness> GetMonitors() => [];
        public int? Get() => Level;
        public bool Set(int percent) { Level = percent; return true; }
        public Task<MediaSnapshot?> GetSnapshotAsync() => Task.FromResult(Now);
        public Task<MediaResult> SeekByAsync(TimeSpan o) { Calls.Add($"seek {o.TotalSeconds:0}"); return Task.FromResult(new MediaResult(true, "", Now)); }
        public Task<MediaResult> PlayPauseAsync() { Calls.Add("playpause"); return Task.FromResult(new MediaResult(true, "", Now)); }
        public Task<MediaResult> SkipAsync(bool next) => Task.FromResult(new MediaResult(true, ""));
        public IReadOnlyList<AppWindow> GetWindows() => [];
        public AppWindow? Cycle(int d) { Calls.Add($"cycle {d}"); return new(1, 1, "a", "A", "t", null); }
        public bool Activate(AppWindow w) => true;
        public bool IsOpen { get; set; }
        public void Open(bool all) { Calls.Add($"open {all}"); IsOpen = true; }
        public void Move(int d) => Calls.Add($"move {d}");
        public void Commit() { Calls.Add("commit"); IsOpen = false; }
        public void OpenUri(string uri) => Calls.Add(uri);
        public bool SendShortcut(string s) { Calls.Add(s); return true; }
        public void Show(OverlayMessage m) => Shown.Add(m);
        public void Hide() => Calls.Add("hide");
    }

    private readonly Fake _f = new();
    private readonly AppSettings _settings = new();
    private readonly ActionDispatcher _d;

    public DispatcherTests()
    {
        var r = new ProfileResolver(DefaultProfiles.Create());
        _d = new ActionDispatcher(_f, _f, _f, _f, _f, _f, _f, new NullLog(), () => _settings, (z, k) => r.Resolve(r.ForApp(null), z, k));
    }

    private Task Send(Zone z, GestureKind k, GesturePhase p, double delta = 0) => _d.HandleAsync(new(z, k, p, delta));

    private async Task Slide(Zone z, GestureKind k, params double[] deltas)
    {
        await Send(z, k, GesturePhase.Began);
        foreach (var d in deltas) await Send(z, k, GesturePhase.Changed, d);
        await Send(z, k, GesturePhase.Ended);
    }

    [Fact]
    public async Task Volume_follows_the_finger_both_ways_and_clamps()
    {
        await Slide(Zone.Left, GestureKind.SwipeUp, 5, 5);
        Assert.Equal(0.65, _f.Volume, 3);
        await Slide(Zone.Left, GestureKind.SwipeUp, 5, -10);
        Assert.Equal(0.575, _f.Volume, 3);
        await Slide(Zone.Left, GestureKind.SwipeDown, -100);
        Assert.Equal(0, _f.Volume, 3);
    }

    [Fact]
    public async Task Raising_the_volume_unmutes()
    {
        _f.Muted = true;
        await Slide(Zone.Left, GestureKind.SwipeUp, 5);
        Assert.False(_f.Muted);
    }

    [Fact]
    public async Task Circle_is_a_fine_adjustment()
    {
        await Slide(Zone.Left, GestureKind.CircleClockwise, 90);
        Assert.Equal(0.53, _f.Volume, 3);
    }

    [Fact]
    public async Task Brightness_slides_and_reports_unsupported_displays()
    {
        await Slide(Zone.Right, GestureKind.SwipeDown, -10);
        Assert.Equal(35, _f.Level);
        _f.Level = null;
        await Slide(Zone.Right, GestureKind.SwipeUp, 10);
        Assert.Equal(OverlayKind.Info, _f.Shown[^1].Kind);
    }

    [Theory]
    [InlineData(Zone.Left, GestureKind.LongPress, "ms-settings:sound")]
    [InlineData(Zone.Right, GestureKind.LongPress, "ms-settings:display")]
    [InlineData(Zone.Top, GestureKind.SwipeLeft, "seek -10")]
    [InlineData(Zone.Top, GestureKind.SwipeRight, "seek 10")]
    [InlineData(Zone.Top, GestureKind.FastSwipeLeft, "seek -30")]
    [InlineData(Zone.Top, GestureKind.FastSwipeRight, "seek 30")]
    [InlineData(Zone.Top, GestureKind.TwoFingerTap, "playpause")]
    [InlineData(Zone.Bottom, GestureKind.SwipeLeft, "cycle -1")]
    [InlineData(Zone.Bottom, GestureKind.SwipeRight, "cycle 1")]
    [InlineData(Zone.Bottom, GestureKind.FastSwipeRight, "cycle 1")]
    [InlineData(Zone.Bottom, GestureKind.TwoFingerTap, "open False")]
    [InlineData(Zone.Bottom, GestureKind.SwipeUp, "open True")]
    [InlineData(Zone.Bottom, GestureKind.LongPress, "Win+Tab")]
    public async Task Each_gesture_runs_its_action_once(Zone z, GestureKind k, string call)
    {
        await Send(z, k, GesturePhase.Ended);
        Assert.Equal(call, Assert.Single(_f.Calls));
    }

    [Fact]
    public async Task Bottom_swipes_steer_an_open_switcher()
    {
        _f.IsOpen = true;
        await Send(Zone.Bottom, GestureKind.SwipeRight, GesturePhase.Ended);
        await Send(Zone.Bottom, GestureKind.TwoFingerTap, GesturePhase.Ended);
        Assert.Equal(["move 1", "commit"], _f.Calls);
    }

    [Fact]
    public async Task Scrubbing_seeks_once_on_release()
    {
        await Slide(Zone.Top, GestureKind.LongPress, 10, 10, -4);
        Assert.Equal("seek 24", Assert.Single(_f.Calls));
        Assert.Contains(_f.Shown, m => m.Detail == "2:10 / 16:40");
    }

    [Fact]
    public async Task Queue_keeps_order_and_folds_movement()
    {
        _d.Post(new GestureSignal(Zone.Left, GestureKind.SwipeUp, GesturePhase.Began));
        for (var i = 0; i < 100; i++) _d.Post(new GestureSignal(Zone.Left, GestureKind.SwipeUp, GesturePhase.Changed, 0.1));
        _d.Post(new GestureSignal(Zone.Left, GestureKind.SwipeUp, GesturePhase.Ended));
        _d.Post(new GestureBinding(TouchAction.ToggleMute));
        await _d.DisposeAsync();
        Assert.Equal(0.65, _f.Volume, 3);
        Assert.True(_f.Muted);
    }
}

public class ProfileTests
{
    private readonly ProfileResolver _r = new(DefaultProfiles.Create());

    [Theory]
    [InlineData("VLC.exe", "movies")]
    [InlineData("chrome", "browsing")]
    [InlineData("winword", "productivity")]
    [InlineData("something", "default")]
    [InlineData(null, "default")]
    public void Active_app_selects_its_profile(string? app, string id) => Assert.Equal(id, _r.ForApp(app).Id);

    [Fact]
    public void Overrides_win_and_the_rest_is_inherited()
    {
        var p = _r.ForApp("excel");
        Assert.Equal("Ctrl+Tab", _r.Resolve(p, Zone.Top, GestureKind.SwipeRight).Shortcut);
        Assert.Equal(TouchAction.VolumeUp, _r.Resolve(p, Zone.Left, GestureKind.SwipeUp).Action);
    }

    [Fact]
    public void A_profile_can_switch_gestures_off()
    {
        var p = DefaultProfiles.Create().Single(x => x.Id == "gaming");
        Assert.Equal(TouchAction.None, _r.Resolve(p, Zone.Left, GestureKind.SwipeUp).Action);
    }
}

public class MiscTests
{
    [Theory]
    [InlineData("Ctrl+Alt+T", ShortcutModifiers.Ctrl | ShortcutModifiers.Alt, 0x54)]
    [InlineData("win+tab", ShortcutModifiers.Win, 0x09)]
    [InlineData("F12", ShortcutModifiers.None, 0x7B)]
    public void Shortcuts_parse(string text, ShortcutModifiers mods, int key)
    {
        Assert.True(Shortcut.TryParse(text, out var s));
        Assert.Equal((mods, (ushort)key), (s.Modifiers, s.Key));
    }

    [Theory]
    [InlineData("")] [InlineData("Ctrl")] [InlineData("Ctrl+Bogus")] [InlineData("A+B")] [InlineData("F99")]
    public void Bad_shortcuts_are_rejected(string text) => Assert.False(Shortcut.TryParse(text, out _));

    [Fact]
    public void Switching_steps_through_every_window_instead_of_bouncing_between_two()
    {
        var ring = new SwitchRing(TimeSpan.FromSeconds(5));
        var now = DateTime.UtcNow;
        List<nint> z = [1, 2, 3, 4];
        var visited = new List<nint>();
        for (var i = 0; i < 4; i++)
        {
            var next = ring.Step(z, 1, now)!.Value;
            visited.Add(next);
            z.Remove(next); z.Insert(0, next);              // activation moves it to the front
            now = now.AddSeconds(1);
        }
        Assert.Equal([2, 3, 4, 1], visited);
        Assert.Equal(z[1], ring.Step(z, 1, now.AddSeconds(60)));   // later on, start fresh
        Assert.Null(ring.Step([9], 1, now));
    }

    [Theory]
    [InlineData("Chrome", "chrome", true)]
    [InlineData("MSEdge", "msedge", true)]
    [InlineData("308046B0AF4A39CB", "firefox", true)]
    [InlineData("Chrome", "winword", false)]
    public void Media_sessions_match_their_process(string id, string process, bool expected) => Assert.Equal(expected, MediaController.Matches(id, process));

    [Theory]
    [InlineData("Example_1a2b3c4d5e6f7!Example", "Example")]
    [InlineData("Brave", "Brave")]
    [InlineData("foobar2000.exe", "foobar2000")]
    public void Media_app_names_are_readable(string id, string name) => Assert.Equal(name, MediaController.FriendlyName(id));

    [Fact]
    public void Settings_survive_a_restart_and_a_damaged_file()
    {
        var dir = Directory.CreateTempSubdirectory("touchflow-test").FullName;
        try
        {
            var path = Path.Combine(dir, "t.db");
            var log = new NullLog();
            var store = new SettingsStore(path, log);
            var s = store.LoadSettings();
            s.Gestures.Left.Sensitivity = 1.7;
            s.OverlayPosition = OverlayPosition.TopRight;
            store.SaveSettings(s);
            var profiles = store.LoadProfiles();
            profiles.Add(new AppProfile { Name = "Mine", Apps = ["foo"], Bindings = { ["Left.SwipeUp"] = new(TouchAction.CustomShortcut, "Ctrl+Z") } });
            store.SaveProfiles(profiles);
            store.RecordCheck(new(Zone.Top, GestureKind.SwipeLeft, DateTime.Now, true));

            var again = new SettingsStore(path, log);
            Assert.Equal(1.7, again.LoadSettings().Gestures.Left.Sensitivity);
            Assert.Equal(OverlayPosition.TopRight, again.LoadSettings().OverlayPosition);
            Assert.Equal("Ctrl+Z", again.LoadProfiles().Last().Bindings["Left.SwipeUp"].Shortcut);
            Assert.Single(again.LoadChecks());
            Assert.Empty(log.Problems);

            SqliteConnection.ClearAllPools();
            File.WriteAllText(path, new string('x', 5000));
            Assert.True(new SettingsStore(path, log).LoadSettings().Enabled);
            Assert.True(File.Exists(path + ".damaged"));
        }
        finally { Directory.Delete(dir, true); }
    }
}
