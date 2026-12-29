# TouchFlow testing report

29 December 2026, version 1.0.1. Hardware results and measurements were taken on 1.0.0; 1.0.1 changes only the rules for app-switching swipes. Dell Latitude 7420, Windows 11 (build 26300), Synaptics precision trackpad 06CB:CE65, built-in display and speakers. No external monitor was connected.

Three kinds of evidence are kept apart here:

- **Hardware:** happened on this laptop's real trackpad, audio, display, windows or browser.
- **Simulated:** correct with artificial touch data. The logic is right, but no finger did it.
- **Not tested.**

## Requested tests

| # | Test | The control itself | Triggered by a real finger |
|---|---|---|---|
| 1 | Volume up and down | Hardware | Up: hardware. Down: simulated |
| 2 | Mute and unmute | Hardware | Simulated |
| 3 | Brightness up and down | Hardware | Up: hardware. Down: simulated |
| 4 | Rewind and forward | Hardware, in Edge: +30, +10, −10 s and back to the start, each within 1.5 s | Forward: hardware. Rewind: simulated |
| 5 | Play and pause | Hardware, in Edge | Simulated |
| 6 | Switching apps | Hardware | Previous and next: hardware on 1.0.0, simulated with the stricter 1.0.1 rules. Switcher and Task View gestures: simulated |
| 7 | Gesture sensitivity | Simulated | Not tested |
| 8 | App profiles | Hardware: the profile followed the active app. Overrides: simulated | |
| 9 | System tray | Hardware: background start, close to tray, reopen. Tray menu items: not tested | |
| 10 | Windows startup | Hardware: the entry is added and removed correctly. An actual sign-in: not tested | |
| 11 | Trackpad while TouchFlow is off | Input and hook are unregistered, and the app used 0 ms of CPU in 5 s. Not checked by hand | |

Real-finger results come from the app's own record while the trackpad was in normal use. It can't show whether each of those gestures was intended, and accidental app switches were reported.

## Automated tests

- 90 logic tests pass: every default gesture, 29 cases of ordinary pointing that must be ignored, scrolling, palms, clicks, circles from 12 starting points, cancelling, cooldown, profiles, storage and recovery from a damaged settings file.
- 7 hardware tests pass and restore what they change.

## Measurements

| | Result |
|---|---|
| CPU, in the tray | 0.9% of one core, averaged over 20 s |
| Memory, in the tray | 69 MB private |
| Setting the volume | 3 to 4 ms |
| Setting the brightness | 11 to 35 ms |
| Dashboard opens | 3.4 s, first start of the published build |
| Installer | 54 MB, with .NET included |

Gesture latency was not measured.

## Found and fixed while testing

- Brightness readings lag a change by up to half a second, so a quick second slide could have started from the wrong level.
- The live trackpad view used about 25% of one core while a finger moved. Dots now draw on their own layer. The new figure hasn't been measured.
- Ordinary pointer movement near the bottom edge could switch apps. A first fix in 1.0.0 was not enough: 9 of 11 simulated everyday movements still got through. In 1.0.1 all 11 are ignored, because switching needs a long, quick, straight flick that ends with lifting the finger. This still needs confirming in real use.
- One slide could take the volume to 100%. Slides are now 25% finer.

## Not tested

- VLC, mpv, Firefox, YouTube and Netflix. VLC isn't installed here. YouTube and Netflix use the same path as the Edge test, but each site decides what it allows.
- External monitor brightness.
- Windows 10, other trackpads, and trackpads without precision support.
- Several displays with different scaling, sleep and resume, and long sessions.

## Finish the hardware test

Open **Compatibility** in TouchFlow, perform each gesture once, and choose **Save report**. That replaces "simulated" in the last column with your own results.
