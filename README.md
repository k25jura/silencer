<p align="left">
  <img src="Silencer/Assets/silencer.svg" width="60" height="60" alt="Silencer icon" />
</p>

# Silencer

Lightweight Windows desktop utility (.NET 8 WPF + NAudio) that monitors microphone loudness in real time (dBFS) and alerts you when you talk too loudly via a focus-safe click-through overlay and a cooldown-gated audio notification.

## Features
- **Low-latency WASAPI capture** via `NAudio` (`WasapiCapture` + `MMDeviceEnumerator` + live hot-plug/default device notifications), supporting 32-bit IEEE float (`WaveFormatExtensible`) and 16/24/32-bit PCM.
- **Anti-spike DSP:** RMS to dBFS (`20 * log10(RMS + 1e-6)`), time-based 50ms attack / 300ms decay smoothing, configurable sustain duration (100-500ms) with 1.5 dB release hysteresis.
- **Guided 3-step calibration:** Measures room noise, normal speech, and loud speech to calculate tailored threshold and sustain settings.
- **Focus-safe click-through overlay:** Frameless transparent topmost window (`WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`), expanded dark-backed red vignette, double-proof dark-outlined Manrope warning message + icon, 7 taskbar-aware screen positions, fade-only transitions, toggleable pulse animation, and optional hold-until-sound-finishes mode.
- **Configurable notification audio:** Normalized built-in presets (`Soft chime`, `Crisp ping`, `Low pulse`, `Windows exclamation`) + custom audio file picker (`.wav`, `.mp3`, `.ogg`, `.aiff`, `.m4a`, `.wma`), live volume control (accessible from both Home and Settings), smooth fade-in / fade-out crossfades, and strict configurable cooldown (1.0-5.0s).
- **Minimal monochrome dark UI:** Bundled Manrope font (Latin + Ukrainian Cyrillic, SIL OFL 1.1), frameless rounded level meter with Discord-style dB ticks and hover/drag threshold picker, collapsible live volume history graph, native Windows 11 dark tray menu (Windhawk-compatible), scheduled auto-monitoring (including overnight hours), DND-aware Windows notifications, Start with Windows auto-synced with new versions & Task Manager, English / Ukrainian localization, Danger Zone reset, and automatic GitHub Releases update checker.
- **Persistence:** Atomically saved to `%LOCALAPPDATA%\Silencer\config.json` via `System.Text.Json`.

## Download

Grab the latest executable from [GitHub Releases](https://github.com/k25jura/silencer/releases).

## Structure
```text
Silencer/
  Assets/{silencer.ico,silencer.svg,kjurius-logo.png,Fonts/Manrope-*.ttf}
  Controls/{LevelMeterControl,OutlinedTextControl,SettingSliderControl,VolumeGraphControl}
  Localization/{en,uk}.json
  Models/{AppConfig,AudioDeviceItem}.cs
  Native/Win32.cs
  Services/{AlertAudioSampleProvider,AudioMonitorService,AudioSignalProcessor,CalibrationAnalyzer,ConfigService,LocalizationService,SoundAlertService,StartupService,TrayIconService,UpdateCheckService}.cs
  Themes/DarkTheme.xaml
  ViewModels/{MainViewModel,RelayCommand}.cs
  Views/{MainWindow,OverlayWindow}.xaml(.cs)
Silencer.Tests/
```

## Build & Test
```powershell
dotnet test Silencer.slnx -c Release
dotnet build Silencer.slnx -c Release
```

## Publish

> **Note on trimming:** .NET does not support IL trimming (`PublishTrimmed=true`) for WPF (`NETSDK1168`) because XAML/BAML bindings and COM interop depend on reflection. Use single-file compression instead.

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

## Credits
Made by **kjurius** ([k25jura](https://github.com/k25jura)). Built with .NET 8 WPF, [NAudio](https://github.com/naudio/NAudio), and [Manrope](https://github.com/googlefonts/manrope) (SIL OFL 1.1).
