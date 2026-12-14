# Silencer

Lightweight Windows desktop utility (.NET 8 WPF + NAudio) that monitors microphone loudness in real time (dBFS) and alerts you when you talk too loudly via a focus-safe click-through overlay and a cooldown-gated soft chime.

## Features
- **Low-latency WASAPI capture** via `NAudio` (`WasapiCapture` + `MMDeviceEnumerator` + live hot-plug/default device notifications), supporting 32-bit IEEE float (`WaveFormatExtensible`) and 16/24/32-bit PCM.
- **Anti-spike DSP:** RMS to dBFS (`20 * log10(RMS + 1e-6)`), time-based 50ms attack / 300ms decay smoothing, configurable sustain duration (100-500ms) with 1.5 dB release hysteresis.
- **Focus-safe click-through overlay:** frameless transparent topmost window with Win32 `WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`, expanded 4-edge/corner red vignette, frameless warning icon + text, smooth fade-in/out, and toggleable pulse animation.
- **Discreet audio alert:** in-memory synthesized soft two-tone chime (with `SystemSounds.Exclamation` fallback) gated by a strict configurable cooldown (1.0-5.0s).
- **Multi-page dark monochrome UI:** Home page (rounded live meter, interactive rolling volume history graph, quick threshold adjustment, Pause, Test alert, Calibrate), Settings page (globe language dropdown for English / Ukrainian, microphone selection, Discord-style sliders, overlay/pulse/sound toggles, Start with Windows via `HKCU\...\Run` synced with Task Manager, minimize to system tray), and guided 3-step Calibration flow to compute recommended threshold and sustain duration.
- **Persistence:** auto-saved atomically to `%LOCALAPPDATA%\Silencer\config.json` via `System.Text.Json`.

## Structure
```text
Silencer/
  Assets/silencer.ico
  Controls/LevelMeterControl.xaml(.cs)
  Localization/{en,uk}.json
  Models/{AppConfig,AudioDeviceItem}.cs
  Native/Win32.cs
  Services/{AudioMonitorService,AudioSignalProcessor,ConfigService,LocalizationService,SoundAlertService,TrayIconService}.cs
  Themes/DarkTheme.xaml
  ViewModels/{MainViewModel,RelayCommand}.cs
  Views/{MainWindow,OverlayWindow}.xaml(.cs)
Silencer.Tests/
```

## Build & Test
```powershell
dotnet test Silencer.slnx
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

**Framework-dependent single-file executable (`win-x64`, ~0.8 MB when .NET 8 Desktop Runtime is installed):**
```powershell
dotnet publish Silencer/Silencer.csproj -c Release -r win-x64 `
  --self-contained false `
  -p:PublishSingleFile=true `
  -p:DebugType=none `
  -p:DebugSymbols=false `
  -o publish/framework-dependent
```
