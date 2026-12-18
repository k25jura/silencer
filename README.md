<p align="left">
  <img src="Silencer/Assets/silencer.svg" width="60" height="60" alt="Silencer icon" />
</p>

# Silencer

Lightweight Windows desktop utility that monitors microphone loudness in real time (dBFS) and warns you when you talk too loudly with a click-through screen overlay and a sound alert.

<p align="center">
  <img src="docs/screenshots/silencer-home.png" width="380" alt="Silencer home" />
  &nbsp;&nbsp;
  <img src="docs/screenshots/silencer-settings.png" width="380" alt="Silencer settings" />
</p>
<p align="center">
  <img src="docs/screenshots/silencer-overlay.png" width="340" alt="Silencer loudness overlay" />
</p>

## Demo

<p align="center">
  <img src="docs/screenshots/silencer-overlay-showcase.gif" width="760" alt="Desktop loudness overlay demo" />
</p>
<p align="center">
  <img src="docs/screenshots/silencer-alert-test.gif" width="760" alt="Screen-edge alert glow demo" />
</p>

## Download

Download the latest release from [GitHub Releases](https://github.com/k25jura/silencer/releases/latest) (see [CHANGELOG.md](CHANGELOG.md) for release history):

- **`Silencer-v1.2.0-win-x64-standalone.exe`** - Self-contained single-file executable (no .NET runtime required).
- **`Silencer-v1.2.0-win-x64.exe`** - Lightweight (~1.4 MB) single-file executable (requires [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)).

## Features
- **Real-time microphone monitoring:** Tracks your mic level with low latency, handles plugging/unplugging or switching devices automatically, and shows clear error hints if a device fails to open.
- **Anti-spike smoothing:** Smooths out sudden pops and taps with a configurable sustain duration so brief noises do not trigger false alerts.
- **Guided 3-step calibration:** Measures room noise, normal speech, and loud speech to recommend a threshold and sustain duration for your setup.
- **Desktop loudness bar overlay:** Pin the live loudness bar directly on your desktop from the Home screen, tray menu, or a hotkey. Drag and resize it in edit mode, then lock it so clicks pass straight through. Dims with a pause icon when monitoring is paused, and remembers its position, size, and opacity.
- **Customizable alert overlay:** Click-through screen-edge alert that never steals focus. Pick from 9 screen positions, customize glow color and intensity, set custom alert text, toggle pulse and visibility shadow, and preview tweaks anytime with **Test alert**.
- **Notification sounds:** Choose from 4 built-in presets (`Soft chime`, `Crisp ping`, `Low pulse`, `Windows exclamation`) or load your own audio file (`.wav`, `.mp3`, `.ogg`, `.aiff`, `.m4a`, `.wma`), with live volume control, preview playback, and cooldown.
- **Global hotkeys:** System-wide shortcuts (anti-cheat safe) to pause/resume monitoring, toggle or move the loudness overlay, mute alerts, nudge the threshold (+/- 1 dB), and switch microphones.
- **Schedule & Windows integration:** Auto-enable monitoring on a daily schedule (including overnight windows), **Close to system tray** (while minimize stays on the taskbar with native Windows animations), **Start with Windows** (minimized to tray by default), one-click **Desktop & Start Menu shortcuts**, native dark tray menu, Windows Notification Center alerts (silent in Do Not Disturb), and automatic update checks.
- **Clean dark UI:** Minimal monochrome dark theme with bundled Manrope font, Fluent icons, a collapsible live volume history graph, a quick Settings navigation bar, smooth animations that follow Windows visual effects, and English / Ukrainian language support (auto-detected on first launch).
- **Local config:** Settings are saved locally to `%LOCALAPPDATA%\Silencer\config.json`.

## Build & Test
```powershell
dotnet test Silencer.slnx -c Release
dotnet build Silencer.slnx -c Release
```

## Publish

> **Note on trimming:** .NET does not support IL trimming (`PublishTrimmed=true`) for WPF (`NETSDK1168`) because XAML/BAML bindings and COM interop depend on reflection. Single-file compression is used instead.

**Self-contained, compressed single-file executable (`win-x64`, zero runtime prerequisites):**
```powershell
dotnet publish Silencer/Silencer.csproj -c Release -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -o publish/self-contained
```

**Framework-dependent single-file executable (`win-x64`, ~1.3 MB when .NET 8 Desktop Runtime is installed):**
```powershell
dotnet publish Silencer/Silencer.csproj -c Release -r win-x64 `
  --self-contained false `
  -p:PublishSingleFile=true `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -o publish/framework-dependent
```

## License & Credits
Licensed under the [MIT License](LICENSE).

Made by **kjurius** ([k25jura](https://github.com/k25jura)). Built with .NET 8 WPF, [NAudio](https://github.com/naudio/NAudio), and [Manrope](https://github.com/googlefonts/manrope) (SIL OFL 1.1).
