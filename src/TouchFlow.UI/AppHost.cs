using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using TouchFlow.AppSwitcher;
using TouchFlow.Configuration;
using TouchFlow.Core;
using TouchFlow.GestureEngine;
using TouchFlow.Logging;
using TouchFlow.MediaControls;
using TouchFlow.SystemControls;
using TouchFlow.UI.Overlay;
using TouchFlow.UI.Switcher;

namespace TouchFlow.UI;

public sealed record RecentAction(string Label, string Glyph, string Time);

/// <summary>Builds every module, connects them, and owns the settings the dashboard edits. Lives on the UI thread.</summary>
public sealed partial class AppHost : ObservableObject, IAsyncDisposable
{
    public static AppHost Current { get; private set; } = null!;

    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _saveTimer;
    private readonly ForegroundWatcher _foreground;
    private readonly HotkeyManager _hotkeys;
    private readonly HashSet<(Zone, GestureKind)> _checkedThisRun = [];
    private volatile AppSettings _snapshot;
    private volatile ProfileResolver _resolver;
    private volatile AppProfile _active;
    private DispatcherTimer? _pauseTimer;

    public FileLog Log { get; }
    public SettingsStore Store { get; }
    public AppSettings Settings { get; private set; }
    public List<AppProfile> Profiles { get; private set; }
    public TouchpadEngine Engine { get; }
    public VolumeController Volume { get; } = new();
    public BrightnessController Brightness { get; }
    public MediaController Media { get; }
    public WindowSwitcher Windows { get; }
    public ActionDispatcher Actions { get; }
    public ObservableCollection<RecentAction> Recent { get; } = [];
    public string DataFolder { get; }

    [ObservableProperty] public partial bool IsPaused { get; private set; }
    [ObservableProperty] public partial EngineStatus Status { get; private set; }
    [ObservableProperty] public partial string ActiveProfileName { get; private set; } = "";
    [ObservableProperty] public partial string? HotkeyProblem { get; private set; }

    public bool Enabled
    {
        get => Settings.Enabled;
        set
        {
            if (Settings.Enabled == value && !IsPaused) return;
            Settings.Enabled = value;
            Resume(commit: false);
            Commit();
            OnPropertyChanged();
        }
    }

    public AppHost(string dataFolder)
    {
        Current = this;
        DataFolder = dataFolder;
        Log = new FileLog(Path.Combine(dataFolder, "logs"));
        Log.Info($"TouchFlow {typeof(AppHost).Assembly.GetName().Version?.ToString(3)} starting on {Environment.OSVersion.VersionString}");
        Store = new SettingsStore(Path.Combine(dataFolder, "touchflow.db"), Log);
        Settings = Store.LoadSettings();
        Profiles = Store.LoadProfiles();
        _snapshot = SettingsStore.Clone(Settings);
        _resolver = new ProfileResolver(SettingsStore.Clone(Profiles));

        _foreground = new ForegroundWatcher();
        _active = _resolver.ForApp(_foreground.ProcessName);
        ActiveProfileName = _active.Name;
        _foreground.Changed += _ => ActivateProfile();

        var shell = new WindowsShell(Log);
        Brightness = new BrightnessController(Log, () => _snapshot.ControlExternalMonitors);
        Media = new MediaController(shell, () => _foreground.ProcessName, Log);
        Windows = new WindowSwitcher(Log);
        var overlay = new OverlayHost(() => _snapshot);
        Actions = new ActionDispatcher(Volume, Brightness, Media, Windows, new SwitcherHost(Windows), shell, overlay, Log,
            () => _snapshot, (z, k) => _resolver.Resolve(_active, z, k));
        Actions.ActionExecuted += (a, ok) => _ui.BeginInvoke(() => OnExecuted(a, ok));

        Engine = new TouchpadEngine(Log);
        Engine.Signal += OnSignal;
        Engine.StatusChanged += () => _ui.BeginInvoke(() => Status = Engine.Status);

        _saveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };
        _hotkeys = new HotkeyManager(Log);
        L.Instance.Language = Settings.Language;
    }

    public void Start()
    {
        Engine.Start(_snapshot.Gestures, new Policy(_resolver, _active), Settings.Enabled);
        Status = Engine.Status;
        ApplyHotkeys();
    }

    /// <summary>Publishes edits made to <see cref="Settings"/> or <see cref="Profiles"/>; the write to disk is debounced.</summary>
    public void Commit()
    {
        _snapshot = SettingsStore.Clone(Settings);
        _resolver = new ProfileResolver(SettingsStore.Clone(Profiles));
        ActivateProfile();
        ApplyHotkeys();
        L.Instance.Language = Settings.Language;
        ThemeManager.Apply(Settings.Theme);
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void Save()
    {
        try { Store.SaveSettings(Settings); Store.SaveProfiles(Profiles); }
        catch (Exception ex) { Log.Error("Saving settings failed", ex); }
    }

    public void SetStartup(bool on)
    {
        try { StartupRegistration.Set(on, Environment.ProcessPath!); Settings.LaunchAtStartup = on; Commit(); }
        catch (Exception ex) { Log.Error("Changing the startup entry failed", ex); }
    }

    private void ActivateProfile()
    {
        _active = _resolver.ForApp(_foreground.ProcessName);
        ActiveProfileName = _active.Name;
        Engine.Configure(_snapshot.Gestures, new Policy(_resolver, _active), Settings.Enabled && !IsPaused);
    }

    public void PauseFor(TimeSpan time)
    {
        IsPaused = true;
        _pauseTimer?.Stop();
        _pauseTimer = new DispatcherTimer { Interval = time };
        _pauseTimer.Tick += (_, _) => Resume();
        _pauseTimer.Start();
        ActivateProfile();
    }

    public void Resume(bool commit = true)
    {
        _pauseTimer?.Stop();
        _pauseTimer = null;
        IsPaused = false;
        if (commit) ActivateProfile();
    }

    private void ApplyHotkeys()
    {
        var map = new List<(string, Action)> { (Settings.ToggleHotkey, ToggleFromKeyboard) };
        if (Settings.FallbackHotkeys)
            foreach (var (keys, action) in FallbackShortcuts)
                map.Add((keys, () => Actions.Post(new GestureBinding(action))));
        var failed = _hotkeys.Register(map);
        HotkeyProblem = failed.Count == 0 ? null : string.Format(L.T("Already used by another app: {0}"), string.Join(", ", failed));
    }

    public static readonly (string Keys, TouchAction Action)[] FallbackShortcuts =
    [
        ("Ctrl+Alt+Up", TouchAction.VolumeUp), ("Ctrl+Alt+Down", TouchAction.VolumeDown),
        ("Ctrl+Alt+PageUp", TouchAction.BrightnessUp), ("Ctrl+Alt+PageDown", TouchAction.BrightnessDown),
        ("Ctrl+Alt+Left", TouchAction.SeekBack), ("Ctrl+Alt+Right", TouchAction.SeekForward),
        ("Ctrl+Alt+Space", TouchAction.PlayPause), ("Ctrl+Alt+Home", TouchAction.ShowSwitcher),
    ];

    private void ToggleFromKeyboard()
    {
        Enabled = !(Enabled && !IsPaused);
        OverlayHost.Instance.Show(new(OverlayKind.Info, L.T(Enabled ? "TouchFlow is on" : "TouchFlow is off"), Glyph: "\uEFA5"));
    }

    private void OnSignal(GestureSignal s)
    {
        Actions.Post(s);
        if (s.Phase != GesturePhase.Ended) return;
        lock (_checkedThisRun) if (!_checkedThisRun.Add((s.Zone, s.Kind))) return;
        // First time this gesture was seen in this run: note it for the compatibility report, off the input thread.
        Task.Run(() =>
        {
            try { Store.RecordCheck(new(s.Zone, s.Kind, DateTime.Now, true)); }
            catch (Exception ex) { Log.Error("Recording a gesture check failed", ex); }
        });
    }

    private void OnExecuted(TouchAction action, bool ok)
    {
        if (!ok) return;
        Log.Info($"Action {action}");
        Recent.Insert(0, new(L.T(Labels.Of(action)), Labels.GlyphOf(action), DateTime.Now.ToString("t")));
        while (Recent.Count > 6) Recent.RemoveAt(6);
        if (Settings.GestureSounds) Tick.Play();
    }

    public void ResetGestures()
    {
        Settings.Gestures = new GestureSettings();
        Profiles.First(p => p.Id == DefaultProfiles.DefaultId).Bindings = DefaultProfiles.StandardBindings();
        Commit();
    }

    public async ValueTask DisposeAsync()
    {
        _saveTimer.Stop();
        Save();
        _hotkeys.Dispose();
        _foreground.Dispose();
        Engine.Dispose();
        await Actions.DisposeAsync();
        Log.Info("TouchFlow stopped");
    }

    private sealed class Policy(ProfileResolver resolver, AppProfile profile) : IGesturePolicy
    {
        public bool IsAssigned(Zone z, GestureKind k) => resolver.Resolve(profile, z, k).Action != TouchAction.None;
        public bool SwipeAdjusts(Zone z, GestureKind k) => ActionDispatcher.IsLevelAction(resolver.Resolve(profile, z, k).Action);
        public bool SwitchesApps(Zone z, GestureKind k) => ActionDispatcher.IsAppAction(resolver.Resolve(profile, z, k).Action);
        public bool LongPressSlides(Zone z) => resolver.Resolve(profile, z, GestureKind.LongPress).Action == TouchAction.ContinuousSeek;
    }
}
