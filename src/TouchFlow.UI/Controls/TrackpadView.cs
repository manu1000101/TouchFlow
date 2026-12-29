using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using TouchFlow.Core;
using Point = System.Windows.Point;

namespace TouchFlow.UI.Controls;

/// <summary>
/// Drawing of the physical trackpad to scale. Finger dots come from the real input stream, and the zone
/// borders are exactly the ones the recognizer uses.
/// </summary>
public sealed class TrackpadView : FrameworkElement
{
    public static readonly DependencyProperty SelectedZoneProperty = DependencyProperty.Register(nameof(SelectedZone), typeof(Zone?), typeof(TrackpadView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    private static readonly Typeface UiFace = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface IconFace = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private TouchFrame? _frame;
    private Zone? _active, _hover;
    private int _pending;
    private long _lastPaint;
    private readonly DrawingVisual _dots = new();
    private Brush? _glow;

    /// <summary>Zones respond to clicks and arrow keys.</summary>
    public bool Selectable { get; set; }
    public Func<Zone, TouchAction>? MainAction { get; set; }

    public Zone? SelectedZone { get => (Zone?)GetValue(SelectedZoneProperty); set => SetValue(SelectedZoneProperty, value); }

    private static SurfaceSize Pad => AppHost.Current.Engine.Touchpads.Count > 0 ? AppHost.Current.Engine.Touchpads[0].Size : new(105, 65);
    private static GestureSettings Settings => AppHost.Current.Settings.Gestures;

    public TrackpadView()
    {
        AddVisualChild(_dots);
        IsVisibleChanged += (_, _) =>
        {
            AppHost.Current.Engine.Frame -= OnFrame;
            if (IsVisible) AppHost.Current.Engine.Frame += OnFrame;
        };
        Unloaded += (_, _) => AppHost.Current.Engine.Frame -= OnFrame;
        L.Instance.PropertyChanged += (_, _) => InvalidateVisual();
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _dots;

    /// <summary>Runs on the input thread. Pads report faster than the screen refreshes, so extra frames are dropped here.</summary>
    private void OnFrame(TouchFrame frame, Zone? active)
    {
        var zoneChanged = active != _active;
        (_frame, _active) = (frame, active);
        var lifted = frame.Contacts.All(c => !c.Tip);
        if (!zoneChanged && !lifted && Environment.TickCount64 - _lastPaint < 15) return;
        _lastPaint = Environment.TickCount64;
        if (Interlocked.Exchange(ref _pending, 1) == 0)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
            {
                _pending = 0;
                if (_active != _drawnActive) InvalidateVisual();
                PaintDots();
            });
    }

    private Zone? _drawnActive;

    /// <summary>Fingers live on their own layer so moving them never repaints the pad underneath.</summary>
    private void PaintDots()
    {
        using var dc = _dots.RenderOpen();
        if (_frame is not { } f) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), 18, 18));
        foreach (var c in f.Contacts)
        {
            if (!c.Tip) continue;
            if (_glow is null)
            {
                var cyan = ((SolidColorBrush)Res("Cyan")).Color;
                _glow = new RadialGradientBrush(Color.FromArgb(150, cyan.R, cyan.G, cyan.B), Color.FromArgb(0, cyan.R, cyan.G, cyan.B));
                _glow.Freeze();
            }
            var p = new Point(c.X / Pad.WidthMm * ActualWidth, c.Y / Pad.HeightMm * ActualHeight);
            dc.DrawEllipse(_glow, null, p, 34, 34);
            dc.DrawEllipse(Res("Cyan"), DotEdge, p, 9, 9);
        }
    }

    private static readonly Pen DotEdge = CreateEdge();
    private static Pen CreateEdge() { var p = new Pen(Brushes.White, 2); p.Freeze(); return p; }
    protected override Size MeasureOverride(Size available)
    {
        var w = double.IsInfinity(available.Width) ? 480 : available.Width;
        var h = w * Pad.HeightMm / Pad.WidthMm;
        if (h > available.Height) { h = available.Height; w = h * Pad.WidthMm / Pad.HeightMm; }
        return new Size(w, h);
    }

    private Brush Res(string key) => (Brush)FindResource(key);

    private (Point[] Outline, Rect Inner) Geometry(Zone z)
    {
        double w = ActualWidth, h = ActualHeight;
        double Size(Zone q) => Settings[q].Enabled ? Settings[q].Size : 0;
        var inner = new Rect(new Point(w * Size(Zone.Left), h * Size(Zone.Top)), new Point(w * (1 - Size(Zone.Right)), h * (1 - Size(Zone.Bottom))));
        Point tl = new(0, 0), tr = new(w, 0), br = new(w, h), bl = new(0, h);
        return (z switch
        {
            Zone.Left => [tl, inner.TopLeft, inner.BottomLeft, bl],
            Zone.Right => [tr, br, inner.BottomRight, inner.TopRight],
            Zone.Top => [tl, tr, inner.TopRight, inner.TopLeft],
            _ => [bl, inner.BottomLeft, inner.BottomRight, br]
        }, inner);
    }

    private static StreamGeometry Shape(Point[] p)
    {
        var g = new StreamGeometry();
        using (var c = g.Open()) { c.BeginFigure(p[0], true, true); c.PolyLineTo(p.Skip(1).ToArray(), true, true); }
        g.Freeze();
        return g;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 10) return;
        _drawnActive = _active;
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        var radius = 18.0;
        dc.PushClip(new RectangleGeometry(bounds, radius, radius));
        dc.DrawRectangle(Res("PadSurface"), null, bounds);

        foreach (var z in Enum.GetValues<Zone>())
        {
            if (!Settings[z].Enabled) continue;
            var (points, _) = Geometry(z);
            var strong = _active == z || SelectedZone == z;
            dc.PushOpacity(strong ? 1 : _hover == z ? 0.75 : 0.42);
            dc.DrawGeometry(Res("AccentSoft"), new Pen(Res(strong ? "Cyan" : "Accent"), strong ? 2 : 1), Shape(points));
            dc.Pop();
            Caption(dc, z, points, strong);
        }

        dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(Res("CardStroke"), 1.5), bounds, radius, radius);
        if (IsKeyboardFocused) dc.DrawRoundedRectangle(null, new Pen(Res("Cyan"), 2), bounds, radius, radius);
    }

    private void Caption(DrawingContext dc, Zone z, Point[] p, bool strong)
    {
        var action = MainAction?.Invoke(z) ?? TouchAction.None;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var brush = Res(strong ? "Text" : "Dim");
        var icon = new FormattedText(action == TouchAction.None ? "\uE711" : Labels.GlyphOf(action), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, IconFace, 17, Res("Cyan"), dpi);
        var text = new FormattedText(L.T(Labels.Category(action)), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, UiFace, 12, brush, dpi);
        double cx = p.Average(q => q.X), cy = p.Average(q => q.Y);
        if (z is Zone.Top or Zone.Bottom)
        {
            var total = icon.Width + 8 + text.Width;
            dc.DrawText(icon, new Point(cx - total / 2, cy - icon.Height / 2));
            dc.DrawText(text, new Point(cx - total / 2 + icon.Width + 8, cy - text.Height / 2));
        }
        else
        {
            dc.DrawText(icon, new Point(cx - icon.Width / 2, cy - icon.Height - 2));
            var room = Math.Abs(p[1].X - p[0].X);
            if (room < 5) room = Math.Abs(p[2].X - p[0].X);
            if (text.Width < room - 6) dc.DrawText(text, new Point(cx - text.Width / 2, cy + 4));
        }
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters h) => new PointHitTestResult(this, h.HitPoint);

    private Zone? ZoneAt(Point p) => Enum.GetValues<Zone>().Where(z => Settings[z].Enabled && Shape(Geometry(z).Outline).FillContains(p)).Cast<Zone?>().FirstOrDefault();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!Selectable) return;
        var z = ZoneAt(e.GetPosition(this));
        Cursor = z is null ? Cursors.Arrow : Cursors.Hand;
        if (z != _hover) { _hover = z; InvalidateVisual(); }
    }

    protected override void OnMouseLeave(MouseEventArgs e) { _hover = null; InvalidateVisual(); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (Selectable && ZoneAt(e.GetPosition(this)) is { } z) { SelectedZone = z; Focus(); }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        Zone? z = e.Key switch { Key.Left => Zone.Left, Key.Right => Zone.Right, Key.Up => Zone.Top, Key.Down => Zone.Bottom, _ => null };
        if (Selectable && z != null) { SelectedZone = z; e.Handled = true; }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
}
