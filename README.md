# TouchFlow

**Your Trackpad. Your Control.** Turns the edges of a Windows precision trackpad into controls for volume, brightness, video seeking and app switching.

| Edge | Slide | Two-finger tap | Long press | Also |
|---|---|---|---|---|
| Left | Volume | Mute | Sound settings | Circle for fine volume |
| Right | Brightness | Pin the brightness display | Display settings | |
| Top | Rewind / forward 10 s (fast: 30 s) | Play / pause | Hold, then slide to seek | |
| Bottom | Previous / next app | App switcher | Task View | Quick swipe up shows all apps |

Everything can be reassigned, per app, in the dashboard. See the [user guide](docs/USER-GUIDE.md).

## Install

**[Download TouchFlow 1.0.1](https://github.com/manu1000101/TouchFlow/releases/download/v1.0.1/TouchFlow-Setup-1.0.1.exe)** (54 MB) and run it, or see [all releases](https://github.com/manu1000101/TouchFlow/releases). It installs for the current user, needs no administrator rights, and includes the .NET runtime. The installer isn't code-signed, so Windows SmartScreen may ask you to confirm.

Requires 64-bit Windows 10 (1809) or Windows 11. A precision trackpad is needed for gestures; without one, TouchFlow offers keyboard shortcuts instead.

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download) and, for the installer, [Inno Setup 6](https://jrsoftware.org/isdl.php).

```powershell
.\build.ps1
```

If the source folder's path is very long, pass a short output folder: `.\build.ps1 -Work C:\tf`.

## Test

```powershell
dotnet test tests\TouchFlow.Tests --filter "Category!=Hardware"
dotnet test tests\TouchFlow.Tests --filter "Category=Hardware"
```

The first set tests logic only. The second changes this computer's real volume, brightness and active window for a few seconds, plays a silent clip in Edge, and restores everything.

## Projects

| Project | Contents |
|---|---|
| `TouchFlow.Core` | Models, interfaces, profiles, and the dispatcher that turns gestures into actions |
| `TouchFlow.GestureEngine` | Raw trackpad input, the gesture recognizer, pointer hold |
| `TouchFlow.SystemControls` | Core Audio volume, WMI and DDC/CI brightness, shortcuts, startup entry |
| `TouchFlow.MediaControls` | Windows media sessions, plus VLC and mpv hotkeys |
| `TouchFlow.AppSwitcher` | Window list, activation, active-app detection |
| `TouchFlow.Configuration` | SQLite storage |
| `TouchFlow.Logging` | Local log file |
| `TouchFlow.UI` | WPF dashboard, overlay, switcher, tray icon |

The recognizer and dispatcher contain no Windows calls, so they can be tested without hardware. Modules depend only on `Core`; `AppHost` in the UI project connects them.

## Dependencies

| Package | Used for | License |
|---|---|---|
| Microsoft.Data.Sqlite | Settings | MIT |
| System.Management | Built-in display brightness | MIT |
| CommunityToolkit.Mvvm | MVVM | MIT |
| xunit | Tests only | Apache 2.0 |

## More

- [User guide](docs/USER-GUIDE.md)
- [Trackpad input: options considered and limits](docs/INPUT-RESEARCH.md)
- [Compatibility report](docs/COMPATIBILITY-REPORT.md)
- [Testing report](docs/TESTING-REPORT.md)
