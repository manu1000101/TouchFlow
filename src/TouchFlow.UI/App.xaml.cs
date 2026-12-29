using System.IO;
using System.Windows;

namespace TouchFlow.UI;

public partial class App : Application
{
    private Mutex? _single;
    private EventWaitHandle? _showRequest;
    private RegisteredWaitHandle? _showWait;
    private AppHost? _host;
    private TrayIcon? _tray;
    private MainWindow? _window;

    /// <summary>
    /// --background            start in the tray (used by "Start with Windows")
    /// --diagnose [file]       write the hardware compatibility report and exit
    /// --data [folder]         keep settings and logs somewhere else (portable use, testing)
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args.ToList();
        string? After(string name) { var i = args.IndexOf(name); return i >= 0 && i + 1 < args.Count ? args[i + 1] : null; }
        var data = After("--data") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TouchFlow");

        if (args.Contains("--diagnose"))
        {
            _host = new AppHost(data);
            File.WriteAllText(After("--diagnose") ?? "TouchFlow-compatibility.md", CompatibilityReport.Build(_host));
            Shutdown(0);
            return;
        }

        _single = new Mutex(true, "TouchFlow.SingleInstance", out var first);
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, "TouchFlow.ShowDashboard");
        if (!first) { _showRequest.Set(); Shutdown(0); return; }
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showRequest, (_, _) => Dispatcher.BeginInvoke(() => ShowDashboard(null)), null, -1, false);

        DispatcherUnhandledException += (_, x) => { _host?.Log.Error("Unexpected error", x.Exception); x.Handled = _host != null; };
        AppDomain.CurrentDomain.UnhandledException += (_, x) => _host?.Log.Error("Fatal error", x.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, x) => { _host?.Log.Error("Background error", x.Exception); x.SetObserved(); };

        try
        {
            _host = new AppHost(data);
            ThemeManager.Apply(_host.Settings.Theme);
            _host.Start();
            _tray = new TrayIcon(_host, ShowDashboard, Quit);
        }
        catch (Exception ex)
        {
            _host?.Log.Error("Startup failed", ex);
            MessageBox.Show($"TouchFlow couldn't start.\n\n{ex.Message}", "TouchFlow", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        if (!args.Contains("--background")) ShowDashboard(After("--page"));
    }

    private void ShowDashboard(string? page)
    {
        if (_window is null)
        {
            _window = new MainWindow(_host!);
            // Drop the whole window when it closes: in the background TouchFlow keeps only the engine in memory.
            _window.Closed += (_, _) =>
            {
                _window = null;
                if (!_host!.Settings.MinimizeToTray) Quit();
                else GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            };
        }
        if (page != null) _window.Navigate(page);
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private bool _quitting;
    private async void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        _tray?.Dispose();
        _window?.Close();
        if (_host != null) await _host.DisposeAsync();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showWait?.Unregister(null);
        _single?.Dispose();
        base.OnExit(e);
    }
}
