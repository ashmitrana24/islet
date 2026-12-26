<p align="center"><img src="docs/icon.png" width="96" alt=""></p>
<h1 align="center">Islet</h1>
<p align="center">A Dynamic Island for Windows. Native, light, and yours to change.</p>
<p align="center"><img src="docs/demo.gif" width="560" alt="The island showing a song, opening on hover, running a timer, and showing volume, charging and a notification"></p>

A small black pill sits at the top of your screen. When something happens it morphs to show it: the song that's playing, a running timer, volume, the charger, a notification. Hover to open it, move away and it closes.

## What it does

| | |
|---|---|
| **Now playing** | Cover, title, seek bar and controls for anything Windows knows about: Spotify, browsers, Apple Music, VLC. The bars follow the real sound output and take their colour from the cover. |
| **Two things at once** | A second activity splits off into its own bubble, as on iPhone. |
| **Timer and stopwatch** | Presets, pause, repeat. |
| **Shelf** | Drop files on the island, drag them out somewhere else later. It keeps references; your files don't move. |
| **Alerts** | Volume, brightness, charging, low battery, headphones, Caps Lock, notifications. |
| **Privacy dots** | Orange while the microphone is in use, green for the camera. |

**In the way?** Hold it and drag it anywhere, on any display. It opens upwards near the bottom of the screen and inwards near the sides. Drop it near the top edge to dock it again.

It hides itself in full-screen games and videos, never takes keyboard focus, and works with mixed-DPI displays.

## Install

Windows 10 (1809 or later) or 11, 64-bit. Download `Islet-Setup.exe` from the [latest release](https://github.com/ashmitrana24/islet/releases/latest). It installs for your user only and needs no admin rights or separate .NET install.

The builds aren't code-signed, so SmartScreen may warn you the first time: **More info › Run anyway**. Or build it yourself, below.

## Customise

Right-click the island and choose **Settings**. Changes apply as you make them.

- **Look:** pill or MacBook-style notch, width, height, scale, corner radius, position, colours, opacity, font
- **Feel:** smooth, snappy, bouncy or reduced motion; open on hover or click; delays
- **When idle:** stay visible, show a clock over a slow aurora, starfield or waves, or hide until you touch the top edge
- **Each activity** can be switched off, and notifications can be muted per app

<p align="center"><img src="docs/idle.png" width="560" alt="The idle clock over aurora, stars and waves"></p>

Everything lives in `%APPDATA%\Islet\settings.json`.

### Script it

```powershell
Islet.exe --notify "Build finished" "0 errors"
Islet.exe --timer 25
Islet.exe --toggle
Islet.exe --settings
Islet.exe --quit
```

## Privacy

No account, no telemetry, no network requests. Notifications are shown and forgotten. The log holds errors only and stays in `%LOCALAPPDATA%\Islet`.

## Good to know

- **Windows' own volume flyout still appears.** Windows has no supported way to turn it off.
- **Notifications need permission:** Settings › Privacy & security › Notifications. The island checks every 1.5 seconds, because Windows only sends live events to Store-packaged apps.
- **Brightness** works for built-in displays, not external monitors.
- **Exclusive full-screen games** draw over everything, the island included.

## Build

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet run --project src/Islet              # run it
dotnet run --project src/Islet -- --demo    # run it with a pretend music player
dotnet run --project tests/Islet.Tests      # run the tests
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for how the code fits together.

## Licence

[MIT](LICENSE). Icons from [Phosphor](https://phosphoricons.com) (MIT). Islet is an independent project, not affiliated with or endorsed by Apple or Microsoft.
