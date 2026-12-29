using TouchFlow.GestureEngine;

namespace TouchFlow.Tests;

/// <summary>Synthetic touch frames against the recognizer. These prove the logic, not the hardware.</summary>
public class RecognizerTests
{
    private sealed class Policy : IGesturePolicy
    {
        public HashSet<(Zone, GestureKind)> Unassigned { get; } = [];
        private readonly ProfileResolver _r = new(DefaultProfiles.Create());
        public bool IsAssigned(Zone z, GestureKind k) =>
            !Unassigned.Contains((z, k)) && _r.Resolve(_r.ForApp(null), z, k).Action != TouchAction.None;
        public bool LongPressSlides(Zone z) => z == Zone.Top;
        public bool SwipeAdjusts(Zone z, GestureKind k) => z is Zone.Left or Zone.Right;
        public bool SwitchesApps(Zone z, GestureKind k) => z == Zone.Bottom;
    }

    /// <summary>A 111 x 63 mm pad reporting every 8 ms, like the Latitude 7420.</summary>
    private sealed class Pad
    {
        public readonly GestureSettings Settings = new();
        public readonly Policy Policy = new();
        public readonly GestureRecognizer Recognizer;
        public readonly List<GestureSignal> Signals = [];
        public bool EverHeldPointer;
        public long Now = 1000;

        public Pad()
        {
            Recognizer = new GestureRecognizer(new(111, 63), Settings, Policy);
            Recognizer.Signal += Signals.Add;
        }

        public void Frame(params (int Id, double X, double Y)[] fingers) => Raw(false, true, fingers);
        public void Raw(bool button, bool confident, params (int Id, double X, double Y)[] fingers)
        {
            Recognizer.Process(new(Now, fingers.Select(f => new Contact(f.Id, f.X, f.Y, true, confident)).ToArray(), button));
            EverHeldPointer |= Recognizer.HoldsPointer;
            Now += 8;
        }
        public void Lift() { Recognizer.Process(new(Now, [])); Now += 8; }

        public void Swipe(double x0, double y0, double x1, double y1, int ms, bool lift = true)
        {
            var n = Math.Max(2, ms / 8);
            for (var i = 0; i <= n; i++) Frame((1, x0 + (x1 - x0) * i / n, y0 + (y1 - y0) * i / n));
            if (lift) Lift();
        }
        public void Hold(double x, double y, int ms) { for (var t = 0; t < ms; t += 8) Frame((1, x, y)); }
        public void Wait(int ms) => Now += ms;
        public GestureSignal[] Ended => Signals.Where(s => s.Phase == GesturePhase.Ended).ToArray();
    }

    [Theory]
    [InlineData(6, 50, 6, 20, 300, Zone.Left, GestureKind.SwipeUp)]
    [InlineData(6, 15, 6, 45, 300, Zone.Left, GestureKind.SwipeDown)]
    [InlineData(105, 50, 105, 20, 300, Zone.Right, GestureKind.SwipeUp)]
    [InlineData(105, 15, 105, 45, 300, Zone.Right, GestureKind.SwipeDown)]
    [InlineData(70, 5, 40, 5, 300, Zone.Top, GestureKind.SwipeLeft)]
    [InlineData(40, 5, 70, 5, 300, Zone.Top, GestureKind.SwipeRight)]
    [InlineData(80, 5, 30, 5, 120, Zone.Top, GestureKind.FastSwipeLeft)]
    [InlineData(30, 5, 80, 5, 120, Zone.Top, GestureKind.FastSwipeRight)]
    [InlineData(70, 58, 40, 58, 200, Zone.Bottom, GestureKind.SwipeLeft)]
    [InlineData(40, 58, 70, 58, 200, Zone.Bottom, GestureKind.SwipeRight)]
    [InlineData(55, 60, 55, 30, 160, Zone.Bottom, GestureKind.SwipeUp)]
    public void Recognizes_each_swipe_exactly_once(double x0, double y0, double x1, double y1, int ms, Zone zone, GestureKind kind)
    {
        var p = new Pad();
        p.Swipe(x0, y0, x1, y1, ms);
        var end = Assert.Single(p.Ended);
        Assert.Equal((zone, kind), (end.Zone, end.Kind));
        Assert.True(p.EverHeldPointer);
        Assert.False(p.Recognizer.HoldsPointer);
    }

    [Theory]
    [InlineData(55, 30, 55, 10)]     // starts in the middle
    [InlineData(55, 30, 20, 30)]
    [InlineData(6, 30, 60, 30)]      // leaves the left edge into the pad, unassigned
    [InlineData(6, 50, 40, 20)]      // diagonal out of the left zone
    [InlineData(55, 5, 55, 40)]      // down from the top, unassigned
    [InlineData(105, 30, 60, 30)]
    public void Ordinary_pointing_is_never_taken_over(double x0, double y0, double x1, double y1)
    {
        foreach (var ms in new[] { 100, 300, 800 })
        {
            var p = new Pad();
            p.Swipe(x0, y0, x1, y1, ms);
            Assert.Empty(p.Signals);
            Assert.False(p.EverHeldPointer);
        }
    }

    [Fact]
    public void Slow_upward_pointing_from_the_bottom_edge_is_ignored()
    {
        var p = new Pad();
        p.Swipe(55, 60, 55, 25, 900);
        Assert.Empty(p.Signals);
    }

    [Theory]
    [InlineData(40, 58, 49, 58, 100)]    // a short nudge along the edge
    [InlineData(40, 58, 55, 58, 110)]    // a longer, quick nudge
    [InlineData(40, 58, 70, 58, 900)]    // slowly aiming the pointer along the edge
    [InlineData(40, 58, 70, 58, 350)]    // moving it at an everyday pace
    [InlineData(40, 58, 75, 44, 200)]    // quick, but drifting up into the pad
    [InlineData(75, 60, 40, 47, 200)]
    [InlineData(55, 60, 55, 28, 260)]    // moving the pointer up from the edge
    [InlineData(55, 60, 68, 30, 160)]
    public void Pointer_movement_from_the_bottom_edge_does_not_switch_apps(double x0, double y0, double x1, double y1, int ms)
    {
        var p = new Pad();
        p.Swipe(x0, y0, x1, y1, ms);
        Assert.Empty(p.Signals);
        Assert.False(p.EverHeldPointer);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]                  // a still finger may send no reports at all
    public void A_quick_move_that_settles_on_a_target_does_not_switch_apps(bool reportsWhileStill)
    {
        var p = new Pad();
        p.Swipe(40, 58, 70, 58, 160, lift: false);
        if (reportsWhileStill) p.Hold(70, 58, 600); else p.Wait(600);
        p.Lift();
        Assert.Empty(p.Ended);
        Assert.False(p.Recognizer.HoldsPointer);
    }

    [Fact]
    public void Curving_out_of_the_bottom_strip_does_not_switch_apps()
    {
        var p = new Pad();
        p.Swipe(35, 58, 65, 58, 160, lift: false);
        p.Swipe(65, 58, 75, 35, 120);
        Assert.Empty(p.Ended);
    }

    [Fact]
    public void Two_finger_tap_works_in_every_zone_and_claims_the_right_click()
    {
        foreach (var (a, b, zone) in new[] {
            ((X: 6.0, Y: 20.0), (X: 7.0, Y: 38.0), Zone.Left), ((105, 20), (104, 38), Zone.Right),
            ((45, 5), (62, 6), Zone.Top), ((45, 58), (62, 57), Zone.Bottom) })
        {
            var p = new Pad();
            p.Frame((1, a.X, a.Y));
            for (var i = 0; i < 9; i++) p.Frame((1, a.X, a.Y), (2, b.X, b.Y));
            Assert.True(p.Recognizer.ClaimsRightClick(p.Now));
            p.Frame((2, b.X, b.Y));
            p.Lift();
            var end = Assert.Single(p.Signals);
            Assert.Equal((zone, GestureKind.TwoFingerTap), (end.Zone, end.Kind));
            Assert.True(p.Recognizer.ClaimsRightClick(p.Now));
            Assert.False(p.Recognizer.ClaimsRightClick(p.Now + 500));
        }
    }

    [Fact]
    public void Two_finger_tap_in_the_middle_stays_a_right_click()
    {
        var p = new Pad();
        for (var i = 0; i < 10; i++) p.Frame((1, 50, 30), (2, 65, 31));
        Assert.False(p.Recognizer.ClaimsRightClick(p.Now));
        p.Lift();
        Assert.Empty(p.Signals);
    }

    [Fact]
    public void Two_finger_scrolling_along_an_edge_is_left_to_Windows()
    {
        var p = new Pad();
        for (var i = 0; i < 40; i++) p.Frame((1, 95, 50 - i), (2, 105, 50 - i));
        p.Lift();
        Assert.Empty(p.Signals);
        Assert.False(p.Recognizer.ClaimsRightClick(p.Now));
    }

    [Fact]
    public void Three_fingers_are_left_to_Windows()
    {
        var p = new Pad();
        for (var i = 0; i < 40; i++) p.Frame((1, 30 + i, 58), (2, 45 + i, 57), (3, 60 + i, 58));
        p.Lift();
        Assert.Empty(p.Signals);
    }

    [Fact]
    public void Long_press_fires_on_release_and_a_resting_thumb_does_not()
    {
        var p = new Pad();
        p.Hold(6, 30, 900);
        Assert.Empty(p.Signals);
        p.Lift();
        Assert.Equal(GestureKind.LongPress, Assert.Single(p.Signals).Kind);

        var resting = new Pad();
        resting.Hold(55, 58, 4000);
        resting.Lift();
        Assert.Empty(resting.Signals);
    }

    [Fact]
    public void Long_press_works_when_a_still_finger_sends_no_reports()
    {
        var p = new Pad();
        p.Frame((1, 6, 30));
        p.Wait(800);
        p.Recognizer.Tick(p.Now);
        p.Lift();
        Assert.Equal(GestureKind.LongPress, Assert.Single(p.Ended).Kind);
    }

    [Fact]
    public void Top_long_press_then_slide_scrubs_continuously()
    {
        var p = new Pad();
        p.Hold(50, 5, 800);
        Assert.Equal(GesturePhase.Began, p.Signals[0].Phase);
        p.Swipe(50, 5, 70, 5, 600);
        Assert.InRange(p.Signals.Sum(s => s.Delta), 19, 21);
        Assert.Equal(GestureKind.LongPress, Assert.Single(p.Ended).Kind);
    }

    [Theory]
    [InlineData(1, GestureKind.CircleClockwise)]
    [InlineData(-1, GestureKind.CircleCounterClockwise)]
    public void Circles_are_told_apart_from_swipes(int direction, GestureKind expected)
    {
        for (var startAngle = 0; startAngle < 360; startAngle += 30)
        {
            var p = new Pad();
            for (var a = 0; a <= 720; a += 8)
            {
                var r = (startAngle + direction * a) * Math.PI / 180;
                p.Frame((1, 8 + 5 * Math.Cos(r), 30 + 5 * Math.Sin(r)));
            }
            p.Lift();
            Assert.True(p.Ended.Length == 1 && p.Ended[0].Kind == expected, $"start {startAngle}: {string.Join(",", p.Signals.Select(s => s.Kind).Distinct())}");
            Assert.True(Math.Abs(p.Signals.Sum(s => s.Delta)) > 300);
        }
    }

    [Fact]
    public void Slide_reports_movement_after_capture_and_can_reverse()
    {
        var p = new Pad();
        p.Swipe(6, 50, 6, 20, 300, lift: false);
        var up = p.Signals.Sum(s => s.Delta);
        Assert.InRange(up, 20, 24);                          // 30 mm minus the capture distance
        p.Swipe(6, 20, 6, 30, 200);
        Assert.InRange(p.Signals.Sum(s => s.Delta), up - 11, up - 9);
        Assert.Single(p.Ended);
    }

    [Fact]
    public void Sliding_back_cancels_a_one_shot_swipe()
    {
        var p = new Pad();
        p.Swipe(40, 58, 70, 58, 200, lift: false);
        p.Swipe(70, 58, 42, 58, 200);
        Assert.Empty(p.Ended);
        Assert.Equal(GesturePhase.Cancelled, p.Signals[^1].Phase);
    }

    [Fact]
    public void Clicks_and_palms_are_ignored()
    {
        var click = new Pad();
        for (var i = 0; i < 30; i++) click.Raw(true, true, (1, 6, 50 - i));
        click.Lift();
        Assert.Empty(click.Signals);

        var palm = new Pad();
        for (var i = 0; i < 30; i++) palm.Raw(false, false, (1, 6, 50 - i));
        palm.Lift();
        Assert.Empty(palm.Signals);
    }

    [Fact]
    public void Cooldown_blocks_an_immediate_second_gesture_only()
    {
        var p = new Pad();
        p.Settings.CooldownMs = 300;
        p.Swipe(40, 58, 70, 58, 200);
        p.Swipe(40, 58, 70, 58, 200);
        Assert.Single(p.Ended);
        p.Wait(400);
        p.Swipe(40, 58, 70, 58, 200);
        Assert.Equal(2, p.Ended.Length);
    }

    [Fact]
    public void Sensitivity_changes_the_distance_needed()
    {
        var normal = new Pad();
        normal.Swipe(6, 40, 6, 35, 100);
        Assert.Empty(normal.Signals);

        var sensitive = new Pad();
        sensitive.Settings.Left.Sensitivity = 2;
        sensitive.Swipe(6, 40, 6, 35, 100);
        Assert.Single(sensitive.Ended);
    }

    [Fact]
    public void Disabled_zones_and_unassigned_gestures_do_nothing()
    {
        var p = new Pad();
        p.Settings.Left.Enabled = false;
        p.Swipe(6, 50, 6, 20, 300);
        Assert.Empty(p.Signals);

        var q = new Pad();
        foreach (var k in Enum.GetValues<GestureKind>()) q.Policy.Unassigned.Add((Zone.Left, k));
        q.Swipe(6, 50, 6, 20, 300);
        Assert.False(q.EverHeldPointer);
    }

    [Fact]
    public void Corners_belong_to_the_nearer_edge()
    {
        var p = new Pad();
        Assert.Equal(Zone.Left, p.Recognizer.ZoneAt(1, 8));
        Assert.Equal(Zone.Top, p.Recognizer.ZoneAt(12, 1));
        Assert.Null(p.Recognizer.ZoneAt(55, 31));
    }

    [Fact]
    public void Hybrid_reports_are_joined_into_one_frame()
    {
        var a = new FrameAssembler();
        Assert.Null(a.Add(3, [new(1, 1, 1), new(2, 2, 2)], false, 0));
        Assert.Equal(3, a.Add(0, [new(3, 3, 3), new(0, 0, 0)], false, 1)!.Contacts.Count);
        Assert.Empty(a.Add(0, [], false, 2)!.Contacts);
        Assert.Single(a.Add(1, [new(1, 1, 1), new(0, 0, 0), new(0, 0, 0)], false, 3)!.Contacts);
    }
}
