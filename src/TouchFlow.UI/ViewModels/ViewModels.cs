using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TouchFlow.Configuration;
using TouchFlow.Core;
using TouchFlow.GestureEngine;

namespace TouchFlow.UI.ViewModels;

public sealed record Option<TValue>(TValue Value, string Label) { public override string ToString() => Label; }

/// <summary>Follows the host while its page is on screen.</summary>
public abstract class PageViewModel : ObservableObject, IDisposable
{
    public AppHost Host { get; }

    protected PageViewModel(AppHost host)
    {
        Host = host;
        host.PropertyChanged += HostChanged;
    }

    protected virtual void HostChanged(object? sender, PropertyChangedEventArgs e) { }
    public virtual void Dispose() => Host.PropertyChanged -= HostChanged;

    protected static MainWindow? Window => System.Windows.Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
}

public sealed partial class OverviewViewModel : PageViewModel
{
    public OverviewViewModel(AppHost host) : base(host) =>
        host.Recent.CollectionChanged += RecentChanged;

    public Func<Zone, TouchAction> MainAction => z => new ProfileResolver(Host.Profiles).Resolve(
        Host.Profiles.First(p => p.Id == DefaultProfiles.DefaultId), z,
        z is Zone.Left or Zone.Right ? GestureKind.SwipeUp : GestureKind.SwipeRight).Action;

    private TouchpadInfo? Pad => Host.Engine.Touchpads.Count > 0 ? Host.Engine.Touchpads[0] : null;

    public string TrackpadStatus => Pad is { } p ? L.T("Connected") : Host.Enabled ? L.T("No precision trackpad found") : L.T("Not checked while gestures are off");
    public string TrackpadDetail => Pad is { } p
        ? string.Format(L.T("{0} fingers, {1} × {2} mm"), p.MaxContactsPerReport, Math.Round(p.Size.WidthMm), Math.Round(p.Size.HeightMm))
        : L.T("Turn gestures on to detect it");
    public bool TrackpadOk => Pad != null;

    public string EngineStatusText => L.T(Host.IsPaused ? "Paused" : Host.Status switch
    {
        EngineStatus.Running => "Listening for gestures", EngineStatus.NoTouchpad => "Waiting for a trackpad",
        EngineStatus.Failed => "Couldn't start", _ => "Off"
    });
    public string EngineDetail => Host.IsPaused ? L.T("Resumes on its own") : string.Format(L.T("Profile: {0}"), Host.ActiveProfileName);
    public bool EngineOk => Host.Status == EngineStatus.Running && !Host.IsPaused;

    public bool ShowWarning => Host.Status is EngineStatus.NoTouchpad or EngineStatus.Failed;
    public bool NoRecent => Host.Recent.Count == 0;

    [RelayCommand]
    private void UseKeyboard()
    {
        Host.Settings.FallbackHotkeys = true;
        Host.Commit();
        Window?.Navigate("settings");
    }

    private void RecentChanged(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => OnPropertyChanged(nameof(NoRecent));
    protected override void HostChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged("");
    public override void Dispose() { Host.Recent.CollectionChanged -= RecentChanged; base.Dispose(); }
}

public sealed record ActionOption(TouchAction? Action, string Label);

public sealed partial class BindingRow : ObservableObject
{
    private readonly AppProfile _profile;
    private readonly string _key;
    private readonly Action _changed;

    public string Name { get; }
    public IReadOnlyList<ActionOption> Options { get; }

    public BindingRow(AppProfile profile, Zone zone, GestureKind kind, Action changed)
    {
        (_profile, _key, _changed) = (profile, AppProfile.Key(zone, kind), changed);
        Name = L.T(Labels.Of(kind));
        var options = new List<ActionOption>();
        if (profile.Id != DefaultProfiles.DefaultId) options.Add(new(null, L.T("Same as Everyday")));
        options.AddRange(Enum.GetValues<TouchAction>()
            .Where(a => a != TouchAction.ContinuousSeek || kind == GestureKind.LongPress)
            .Select(a => new ActionOption(a, L.T(Labels.Of(a)))));
        Options = options;
    }

    private GestureBinding? Current => _profile.Bindings.GetValueOrDefault(_key);

    public ActionOption Selected
    {
        get => Options.FirstOrDefault(o => o.Action == Current?.Action)
               ?? Options.First(o => o.Action == (_profile.Id == DefaultProfiles.DefaultId ? TouchAction.None : null));
        set
        {
            if (value.Action is null) _profile.Bindings.Remove(_key);
            else _profile.Bindings[_key] = new(value.Action.Value, value.Action == TouchAction.CustomShortcut ? Current?.Shortcut ?? "Ctrl+Z" : null);
            OnPropertyChanged("");
            _changed();
        }
    }

    public bool IsShortcut => Current?.Action == TouchAction.CustomShortcut;
    public bool ShortcutInvalid => IsShortcut && !Core.Shortcut.TryParse(ShortcutText, out _);
    public string ShortcutText
    {
        get => Current?.Shortcut ?? "";
        set { if (Current is { } c) { c.Shortcut = value; OnPropertyChanged(nameof(ShortcutInvalid)); _changed(); } }
    }
}

public sealed partial class GesturesViewModel : PageViewModel
{
    public static string? InitialProfileId { get; set; }

    [ObservableProperty] public partial Zone? SelectedZone { get; set; } = Zone.Left;
    [ObservableProperty] public partial AppProfile Profile { get; set; }

    public IReadOnlyList<AppProfile> Profiles => Host.Profiles;
    public ObservableCollection<BindingRow> Rows { get; } = [];
    public string ZoneTitle => L.T(Labels.Of(SelectedZone ?? Zone.Left));
    public ZoneSettings ZoneSettings => Host.Settings.Gestures[SelectedZone ?? Zone.Left];
    public bool GesturesOffInProfile => !Profile.GesturesEnabled;
    public Func<Zone, TouchAction> MainAction => z => new ProfileResolver(Host.Profiles).Resolve(Profile, z,
        z is Zone.Left or Zone.Right ? GestureKind.SwipeUp : GestureKind.SwipeRight).Action;

    public Option<ActivationMode>[] ActivationModes { get; } =
        [new(ActivationMode.EdgeStrips, L.T("Start at the trackpad's edge")), new(ActivationMode.HoldModifier, L.T("Hold Ctrl+Alt, then start at the edge"))];

    public GesturesViewModel(AppHost host) : base(host)
    {
        Profile = host.Profiles.FirstOrDefault(p => p.Id == InitialProfileId) ?? host.Profiles[0];
        InitialProfileId = null;
        Fill();
    }

    partial void OnSelectedZoneChanged(Zone? value) => Fill();
    partial void OnProfileChanged(AppProfile value) => Fill();

    private void Fill()
    {
        if (Profile is null) return;
        Rows.Clear();
        var zone = SelectedZone ?? Zone.Left;
        foreach (var k in Labels.KindsFor(zone)) Rows.Add(new BindingRow(Profile, zone, k, () => { Host.Commit(); OnPropertyChanged(nameof(MainAction)); }));
        OnPropertyChanged("");
    }

    [RelayCommand]
    private void Reset()
    {
        if (MessageBox.Show(Window!, L.T("Put every zone, distance and Everyday gesture back to its original setting?"), "TouchFlow",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        Host.ResetGestures();
        Window?.Reload();
    }
}

public sealed partial class ProfilesViewModel : PageViewModel
{
    public ObservableCollection<AppProfile> Profiles { get; }
    public ObservableCollection<string> Apps { get; } = [];
    public ObservableCollection<string> RunningApps { get; } = [];

    [ObservableProperty] public partial AppProfile Selected { get; set; }
    [ObservableProperty] public partial string? AppToAdd { get; set; }

    public bool IsDefault => Selected.Id == DefaultProfiles.DefaultId;
    public bool CanEditApps => !IsDefault;
    public bool HasNoApps => CanEditApps && Apps.Count == 0;

    public string Name
    {
        get => Selected.Name;
        set
        {
            if (string.IsNullOrWhiteSpace(value) || value == Selected.Name) return;
            Selected.Name = value.Trim();
            Host.Commit();
        }
    }

    public bool GesturesEnabled { get => Selected.GesturesEnabled; set { Selected.GesturesEnabled = value; Host.Commit(); } }

    public ProfilesViewModel(AppHost host) : base(host)
    {
        Profiles = new(host.Profiles);
        Selected = host.Profiles[0];
        Refresh();
    }

    partial void OnSelectedChanged(AppProfile value) { if (value != null) Refresh(); }

    private void Refresh()
    {
        Apps.Clear();
        foreach (var a in Selected.Apps.Order()) Apps.Add(a);
        RunningApps.Clear();
        foreach (var a in Host.Windows.GetWindows().Select(w => w.ProcessName).Where(n => n.Length > 0 && !Selected.Apps.Contains(n)).Distinct().Order()) RunningApps.Add(a);
        OnPropertyChanged("");
    }

    private void Assign(string name)
    {
        name = ProfileResolver.Normalize(name);
        if (name.Length == 0) return;
        // An app belongs to one profile.
        foreach (var p in Host.Profiles) p.Apps.Remove(name);
        Selected.Apps.Add(name);
        Host.Commit();
        Refresh();
    }

    partial void OnAppToAddChanged(string? value)
    {
        if (value is null) return;
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() => { Assign(value); AppToAdd = null; });
    }

    [RelayCommand]
    private void Browse()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = "Apps (*.exe)|*.exe", Title = L.T("Choose an app") };
        if (d.ShowDialog(Window) == true) Assign(Path.GetFileName(d.FileName));
    }

    [RelayCommand]
    private void RemoveApp(string app) { Selected.Apps.Remove(app); Host.Commit(); Refresh(); }

    [RelayCommand]
    private void Add()
    {
        var p = new AppProfile { Name = L.T("New profile") };
        Host.Profiles.Add(p);
        Profiles.Add(p);
        Host.Commit();
        Selected = p;
    }

    [RelayCommand]
    private void Delete()
    {
        if (IsDefault) return;
        if (MessageBox.Show(Window!, string.Format(L.T("Delete the profile “{0}”? Its apps go back to Everyday."), Selected.Name), "TouchFlow",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        var gone = Selected;
        Selected = Profiles[0];
        Host.Profiles.Remove(gone);
        Profiles.Remove(gone);
        Host.Commit();
    }

    [RelayCommand] private void EditGestures() => Window?.EditProfile(Selected.Id);
}

public sealed record MonitorRow(string Name, string Status);

public sealed partial class SystemViewModel : PageViewModel
{
    private readonly DispatcherTimer _mediaTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _loading;

    public ObservableCollection<MonitorRow> Monitors { get; } = [];
    [ObservableProperty] public partial string AudioDevice { get; private set; } = "";
    [ObservableProperty] public partial double Volume { get; set; }
    [ObservableProperty] public partial bool Muted { get; set; }
    [ObservableProperty] public partial double Brightness { get; set; }
    [ObservableProperty] public partial bool BrightnessSupported { get; private set; } = true;
    [ObservableProperty] public partial MediaSnapshot? Now { get; private set; }
    [ObservableProperty] public partial int OpenWindows { get; private set; }

    public string NowText => Now is { } n ? (n.Title.Length > 0 ? n.Title : n.App) : L.T("Nothing is playing");
    public string NowDetail => Now is { } n
        ? $"{n.App}, " + (n.Duration > TimeSpan.Zero ? $"{ActionDispatcher.FormatTime(n.Position.TotalSeconds)} / {ActionDispatcher.FormatTime(n.Duration.TotalSeconds)}" : L.T("no timeline"))
          + (n.CanSeek ? "" : ". " + L.T("Seeking isn't available for this content"))
        : L.T("Start a video or song in a browser or player");
    public bool HasMedia => Now != null;
    public bool CanSeek => Now?.CanSeek == true;
    public string PlayGlyph => Now?.IsPlaying == true ? Glyphs.Pause : Glyphs.Play;

    public SystemViewModel(AppHost host) : base(host)
    {
        // Only polls while this page is on screen.
        _mediaTimer.Tick += async (_, _) => await LoadMedia();
        _mediaTimer.Start();
        host.Actions.ActionExecuted += OnAction;
        _ = Load();
        _ = LoadMedia();
    }

    private void OnAction(TouchAction a, bool ok) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => _ = Load());

    private async Task Load()
    {
        var (device, volume, muted, level, monitors, windows) = await Task.Run(() =>
        {
            string d; double v = 0; var m = false;
            try { d = Host.Volume.DeviceName; v = Host.Volume.Volume; m = Host.Volume.Muted; }
            catch (Exception ex) { Host.Log.Warn($"No audio output: {ex.Message}"); d = L.T("No audio output"); }
            return (d, v, m, Host.Brightness.Get(), Host.Brightness.GetMonitors(), Host.Windows.GetWindows().Count);
        });
        _loading = true;
        (AudioDevice, Volume, Muted, OpenWindows) = (device, Math.Round(volume * 100), muted, windows);
        BrightnessSupported = level != null;
        Brightness = level ?? 0;
        Monitors.Clear();
        foreach (var x in monitors)
            Monitors.Add(new(x.IsInternal ? L.T("Built-in display") : x.Name, L.T(x.Supported ? "Supported" : "Doesn't allow software brightness control")));
        _loading = false;
    }

    private async Task LoadMedia()
    {
        Now = await Host.Media.GetSnapshotAsync();
        foreach (var p in new[] { nameof(NowText), nameof(NowDetail), nameof(HasMedia), nameof(CanSeek), nameof(PlayGlyph) }) OnPropertyChanged(p);
    }

    partial void OnVolumeChanged(double value) { if (!_loading) Try(() => Host.Volume.Volume = value / 100); }
    partial void OnMutedChanged(bool value) { if (!_loading) Try(() => Host.Volume.Muted = value); }

    private bool _brightnessBusy;
    async partial void OnBrightnessChanged(double value)
    {
        if (_loading || _brightnessBusy) return;
        _brightnessBusy = true;
        // Hardware is slower than the slider: keep applying the newest value until it catches up.
        double applied;
        do { applied = Brightness; await Task.Run(() => Host.Brightness.Set((int)applied)); } while (applied != Brightness);
        _brightnessBusy = false;
    }

    private void Try(Action a) { try { a(); } catch (Exception ex) { Host.Log.Error("Audio change failed", ex); } }

    [RelayCommand] private void Run(string action) => Host.Actions.Post(new GestureBinding(Enum.Parse<TouchAction>(action)));

    public override void Dispose()
    {
        _mediaTimer.Stop();
        Host.Actions.ActionExecuted -= OnAction;
        base.Dispose();
    }
}

public sealed partial class SettingsViewModel(AppHost host) : PageViewModel(host)
{
    public Option<string>[] Languages { get; } = L.Available.Select(l => new Option<string>(l.Code, l.Name)).ToArray();
    public Option<AppTheme>[] Themes { get; } = [new(AppTheme.Midnight, L.T("Midnight")), new(AppTheme.Light, L.T("Light")), new(AppTheme.System, L.T("Match Windows"))];
    public Option<OverlayPosition>[] Positions { get; } =
    [
        new(OverlayPosition.TopLeft, L.T("Top left")), new(OverlayPosition.TopCenter, L.T("Top center")), new(OverlayPosition.TopRight, L.T("Top right")),
        new(OverlayPosition.MiddleLeft, L.T("Middle left")), new(OverlayPosition.MiddleRight, L.T("Middle right")),
        new(OverlayPosition.BottomLeft, L.T("Bottom left")), new(OverlayPosition.BottomCenter, L.T("Bottom center")), new(OverlayPosition.BottomRight, L.T("Bottom right")),
    ];
    public string FallbackList { get; } = string.Join("\n", AppHost.FallbackShortcuts.Select(f => $"{f.Keys}   {L.T(Labels.Of(f.Action))}"));

    public bool LaunchAtStartup
    {
        get => SystemControls.StartupRegistration.IsEnabled();
        set { Host.SetStartup(value); OnPropertyChanged(); }
    }

    public string? HotkeyMessage => !Shortcut.TryParse(Host.Settings.ToggleHotkey, out var s) || s.Modifiers == 0
        ? L.T("Use a combination such as Ctrl+Alt+T") : Host.HotkeyProblem;

    protected override void HostChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(HotkeyMessage));

    [RelayCommand] private void PreviewOverlay() => Overlay.OverlayHost.Instance.Show(new(OverlayKind.Volume, "64%", "Volume", 0.64, Glyphs.VolumeMid));
}

public sealed record CheckRow(string Name, string Action, bool Done);
public sealed record CheckGroup(string Zone, IReadOnlyList<CheckRow> Rows);

public sealed partial class CompatibilityViewModel : PageViewModel
{
    [ObservableProperty] public partial IReadOnlyList<Capability> Capabilities { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<CheckGroup> Checks { get; private set; } = [];
    [ObservableProperty] public partial string Progress { get; private set; } = "";
    [ObservableProperty] public partial string? Saved { get; private set; }

    public CompatibilityViewModel(AppHost host) : base(host)
    {
        host.Engine.Signal += OnSignal;
        LoadChecks();
        _ = LoadCapabilities();
    }

    private async Task LoadCapabilities() => Capabilities = await Task.Run(() => CompatibilityReport.Capabilities(Host));

    private void OnSignal(GestureSignal s)
    {
        if (s.Phase == GesturePhase.Ended)
            // The host stores the check on another thread; give it a moment.
            Task.Delay(250).ContinueWith(_ => System.Windows.Application.Current?.Dispatcher.BeginInvoke(LoadChecks));
    }

    private void LoadChecks()
    {
        var seen = Host.Store.LoadChecks().Select(c => (c.Zone, c.Kind)).ToHashSet();
        var bindings = DefaultProfiles.StandardBindings();
        Checks = Enum.GetValues<Zone>().Select(z => new CheckGroup(L.T(Labels.Of(z)), Labels.KindsFor(z)
            .Where(k => bindings.ContainsKey(AppProfile.Key(z, k)))
            .Select(k => new CheckRow(L.T(Labels.Of(k)), L.T(Labels.Of(bindings[AppProfile.Key(z, k)].Action)), seen.Contains((z, k)))).ToArray())).ToArray();
        Progress = string.Format(L.T("{0} of {1} gestures seen on this trackpad"), Checks.Sum(c => c.Rows.Count(r => r.Done)), Checks.Sum(c => c.Rows.Count));
    }

    [RelayCommand]
    private void Export()
    {
        var d = new Microsoft.Win32.SaveFileDialog { FileName = "TouchFlow-compatibility.md", Filter = "Markdown (*.md)|*.md" };
        if (d.ShowDialog(Window) != true) return;
        try { File.WriteAllText(d.FileName, CompatibilityReport.Build(Host)); Saved = L.T("Report saved"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Saved = L.T("Couldn't save there. Choose another folder."); Host.Log.Error("Report export failed", ex); }
    }

    [RelayCommand] private void OpenLogs() => new SystemControls.WindowsShell(Host.Log).OpenUri(Host.Log.Folder);

    public override void Dispose() { Host.Engine.Signal -= OnSignal; base.Dispose(); }
}
