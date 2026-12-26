# Contributing

## How it fits together

```
Windows ──► Services ──► Model ──► IslandState ──► IslandWindow ──► Views
(events)    (one each)   (shared)  (what to show)  (how it moves)   (what it looks like)
```

- **`src/Islet.Core`** has no UI and no Windows calls. `IslandState` decides what the island shows; `Spring` moves it. If you change a rule here, add a test.
- **`src/Islet/Services`** wraps one Windows feature each. Services raise events on the UI thread and may fail without affecting the rest.
- **`src/Islet/Views`** are static layouts: a size, some content, and where the cover art and sound bars sit. They don't animate themselves.
- **`src/Islet/IslandWindow.cs`** owns every spring and draws one frame at a time. When all springs settle, the frame loop stops.

## Adding an alert

1. Add a value to `AlertKind` in `IslandState.cs`, and give it a `Channel` if repeats should replace each other.
2. Raise it from a service and post it in `App.cs`, behind a setting.
3. Lay it out in `AlertView.cs`.
4. Add the toggle in `SettingsWindow.cs`.

## Testing by hand

`--demo` runs a separate instance with its own settings and a pretend player. Drive it from another terminal:

```powershell
Islet.exe --demo --scene play 0        # tracks 0 to 2; "stop" to end
Islet.exe --demo --scene volume 0.6    # also: mute, brightness, charging, low, caps, device
Islet.exe --demo --scene tab 2         # 0 home, 1 timer, 2 shelf
Islet.exe --demo --scene set Style=Notch
```

Please check changes to the window at 100% and 150% display scaling, and with a full-screen video.
