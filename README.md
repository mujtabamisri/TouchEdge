# TouchEdge

![Animated demo: a hand slides along a laptop touchpad's edges to change volume and brightness, skip a Spotify song and skip through a YouTube video, holds a corner to take a screenshot, then sets a corner to open a website](docs/demo.gif)

*Animated demo. The touchpad doesn't light up, and corners are off until you set them. Not affiliated with Spotify or YouTube.*

A small Windows tray app that turns the edges and corners of your touchpad into controls.

It starts with this setup, and you can change all of it:

| Spot | Gesture | Does |
|---|---|---|
| Right edge | Slide up / down | Volume |
| Left edge | Slide up / down | Brightness |
| Top edge, left half | Slide sideways, either way | Previous track |
| Top edge, right half | Slide sideways, either way | Next track |
| Bottom edge | Slide right / left | Video forward / back, about 5 seconds per step |
| Corners | Hold one finger still for half a second | Off |

Corners and edges never overlap: each edge runs only between its two corners. A corner that is off does nothing, so the pointer moves normally there.

The pointer stays still during a slide.

## Install

You need Windows 10 or 11 and a Precision Touchpad. No admin rights or downloads are needed.

1. Put the folder where you want to keep it.
2. Run `build.bat`. It builds `TouchEdge.exe` and starts it.

To rebuild, first exit TouchEdge from the tray.

## Tray menu

- **Pause**: turns all edges off for now
- **Swap sides**: swaps what the left and right edges do
- **Start with Windows**
- **Settings**: choose what each edge and corner does (double-clicking the tray icon opens it too)
- **Exit**

## Settings

Click an edge or corner on the touchpad picture, then choose its action, size and sensitivity. A white dot shows where your finger is.

- **Edges** can control volume, brightness, video, scrolling, zoom, tabs or desktops.
- **One action per half** splits an edge in two. Each half does one thing per slide.
- **Halves and corners** can change or pause the track, mute, take a screenshot, open an app, file or website, press a shortcut, lock the PC or show the desktop.

Shortcuts and other key-based actions don't work while an app running as administrator is the active window.

## Video seeking

TouchEdge first uses Windows' media controls, which can work even when the player is in the background. If the player doesn't support that, it sends the left/right arrow keys, but only when a browser or known video player is the active window. The player then decides how far each step jumps.

Ads, live streams and some sites don't allow seeking. If you are typing in a web page and no video can be seeked, a bottom slide can move the text cursor.

## If something goes wrong

Exit TouchEdge, then run `TouchEdge.exe --debug`. It writes `TouchEdge-debug.log` next to the app, with finger positions, steps and the names of media and active apps. The log stays on your computer.

## Uninstall

Untick **Start with Windows**, exit, and delete the folder. Settings are stored in the registry under `HKEY_CURRENT_USER\Software\TouchEdge`.
