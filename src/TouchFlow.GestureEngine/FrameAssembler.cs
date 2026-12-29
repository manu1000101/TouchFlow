using TouchFlow.Core;

namespace TouchFlow.GestureEngine;

/// <summary>
/// Some pads split one frame over several HID reports ("hybrid mode"): the first report carries the total
/// contact count and the following ones carry zero. This joins them back together.
/// </summary>
public sealed class FrameAssembler
{
    private readonly List<Contact> _pending = [];
    private int _expected;

    public TouchFrame? Add(int contactCount, IReadOnlyList<Contact> slots, bool buttonDown, long timeMs)
    {
        if (contactCount > 0)
        {
            _pending.Clear();
            _expected = contactCount;
        }
        else if (_expected == 0) return new TouchFrame(timeMs, [], buttonDown);

        foreach (var c in slots)
            if (_pending.Count < _expected) _pending.Add(c);
        if (_pending.Count < _expected) return null;

        var frame = new TouchFrame(timeMs, _pending.ToArray(), buttonDown);
        _pending.Clear();
        _expected = 0;
        return frame;
    }
}
