using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TouchFlow.Core;
using TouchFlow.UI.Switcher;

namespace TouchFlow.UI.Overlay;

/// <summary>Click-through feedback bubble. It never takes focus, so the app underneath keeps working.</summary>
public partial class OverlayWindow : Window
{
    private const double TrackWidth = 218;
    private readonly DispatcherTimer _hide = new();
    private bool _visible;

    public OverlayWindow()
    {
        InitializeComponent();
        _hide.Tick += (_, _) => FadeOut();
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            const long transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
            SetWindowLongPtrW(h, -20, GetWindowLongPtrW(h, -20) | (nint)(transparent | toolWindow | noActivate));
        };
    }

    public void Present(OverlayMessage m, AppSettings settings)
    {
        var hasBar = m.Level is not null;
        Heading.Text = L.T(m.Title);
        // Volume and brightness read better with the caption beside the number.
        var caption = m.Kind is OverlayKind.Volume or OverlayKind.Brightness;
        Side.Text = caption ? L.T(m.Detail) : m.Kind == OverlayKind.Media && hasBar ? m.Detail : "";
        Detail.Text = Side.Text.Length > 0 ? "" : L.T(m.Detail);
        Detail.Visibility = Detail.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Track.Visibility = hasBar ? Visibility.Visible : Visibility.Collapsed;

        AppIcon.Source = m.App is null ? null : IconLoader.Get(m.App);
        Glyph.Text = AppIcon.Source != null ? "" : m.Glyph.Length > 0 ? m.Glyph : Glyphs.Apps;

        var fast = TimeSpan.FromMilliseconds(140);
        if (hasBar) Fill.BeginAnimation(WidthProperty, new DoubleAnimation(Math.Clamp(m.Level!.Value, 0, 1) * TrackWidth, _visible ? fast : TimeSpan.Zero) { EasingFunction = Ease });
        GlyphSpin.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(m.Kind == OverlayKind.Brightness ? m.Level.GetValueOrDefault() * 180 : 0, m.Kind == OverlayKind.Brightness ? fast : TimeSpan.Zero));

        _hide.Stop();
        if (!_visible)
        {
            _visible = true;
            Show();
            UpdateLayout();
            Place(settings.OverlayPosition);
            Animate(1, 0, 150);
        }
        if (!m.Sticky)
        {
            _hide.Interval = TimeSpan.FromMilliseconds(Math.Clamp(settings.OverlayMs, 500, 10000));
            _hide.Start();
        }
    }

    public void FadeOut()
    {
        _hide.Stop();
        if (!_visible) return;
        _visible = false;
        Animate(0, 8, 220, () => { if (!_visible) Hide(); });
    }

    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    private void Animate(double opacity, double y, int ms, Action? done = null)
    {
        var fade = new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease };
        if (done != null) fade.Completed += (_, _) => done();
        Root.BeginAnimation(OpacityProperty, fade);
        Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease });
    }

    private void Place(OverlayPosition position)
    {
        var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var handle = new WindowInteropHelper(this).Handle;
        // Move onto the target monitor first so WPF adopts its scale, then position in real pixels.
        SetWindowPos(handle, -1, area.Left, area.Top, 0, 0, 0x0001 | 0x0010);
        UpdateLayout();
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)(ActualWidth * scale), h = (int)(ActualHeight * scale), gap = (int)(16 * scale);
        var name = position.ToString();
        var x = name.EndsWith("Left") ? area.Left + gap : name.EndsWith("Right") ? area.Right - w - gap : area.Left + (area.Width - w) / 2;
        var y = name.StartsWith("Top") ? area.Top + gap : name.StartsWith("Bottom") ? area.Bottom - h - gap : area.Top + (area.Height - h) / 2;
        SetWindowPos(handle, -1, x, y, 0, 0, 0x0001 | 0x0010);
    }

    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint h, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
}

/// <summary>Lets any thread show feedback.</summary>
public sealed class OverlayHost : IOverlay
{
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly Func<AppSettings> _settings;
    private OverlayWindow? _window;

    public static OverlayHost Instance { get; private set; } = null!;

    public OverlayHost(Func<AppSettings> settings) { _settings = settings; Instance = this; }

    public void Show(OverlayMessage message) => _ui.BeginInvoke(() =>
    {
        var s = _settings();
        if (s.VisualFeedback) (_window ??= new OverlayWindow()).Present(message, s);
    });

    public void Hide() => _ui.BeginInvoke(() => _window?.FadeOut());
}
