# TouchFlow user guide

## First steps

1. Run the installer and open TouchFlow.
2. On **Overview**, touch your trackpad. Dots show your fingers.
3. Put one finger on the **left edge** and slide up. The volume rises.
4. Open **Compatibility** and work through **Try each gesture**. Each one is ticked when your trackpad has really produced it.

Closing the window keeps TouchFlow in the system tray. To stop it, right-click the tray icon and choose **Exit TouchFlow**.

## Gestures

**Left edge, volume.** Slide up or down. Draw a small circle for fine changes. Tap with two fingers to mute. Hold for 0.7 seconds and let go to open sound settings.

**Right edge, brightness.** Slide up or down. Tap with two fingers to keep the brightness display on screen, and again to hide it. Hold and let go to open display settings.

**Top edge, video.** Swipe left or right to skip 10 seconds, or quickly for 30. Tap with two fingers to play or pause. To move freely, hold until the timeline appears, slide, and let go at the time you want.

**Bottom edge, apps.** Flick left or right for the previous or next app: about 2 cm, quick and straight along the edge, lifting at the end. Slower movements just move the pointer. Tap with two fingers for the app switcher; swipe to move in it, and tap again to choose. A quick swipe up shows every open window. Hold and let go for Task View.

To cancel a swipe, slide back to where you started before lifting.

## Making it yours

- **Gestures:** pick a zone, then choose what each gesture does. *Keyboard shortcut…* sends any combination, such as `Ctrl+Shift+Tab`.
- **App profiles:** give a set of apps its own gestures. The profile changes by itself with the active app. **Everyday** covers everything else, and gestures you don't change follow it.
- **Settings:** startup, theme, language, indicator position, sounds, and the on/off shortcut (`Ctrl+Alt+T`).

## Video players

TouchFlow uses the same Windows feature as the media buttons in Quick Settings, so no browser extension is needed.

- **Chrome, Edge, Brave, Firefox:** play and pause work on most sites. Seeking works when the page allows it. If it doesn't, TouchFlow says so instead of guessing.
- **VLC and mpv:** controlled with their standard hotkeys while they are the active window. If you changed those hotkeys, change them back or assign a keyboard shortcut.

## If something isn't right

| Problem | Try |
|---|---|
| Gestures trigger by accident | Lower the zone's width or sensitivity, raise **Swipe distance**, or choose **Hold Ctrl+Alt** under **Gestures start when you** |
| Gestures are hard to trigger | Raise the zone's sensitivity or width |
| Nothing happens in one app | It may run as administrator, or its profile may have gestures off |
| External monitor stays the same | Turn on **Also change external monitors** in System controls, and DDC/CI in the monitor's own menu |
| "No precision trackpad found" | Install the maker's trackpad driver, or turn on **Control everything from the keyboard too** |

## Privacy

TouchFlow reads finger positions, the active app's name and the current media title. It never records keys or takes screenshots, has no network code, and stores no finger positions. Settings and a small log of actions and errors are in `%LOCALAPPDATA%\TouchFlow`.

## Uninstall

Settings > Apps > Installed apps > TouchFlow. You are asked whether to delete your settings too.
