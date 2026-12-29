using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using TouchFlow.UI.ViewModels;
using TouchFlow.UI.Views;

namespace TouchFlow.UI;

public sealed record NavEntry(string Id, string Key, string Glyph) { public string Title => L.T(Key); }

public partial class MainWindow : Window
{
    private readonly AppHost _host;
    private NavEntry? _shown;

    public MainWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();
        DataContext = host;
        // Every page edits the host's settings through bindings that report back here.
        AddHandler(Binding.SourceUpdatedEvent, new EventHandler<DataTransferEventArgs>((_, _) => _host.Commit()));
        FillNav();
        Nav.SelectedIndex = 0;
        SourceInitialized += (_, _) =>
        {
            var round = 2;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, 4);
        };
        StateChanged += (_, _) => Frame.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default;
        L.Instance.PropertyChanged += OnLanguage;
        Closed += (_, _) => L.Instance.PropertyChanged -= OnLanguage;
    }

    private void OnLanguage(object? s, PropertyChangedEventArgs e)
    {
        var id = _shown?.Id ?? "overview";
        Dispatcher.BeginInvoke(() => { FillNav(); Navigate(id); });
    }

    private void FillNav() => Nav.ItemsSource = new NavEntry[]
    {
        new("overview", "Overview", "\uE80F"), new("gestures", "Gestures", "\uEFA5"), new("profiles", "App profiles", "\uE71D"),
        new("system", "System controls", "\uE9E9"), new("settings", "Settings", "\uE713"), new("compatibility", "Compatibility", "\uE9D9"),
    };

    public void Navigate(string id) => Nav.SelectedItem = Nav.Items.Cast<NavEntry>().FirstOrDefault(n => n.Id == id) ?? Nav.Items[0];

    /// <summary>Opens the gesture editor on a specific profile.</summary>
    public void EditProfile(string profileId)
    {
        GesturesViewModel.InitialProfileId = profileId;
        Navigate("gestures");
    }

    /// <summary>Rebuilds the current page after something replaced the data under it.</summary>
    public void Reload() { if (_shown is { } n) Show(n, animate: false); }

    private void OnNavigate(object sender, SelectionChangedEventArgs e) { if (Nav.SelectedItem is NavEntry n) Show(n, animate: true); }

    private void Show(NavEntry n, bool animate)
    {
        _shown = n;
        ((Host.Content as FrameworkElement)?.DataContext as IDisposable)?.Dispose();
        Host.Content = n.Id switch
        {
            "gestures" => new GesturesView { DataContext = new GesturesViewModel(_host) },
            "profiles" => new ProfilesView { DataContext = new ProfilesViewModel(_host) },
            "system" => new SystemView { DataContext = new SystemViewModel(_host) },
            "settings" => new SettingsView { DataContext = new SettingsViewModel(_host) },
            "compatibility" => new CompatibilityView { DataContext = new CompatibilityViewModel(_host) },
            _ => new OverviewView { DataContext = new OverviewViewModel(_host) },
        };
        Scroll.ScrollToTop();
        if (!animate || !SystemParameters.ClientAreaAnimation) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        PageSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    protected override void OnClosed(EventArgs e)
    {
        ((Host.Content as FrameworkElement)?.DataContext as IDisposable)?.Dispose();
        Host.Content = null;
        base.OnClosed(e);
    }

    private void OnMinimize(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object s, RoutedEventArgs e) => Close();

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint h, int attribute, ref int value, int size);
}
