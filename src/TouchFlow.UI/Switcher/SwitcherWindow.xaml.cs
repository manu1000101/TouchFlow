using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TouchFlow.AppSwitcher;
using TouchFlow.Core;

namespace TouchFlow.UI.Switcher;

public sealed record SwitcherTile(AppWindow Window, ImageSource? Icon);

public partial class SwitcherWindow : Window
{
    private readonly WindowSwitcher _switcher;
    private readonly List<(nint Thumb, FrameworkElement Slot, nint Source)> _thumbs = [];
    private bool _closing;

    public SwitcherWindow(WindowSwitcher switcher, IReadOnlyList<AppWindow> windows, bool showAll)
    {
        InitializeComponent();
        _switcher = switcher;
        var area = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        Left = area.Left; Top = area.Top;                       // adopt the right monitor before measuring
        Tiles.ItemsSource = windows.Take(showAll ? 200 : 5).Select(w => new SwitcherTile(w, IconLoader.Get(w))).ToArray();
        // Start on the window behind the current one, like Alt+Tab.
        Tiles.SelectedIndex = windows.Count > 1 ? 1 : 0;

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            var round = 2;
            DwmSetWindowAttribute(h, 33, ref round, 4);          // rounded corners on Windows 11; ignored on 10
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            const double tile = 234;
            var columns = Math.Clamp((int)((area.Width / scale - 100) / tile), 1, 5);
            Tiles.MaxWidth = columns * tile + 12;
            MaxHeight = area.Height / scale * 0.85;
        };
        Loaded += (_, _) =>
        {
            Center(area);
            AddPreviews();
            Activate();
            Tiles.Focus();
            (Tiles.ItemContainerGenerator.ContainerFromIndex(Tiles.SelectedIndex) as ListBoxItem)?.Focus();
        };
        Deactivated += (_, _) => CloseOnce();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) CloseOnce();
            else if (e.Key is Key.Enter or Key.Space) { Commit(); e.Handled = true; }
        };
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(Tiles, (DependencyObject)e.OriginalSource) is ListBoxItem) Commit();
        };
        Closed += (_, _) => { foreach (var t in _thumbs) DwmUnregisterThumbnail(t.Thumb); };
        Tiles.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => LayoutPreviews()));
    }

    public void Move(int direction)
    {
        var n = Tiles.Items.Count;
        if (n == 0) return;
        Tiles.SelectedIndex = ((Tiles.SelectedIndex + direction) % n + n) % n;
        Tiles.ScrollIntoView(Tiles.SelectedItem);
    }

    public void Commit()
    {
        if (_closing) return;
        var target = (Tiles.SelectedItem as SwitcherTile)?.Window;
        // Activate while we still own the foreground; Windows allows the hand-over then.
        if (target != null) _switcher.Activate(target);
        CloseOnce();
    }

    private void CloseOnce() { if (!_closing) { _closing = true; Close(); } }

    private void Center(System.Drawing.Rectangle area)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        SetWindowPos(new WindowInteropHelper(this).Handle, -1,
            area.Left + (int)(area.Width - ActualWidth * scale) / 2, area.Top + (int)(area.Height - ActualHeight * scale) / 2, 0, 0, 0x0001);
    }

    private void AddPreviews()
    {
        var own = new WindowInteropHelper(this).Handle;
        for (var i = 0; i < Tiles.Items.Count; i++)
        {
            var source = ((SwitcherTile)Tiles.Items[i]!).Window.Handle;
            // A minimized window has no current picture; its icon stays in the slot.
            if (IsIconic(source) || Tiles.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem item || FindSlot(item) is not { } slot) continue;
            if (DwmRegisterThumbnail(own, source, out var thumb) == 0) _thumbs.Add((thumb, slot, source));
        }
        LayoutPreviews();
    }

    private void LayoutPreviews()
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        foreach (var (thumb, slot, _) in _thumbs)
        {
            if (DwmQueryThumbnailSourceSize(thumb, out var size) != 0 || size.W <= 0 || size.H <= 0) continue;
            var o = slot.TransformToAncestor(this).Transform(new System.Windows.Point());
            var fit = Math.Min(slot.ActualWidth / size.W, slot.ActualHeight / size.H);
            double w = size.W * fit, h = size.H * fit, x = o.X + (slot.ActualWidth - w) / 2, y = o.Y + (slot.ActualHeight - h) / 2;
            var visible = y >= 0 && y + h <= ActualHeight;
            var p = new THUMBNAIL_PROPERTIES
            {
                Flags = 0x1 | 0x4 | 0x8,                         // destination, opacity, visible
                Destination = new RECT { L = (int)(x * scale), T = (int)(y * scale), R = (int)((x + w) * scale), B = (int)((y + h) * scale) },
                Opacity = 255, Visible = visible ? 1 : 0
            };
            DwmUpdateThumbnailProperties(thumb, ref p);
        }
    }

    private static FrameworkElement? FindSlot(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Border { Tag: "preview" } b) return b;
            if (FindSlot(child) is { } found) return found;
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int W, H; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct THUMBNAIL_PROPERTIES { public int Flags; public RECT Destination, Source; public byte Opacity; public int Visible, ClientOnly; }
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(nint dest, nint src, out nint thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(nint thumb);
    [DllImport("dwmapi.dll")] private static extern int DwmQueryThumbnailSourceSize(nint thumb, out SIZE size);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(nint thumb, ref THUMBNAIL_PROPERTIES p);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint h, int attribute, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
}

public sealed class SwitcherHost(WindowSwitcher switcher) : ISwitcherView
{
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private volatile SwitcherWindow? _window;

    public bool IsOpen => _window != null;

    public void Open(bool showAll)
    {
        var windows = switcher.GetWindows();
        _ui.Invoke(() =>
        {
            _window?.Close();
            if (windows.Count == 0) return;
            var w = new SwitcherWindow(switcher, windows, showAll);
            w.Closed += (_, _) => { if (_window == w) _window = null; };
            _window = w;
            w.Show();
        });
        // Taking focus from a background process needs the same courtesy input as any other switch.
        if (_window is { } open) _ui.BeginInvoke(() => switcher.Activate(new(new WindowInteropHelper(open).Handle, 0, "", "", "", null)));
    }

    public void Move(int direction) => _ui.BeginInvoke(() => _window?.Move(direction));
    public void Commit() => _ui.BeginInvoke(() => _window?.Commit());
}
