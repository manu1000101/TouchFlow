namespace TouchFlow.Core;

public interface ILog
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? ex = null);
}

public interface IVolumeController
{
    /// <summary>0..1</summary>
    double Volume { get; set; }
    bool Muted { get; set; }
    string DeviceName { get; }
}

public interface IBrightnessController
{
    IReadOnlyList<MonitorBrightness> GetMonitors();
    /// <summary>Percent of the main controllable display, or null when no display supports it.</summary>
    int? Get();
    bool Set(int percent);
}

public interface IMediaController
{
    Task<MediaSnapshot?> GetSnapshotAsync();
    Task<MediaResult> SeekByAsync(TimeSpan offset);
    Task<MediaResult> PlayPauseAsync();
    Task<MediaResult> SkipAsync(bool next);
}

public interface IAppSwitcher
{
    IReadOnlyList<AppWindow> GetWindows();
    AppWindow? Cycle(int direction);
    bool Activate(AppWindow window);
}

/// <summary>The on-screen switcher panel.</summary>
public interface ISwitcherView
{
    bool IsOpen { get; }
    void Open(bool showAll);
    void Move(int direction);
    void Commit();
}

public interface IShell
{
    void OpenUri(string uri);
    bool SendShortcut(string shortcut);
}

public enum OverlayKind { Volume, Brightness, Media, App, Info }

public sealed record OverlayMessage(
    OverlayKind Kind, string Title, string Detail = "", double? Level = null,
    string Glyph = "", AppWindow? App = null, bool Sticky = false);

public interface IOverlay
{
    void Show(OverlayMessage message);
    void Hide();
}
