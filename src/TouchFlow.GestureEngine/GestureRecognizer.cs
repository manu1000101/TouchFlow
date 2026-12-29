using TouchFlow.Core;

namespace TouchFlow.GestureEngine;

/// <summary>What the current profile does with a gesture. The recognizer ignores anything unassigned.</summary>
public interface IGesturePolicy
{
    bool IsAssigned(Zone zone, GestureKind kind);
    /// <summary>True when a long press starts a slide (continuous seek) instead of firing on release.</summary>
    bool LongPressSlides(Zone zone);
    /// <summary>True when the swipe adjusts a level as it moves (volume, brightness) rather than firing once.</summary>
    bool SwipeAdjusts(Zone zone, GestureKind kind);
    /// <summary>True when the swipe changes which window is in front, so it must be an unmistakable flick.</summary>
    bool SwitchesApps(Zone zone, GestureKind kind);
}

/// <summary>
/// Pure state machine: touch frames in, gesture signals out. No Windows calls, so it is fully unit-testable.
/// Not thread-safe; the input thread owns it.
/// </summary>
public sealed class GestureRecognizer
{
    private enum State { Idle, Candidate, TwoFinger, Swipe, Circle, Pressed, PressSlide, Ignored }

    private const double TapSlopMm = 2.5;
    private const double PressSlopMm = 1.5;
    private const int JoinWindowMs = 120;        // second finger must land this soon after the first
    private const int RestingFingerMs = 2500;    // longer than this is a resting thumb, not a press
    private const int CandidateTimeoutMs = 1500;
    private const int RightClickGraceMs = 400;
    private const double AxisRatio = 1.7;        // how much a swipe must favour its axis
    private const double Straightness = 0.9;
    private const double CircleStartDegrees = 250;
    private const double CircleMaxSizeMm = 32;
    private const double InwardMinSpeed = 120;
    private const double OneShotDistance = 1.7;  // extra travel before a swipe that fires once is accepted
    private const double OneShotMinSpeed = 60;   // slower than this is somebody aiming the pointer

    // Switching apps takes a flick: long, quick, straight, inside the strip, and lifted without settling.
    private const double FlickDistance = 2.6;
    private const double FlickMinSpeed = 120;
    private const double FlickInwardMinSpeed = 160;
    private const double FlickAxisRatio = 3;
    private const int FlickMaxMs = 450;          // from first movement to lift; pointing ends with a pause

    private readonly SurfaceSize _pad;
    private State _state;
    private Zone? _zone;
    private int _id;
    private Contact _origin, _origin2, _last;
    private long _start, _moveStart, _cooldownUntil, _swallowRightUntil;
    private double _path, _turned, _emittedTurn, _peak, _total;
    private Contact _segment;                    // last resampled point for path and turning
    private double _segmentAngle = double.NaN;
    private double _minX, _maxX, _minY, _maxY;
    private GestureKind _kind;
    private double _speed;
    private bool _flick, _flickAlongEdge;

    public GestureRecognizer(SurfaceSize pad, GestureSettings settings, IGesturePolicy policy)
        => (_pad, Settings, Policy) = (pad, settings, policy);

    public GestureSettings Settings { get; set; }
    public IGesturePolicy Policy { get; set; }
    public event Action<GestureSignal>? Signal;

    /// <summary>The pointer should stay put because a one-finger gesture owns the finger.</summary>
    public bool HoldsPointer => _state is State.Swipe or State.Circle or State.PressSlide;

    /// <summary>A two-finger tap in a zone is ours; Windows would otherwise turn it into a right-click.</summary>
    public bool ClaimsRightClick(long now) => _state == State.TwoFinger || now < _swallowRightUntil;

    public bool IsBusy => _state is not (State.Idle or State.Ignored);
    public Zone? ActiveZone => IsBusy ? _zone : null;

    public Zone? ZoneAt(double x, double y)
    {
        (Zone Zone, double Depth)? best = null;
        void Consider(Zone z, double distance, double extent)
        {
            var s = Settings[z];
            if (!s.Enabled) return;
            var depth = distance / (extent * s.Size);           // 0 at the edge, 1 at the inner border
            if (depth <= 1 && (best is null || depth < best.Value.Depth)) best = (z, depth);
        }
        Consider(Zone.Left, x, _pad.WidthMm);
        Consider(Zone.Right, _pad.WidthMm - x, _pad.WidthMm);
        Consider(Zone.Top, y, _pad.HeightMm);
        Consider(Zone.Bottom, _pad.HeightMm - y, _pad.HeightMm);
        return best?.Zone;
    }

    public void Process(TouchFrame frame)
    {
        var active = frame.Contacts.Where(c => c.Tip).ToArray();
        var now = frame.TimeMs;

        if (active.Length == 0) { Lift(now); return; }
        if (_state == State.Ignored) return;
        if (frame.ButtonDown || active.Any(c => !c.Confident)) { Abort(); return; }

        switch (_state)
        {
            case State.Idle: Land(active, now); break;
            case State.Candidate: Consider(active, now); break;
            case State.TwoFinger: WatchTap(active, now); break;
            case State.Swipe: case State.Circle: case State.PressSlide: Follow(active, now); break;
            case State.Pressed:
                if (active.Length != 1 || Distance(active[0], _origin) > TapSlopMm || now - _start > RestingFingerMs) Abort();
                break;
        }
    }

    /// <summary>Lets a perfectly still finger become a long press even when the pad stops sending reports.</summary>
    public void Tick(long now)
    {
        if (_state == State.Candidate) CheckLongPress(now);
    }

    public void Reset() { Abort(); _state = State.Idle; }

    private void Land(Contact[] active, long now)
    {
        _start = _moveStart = now;
        _state = State.Ignored;
        if (now < _cooldownUntil) return;

        if (active.Length == 1)
        {
            var c = active[0];
            _zone = ZoneAt(c.X, c.Y);
            _id = c.Id;
            _origin = _last = _segment = c;
            _path = _turned = _peak = _total = _emittedTurn = _speed = 0;
            _segmentAngle = double.NaN;
            (_minX, _maxX, _minY, _maxY) = (c.X, c.X, c.Y, c.Y);
            // Outside every zone the finger can still be half of a two-finger tap; Consider drops it quickly.
            _state = State.Candidate;
        }
        else if (active.Length == 2) TryTwoFinger(active[0], active[1]);
    }

    private void TryTwoFinger(Contact a, Contact b)
    {
        _state = State.Ignored;
        // Fingers are wider than a strip, so accept the pair when either finger is in the zone
        // and the point between them is within one and a half strips of the edge.
        if ((ZoneAt(a.X, a.Y) ?? ZoneAt(b.X, b.Y)) is not { } zone) return;
        double mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2;
        var limit = 1.5 * Settings[zone].Size;
        var depth = zone switch
        {
            Zone.Left => mx / _pad.WidthMm,
            Zone.Right => 1 - mx / _pad.WidthMm,
            Zone.Top => my / _pad.HeightMm,
            _ => 1 - my / _pad.HeightMm
        };
        if (depth > limit || !Policy.IsAssigned(zone, GestureKind.TwoFingerTap)) return;
        (_zone, _origin, _origin2, _state) = (zone, a, b, State.TwoFinger);
    }

    private void WatchTap(Contact[] active, long now)
    {
        var moved = active.Any(c =>
            c.Id == _origin.Id ? Distance(c, _origin) > TapSlopMm :
            c.Id == _origin2.Id ? Distance(c, _origin2) > TapSlopMm : true);
        if (active.Length > 2 || moved || now - _start > Settings.TapMaxMs) Abort();
    }

    private void Consider(Contact[] active, long now)
    {
        if (active.Length == 2)
        {
            var first = active.FirstOrDefault(c => c.Id == _id);
            var second = active.First(c => c.Id != _id);
            if (now - _start <= JoinWindowMs && Distance(first, _origin) <= TapSlopMm) TryTwoFinger(first, second);
            else Abort();
            return;
        }
        if (active.Length > 2 || active[0].Id != _id) { Abort(); return; }

        var c = active[0];
        if (_zone is not { } zone)
        {
            if (now - _start > JoinWindowMs || Distance(c, _origin) > TapSlopMm) Abort();
            return;
        }

        Track(c, now);
        if (TryCircle(zone, now) || TrySwipe(c, zone, now)) return;
        if (Distance(c, _origin) <= PressSlopMm && _path <= PressSlopMm * 2) CheckLongPress(now);
        else if (now - _moveStart > CandidateTimeoutMs || Strayed(c, zone)) Abort();
    }

    private void Track(Contact c, long now)
    {
        if (_path == 0 && Distance(c, _origin) < 0.6) _moveStart = now;
        (_minX, _maxX) = (Math.Min(_minX, c.X), Math.Max(_maxX, c.X));
        (_minY, _maxY) = (Math.Min(_minY, c.Y), Math.Max(_maxY, c.Y));

        // Resample to 1 mm steps so sensor jitter doesn't count as turning.
        var step = Distance(c, _segment);
        if (step >= 1)
        {
            _path += step;
            var angle = Math.Atan2(c.Y - _segment.Y, c.X - _segment.X) * 180 / Math.PI;   // y grows downward: positive = clockwise
            if (!double.IsNaN(_segmentAngle)) _turned += Wrap(angle - _segmentAngle);
            _segmentAngle = angle;
            _segment = c;
        }
        _last = c;
    }

    private bool TryCircle(Zone zone, long now)
    {
        if (Math.Abs(_turned) < CircleStartDegrees) return false;
        double w = _maxX - _minX, h = _maxY - _minY;
        if (w < 3 || h < 3 || w > CircleMaxSizeMm || h > CircleMaxSizeMm) return false;
        if (!Policy.IsAssigned(zone, GestureKind.CircleClockwise) && !Policy.IsAssigned(zone, GestureKind.CircleCounterClockwise)) return false;
        _kind = _turned > 0 ? GestureKind.CircleClockwise : GestureKind.CircleCounterClockwise;
        _emittedTurn = _turned;
        _state = State.Circle;
        Emit(GesturePhase.Began, 0, now);
        return true;
    }

    private bool TrySwipe(Contact c, Zone zone, long now)
    {
        double dx = c.X - _origin.X, up = _origin.Y - c.Y;
        var vertical = Math.Abs(up) > Math.Abs(dx);
        double along = vertical ? up : dx, across = vertical ? dx : up;
        var chord = Math.Sqrt(dx * dx + up * up);
        var kind = vertical ? (up > 0 ? GestureKind.SwipeUp : GestureKind.SwipeDown)
                            : (dx > 0 ? GestureKind.SwipeRight : GestureKind.SwipeLeft);
        var opposite = kind switch
        {
            GestureKind.SwipeUp => GestureKind.SwipeDown, GestureKind.SwipeDown => GestureKind.SwipeUp,
            GestureKind.SwipeRight => GestureKind.SwipeLeft, _ => GestureKind.SwipeRight
        };

        var needed = Settings.SwipeDistanceMm / Settings[zone].Sensitivity;
        var alongEdge = zone is Zone.Left or Zone.Right ? vertical : !vertical;
        var speed = SpeedOver(chord, now);
        var axisRatio = AxisRatio;
        var flick = Policy.SwitchesApps(zone, kind);
        if (flick)
        {
            needed *= FlickDistance;
            axisRatio = FlickAxisRatio;
            if (speed < (alongEdge ? FlickMinSpeed : FlickInwardMinSpeed) || now - _moveStart > FlickMaxMs) return false;
            if (alongEdge && LeftStrip(c, zone)) return false;
        }
        else if (!alongEdge)
        {
            // Swiping inward looks just like moving the pointer, so ask for a longer, quicker movement.
            needed *= 1.8;
            if (speed < InwardMinSpeed) return false;
        }
        else if (!Policy.SwipeAdjusts(zone, kind))
        {
            // A wrong skip is more disruptive than a nudge of the volume, so be surer.
            needed *= OneShotDistance;
            if (speed < OneShotMinSpeed) return false;
        }
        if (Math.Abs(along) < needed || Math.Abs(along) < axisRatio * Math.Abs(across)) return false;
        if (_path > 0 && chord / Math.Max(_path + Distance(c, _segment), chord) < Straightness) return false;
        if (alongEdge && Strayed(c, zone)) return false;

        var assigned = Policy.IsAssigned(zone, kind) || (alongEdge && Policy.IsAssigned(zone, opposite))
            || (kind == GestureKind.SwipeLeft && Policy.IsAssigned(zone, GestureKind.FastSwipeLeft))
            || (kind == GestureKind.SwipeRight && Policy.IsAssigned(zone, GestureKind.FastSwipeRight));
        if (!assigned) return false;

        (_kind, _total, _peak, _speed, _state) = (kind, along, Math.Abs(along), speed, State.Swipe);
        (_flick, _flickAlongEdge) = (flick, alongEdge);
        Emit(GesturePhase.Began, 0, now);
        return true;
    }

    private void CheckLongPress(long now)
    {
        if (_zone is not { } zone || now - _start < Settings.LongPressMs) return;
        if (Distance(_last, _origin) > PressSlopMm) return;
        if (!Policy.IsAssigned(zone, GestureKind.LongPress)) { Abort(); return; }
        _kind = GestureKind.LongPress;
        _total = 0;
        if (Policy.LongPressSlides(zone))
        {
            _state = State.PressSlide;
            Emit(GesturePhase.Began, 0, now);
        }
        else _state = State.Pressed;
    }

    private void Follow(Contact[] active, long now)
    {
        if (active.Length != 1 || active[0].Id != _id) { Finish(now); _state = State.Ignored; return; }
        var c = active[0];
        if (_state == State.Swipe && _flick && (now - _moveStart > FlickMaxMs || (_flickAlongEdge && LeftStrip(c, _zone!.Value))))
        {
            Abort();    // it was pointing after all: give the pointer back
            return;
        }
        double delta;
        if (_state == State.Circle)
        {
            Track(c, now);
            delta = _turned - _emittedTurn;
            if (Math.Abs(delta) < 6) return;
            _emittedTurn = _turned;
            _total += delta;
        }
        else
        {
            var vertical = _state == State.Swipe && _kind is GestureKind.SwipeUp or GestureKind.SwipeDown;
            delta = vertical ? _last.Y - c.Y : c.X - _last.X;
            if (Math.Abs(delta) < 0.25) return;
            _last = c;
            _total += delta;
            _peak = Math.Max(_peak, Math.Abs(_total));
            if (Math.Abs(_total) >= _peak) _speed = SpeedOver(_peak, now);
        }
        Emit(GesturePhase.Changed, delta, now);
    }

    private void Lift(long now)
    {
        switch (_state)
        {
            case State.TwoFinger when now - _start <= Settings.TapMaxMs + 30:
                _kind = GestureKind.TwoFingerTap;
                _swallowRightUntil = now + RightClickGraceMs;
                EndDiscrete(now);
                break;
            case State.Pressed when now - _start <= RestingFingerMs:
                EndDiscrete(now);
                break;
            case State.Swipe: case State.Circle: case State.PressSlide:
                Finish(now);
                break;
        }
        _state = State.Idle;
        _zone = null;
    }

    private void EndDiscrete(long now)
    {
        Emit(GesturePhase.Ended, 0, now);
        _cooldownUntil = now + Settings.CooldownMs;
    }

    private void Finish(long now)
    {
        var phase = GesturePhase.Ended;
        if (_state == State.Swipe)
        {
            // Sliding back to where you started cancels a one-shot swipe.
            if (Math.Abs(_total) < _peak * 0.5) phase = GesturePhase.Cancelled;
            // A still finger may send no reports, so the time limit has to be checked here too.
            if (_flick && now - _moveStart > FlickMaxMs) phase = GesturePhase.Cancelled;
            var fast = _speed >= Settings.FastSwipeSpeed;
            _kind = _kind is GestureKind.SwipeUp or GestureKind.SwipeDown
                ? (_total > 0 ? GestureKind.SwipeUp : GestureKind.SwipeDown)
                : _total > 0 ? (fast ? GestureKind.FastSwipeRight : GestureKind.SwipeRight)
                             : (fast ? GestureKind.FastSwipeLeft : GestureKind.SwipeLeft);
        }
        Emit(phase, 0, now);
        _cooldownUntil = now + Settings.CooldownMs;
    }

    private void Abort()
    {
        if (HoldsPointer) Emit(GesturePhase.Cancelled, 0, _start);
        _state = State.Ignored;
    }

    private void Emit(GesturePhase phase, double delta, long now) =>
        Signal?.Invoke(new(_zone!.Value, _kind, phase, delta, _total, _speed, now - _start));

    private double SpeedOver(double distance, long now) => distance / Math.Max(now - _moveStart, 8) * 1000;

    // The bottom zone also accepts an upward swipe, so leaving the strip is not a rejection by itself.
    private bool Strayed(Contact c, Zone zone) => zone != Zone.Bottom && LeftStrip(c, zone);

    private bool LeftStrip(Contact c, Zone zone)
    {
        var limit = Settings[zone].Size * 1.4;
        return zone switch
        {
            Zone.Left => c.X / _pad.WidthMm > limit,
            Zone.Right => 1 - c.X / _pad.WidthMm > limit,
            Zone.Top => c.Y / _pad.HeightMm > limit,
            _ => 1 - c.Y / _pad.HeightMm > limit
        };
    }

    private static double Distance(Contact a, Contact b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static double Wrap(double a) => a > 180 ? a - 360 : a < -180 ? a + 360 : a;
}
