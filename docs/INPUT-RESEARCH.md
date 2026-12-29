# Trackpad input: options considered and limits

## Options

| Option | Individual fingers | Works in the background | Verdict |
|---|---|---|---|
| Mouse messages | No, only pointer, clicks and wheel | With a hook | Can't tell where on the pad a finger is |
| `WM_TOUCH`, `WM_POINTER` | Meant for touchscreens and pens | No, only for the app's own window | Not usable for a background tool |
| Windows' custom three- and four-finger gestures | No | Yes | No edges, one or two fingers, or distances |
| Opening the HID device directly | Yes | Yes | Windows holds the trackpad exclusively |
| Vendor driver SDKs | Varies | Varies | Different for every maker |
| **Raw Input, digitizer page `0x0D`, usage `0x05`** | **Yes, with ID, X, Y and contact state** | **Yes, with `RIDEV_INPUTSINK`** | **Chosen** |

Every Windows precision trackpad must send the standard HID touchpad report, so one implementation covers all makers. The HID parser (`hid.dll`) reads the layout from the device itself; nothing is hard-coded for a model. The descriptor also gives the pad's physical size, so distances are in real millimetres.

## How a gesture is handled

1. Raw Input delivers each report to a dedicated thread. Reports that split one frame are joined.
2. A finger landing in an edge strip becomes a *candidate*. Windows still moves the pointer as normal.
3. Once the movement clearly is a gesture, TouchFlow claims it, puts the pointer back where it was, and holds it until the finger lifts.
4. Actions run on another thread, so a slow monitor or player can't delay input.

Raw Input only lets a program *observe* the trackpad. To hold the pointer, and to swallow the right-click Windows makes from a two-finger tap, TouchFlow installs a low-level mouse hook. It exists only while a finger is on an edge and for about half a second after. With gestures switched off, neither the hook nor Raw Input is registered.

## Avoiding accidental gestures

- A gesture must *start* in a strip. Anything that starts elsewhere is ignored until every finger lifts.
- Volume and brightness slides need 7 mm. Skipping in a video needs about 12 mm and a deliberate speed.
- Switching apps needs a flick: about 18 mm at 120 mm/s or more, nearly straight, inside the strip, and lifted within 0.45 seconds of starting to move. Pointing usually ends with a pause on the target, so it is let go.
- Swiping inward, such as up from the bottom edge, needs a longer and quicker movement because it looks like ordinary pointing.
- Physical clicks, contacts the pad marks as a palm, scrolling, and three or more fingers are never claimed.
- A thumb resting for more than 2.5 seconds isn't a long press.

## Limits

- **The pointer moves a few millimetres' worth before a gesture is claimed**, then returns.
- **Apps running as administrator:** Windows keeps input hooks and simulated keys from reaching them unless TouchFlow also runs as administrator.
- **Older, non-precision trackpads** don't share finger positions. TouchFlow says so and offers keyboard shortcuts.
- **Games in exclusive full screen** cover the on-screen indicator. The Gaming profile turns gestures off by default; add your games to it.
- **Windows' own edge taps:** if single taps are on, a tap on an edge still clicks.
