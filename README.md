<p align="left">
  <img src="Silencer/Assets/silencer.svg" width="60" height="60" alt="Silencer icon" />
</p>

# Silencer

Lightweight Windows desktop utility (.NET 8 WPF + NAudio) that monitors microphone loudness in real time (dBFS) and warns you when you talk too loudly via a focus-safe click-through overlay and a cooldown-gated audio notification.

<p align="center">
  <img src="docs/screenshots/silencer-2.png" width="380" alt="Silencer home" />
  &nbsp;&nbsp;
  <img src="docs/screenshots/silencer-1.png" width="380" alt="Silencer settings" />
</p>

## Download

Download the latest release from [GitHub Releases](https://github.com/k25jura/silencer/releases/latest) (see [CHANGELOG.md](CHANGELOG.md) for release history):

- **`Silencer-v1.2.0-win-x64-standalone.exe`** - Self-contained single-file executable (no .NET runtime required).
- **`Silencer-v1.2.0-win-x64.exe`** - Lightweight (~1.4 MB) single-file executable (requires [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)).

## Features
- **Low-latency WASAPI capture** via `NAudio` (`WasapiCapture` + `MMDeviceEnumerator` + live hot-plug/default device notifications), supporting 32-bit IEEE float (`WaveFormatExtensible`) and 16/24/32-bit PCM, with inline error diagnostics (including sample-format hints) and automatic recovery on device switch.
- **Anti-spike DSP:** RMS to dBFS (`20 * log10(RMS + 1e-6)`), time-based 50ms attack / 300ms decay smoothing, configurable sustain duration (100-500ms) with 1.5 dB release hysteresis.
- **Guided 3-step calibration:** Measures room noise, normal speech, and loud speech to recommend threshold and sustain duration.
- **Desktop loudness bar overlay:** Pin the live microphone level meter directly on your desktop from the Home split button, tray menu, or global hotkey. Opens unlocked on its first appearance per session (or as a temporary edit preview when disabled) with a dashed drag border, 4 corner resize grips, and quick Settings / Lock / Close circle controls, then locks into click-through mode (`WS_EX_TRANSPARENT`) when confirmed or clicked away. Shows a desaturated bar and scaled dual-bar pause icon when monitoring is paused, and remembers position, size, overall opacity, background opacity (0% transparent card by default), and optional auto-show on startup.
- **Customizable click-through alert overlay:** Frameless transparent topmost window (`WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`) with smooth GPU-cached appear/disappear animations, visual 9-position monitor preview picker, custom glow color (presets + `#RRGGBB` hex) and intensity (0-100%), custom alert title/subtitle text, inline text layout, toggleable visibility shadow, pulse animation, hold-until-sound-ends mode, and a pinned **Test alert** button in Settings.
- **Configurable notification audio:** Normalized built-in presets (`Soft chime`, `Crisp ping`, `Low pulse`, `Windows exclamation`) + custom audio file picker (`.wav`, `.mp3`, `.ogg`, `.aiff`, `.m4a`, `.wma`), live volume control from both Home and Settings, Play/Stop preview, and strict configurable cooldown (1.0-5.0s).
- **Global hotkeys:** System-wide `RegisterHotKey` bindings (anti-cheat safe) with live click-to-record controls and conflict detection for pausing monitoring, toggling/moving the loudness overlay, muting alerts, nudging threshold (+/- 1 dB), and quick-switching microphones.
- **Schedule & Windows integration:** Auto-enable monitoring on a customizable `HH:mm` schedule (including overnight windows), **Close to system tray** (with taskbar minimize preserving native Windows DWM animations), **Start minimized to tray** on Windows startup (`--startup`, enabled by default), one-click **Desktop & Start Menu shortcuts** (`IShellLinkW`), native Windows 11 dark tray menu (Windhawk-compatible), Windows Notification Center delivery (silent during Do Not Disturb / Focus Assist), Start with Windows auto-synced with newer versions and Task Manager, single-instance activation, and automatic GitHub Releases update checker.
- **Minimal monochrome dark UI:** Bundled Manrope font (Latin + Ukrainian Cyrillic, SIL OFL 1.1), Windows Fluent / UWP icons, frameless rounded level meter with interior pill dividers, subtle red beyond-threshold zone, rounded dual-arrow threshold picker, collapsible live volume history graph, sticky 8-icon Settings navigation bar, nonlinear UI animations synced live with Windows visual effects, first-launch English / Ukrainian language auto-detection, and Danger Zone reset.
- **Persistence:** Atomically saved to `%LOCALAPPDATA%\Silencer\config.json` via `System.Text.Json`.

## Structure
```text
Silencer/
  Assets/{silencer.ico,silencer.svg,kjurius-logo.png,Fonts/Manrope-*.ttf}
  Controls/{HotkeyRecorderControl,LevelMeterControl,MotionBehaviors,OutlinedTextControl,PositionPickerControl,SettingSliderControl,TimeInputControl,VolumeGraphControl}
  Localization/{en,uk}.json
  Models/{AppConfig,AudioDeviceItem,HotkeyBinding}.cs
  Native/Win32.cs
  Services/{AudioMonitorService,AudioSignalProcessor,CalibrationAnalyzer,ConfigService,HotkeyService,LocalizationService,ScheduleEvaluator,ShortcutService,SoundAlertService,StartupService,TrayIconService,UiMotion,UpdateCheckService}.cs
  Themes/DarkTheme.xaml
  ViewModels/{HotkeySlotViewModel,MainViewModel,RelayCommand}.cs
  Views/{MainWindow,MeterOverlayWindow,OverlayWindow}.xaml(.cs)
Silencer.Tests/
```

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
