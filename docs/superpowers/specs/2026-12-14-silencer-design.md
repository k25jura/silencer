# Silencer Design Document

Date: 2026-12-14
Repository: `k25jura/silencer` (private, `main` branch)

## 1. Intent & Goals
Silencer is a lightweight, low-overhead Windows desktop utility (.NET 8 WPF) that monitors the user's microphone input in real time (dBFS) and alerts them when they speak too loudly for a sustained period.

Goals:
- Stay unobtrusive during gaming, calls, and Discord sessions (low CPU/RAM, focus-safe click-through overlay, system tray support).
- Ignore transient spikes (coughs, desk bumps, plosives) via attack/decay smoothing and configurable sustain duration.
- Prevent alert spam via strict cooldown gating.
- Match the dark monochrome design language of `Reeled` / `reeled.app`.
- Support live English (`en`) and Ukrainian (`uk`) language switching via a globe dropdown menu without restarting.

Non-goals:
- Audio recording/saving to disk, noise suppression, or modifying Windows microphone gain.
- Light theme or multi-accent color customization.

## 2. Approaches Considered

1. **Custom minimalist .NET 8 WPF + NAudio + built-in `NotifyIcon` (Selected)**
   - Single external runtime dependency (`NAudio`).
   - Built-in `System.Windows.Forms.NotifyIcon` (`UseWindowsForms=true`) avoids extra tray NuGet packages.
   - Custom monochrome XAML control templates keep cold start fast, idle RAM minimal, and per-pixel transparent click-through overlays reliable.
2. **WPF + WPF-UI + `H.NotifyIcon.Wpf` (Rejected)**
   - Pulls large Fluent theme dictionaries and extra dependencies for a small utility, while still requiring overrides to match the monochrome palette.
3. **WinUI 3 / Windows App SDK (Rejected)**
   - Larger deployment footprint, higher idle RAM, and fragile transparent click-through overlay handling over fullscreen/borderless games.

## 3. Technical Constraints & Calls
- **Target framework:** `net8.0-windows` (WPF + WinForms for `NotifyIcon`).
- **Publishing:** WPF does not support IL trimming (`PublishTrimmed=true` fails with `NETSDK1168` and breaks reflection-heavy XAML/COM at runtime). Ship compressed single-file self-contained publish (`PublishSingleFile=true`, `SelfContained=true`, `EnableCompressionInSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`) plus an optional ~2 MB framework-dependent single-file command.
- **Audio capture:** `NAudio.Wave.WasapiCapture` (microphone capture, not loopback) + `MMDeviceEnumerator` + `IMMNotificationClient` for hot-plug/default-device tracking. Supports 32-bit IEEE float and 16/24/32-bit PCM.
- **DSP:** `dBFS = 20 * Math.Log10(rms + 1e-6)`. Exponential time-based attack (50ms) and decay (300ms) smoothing using actual buffer duration `dt`. Sustain gate (100-500ms) with 1.5 dB release hysteresis.
- **Overlay:** Frameless transparent topmost `OverlayWindow` with Win32 `WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW` applied via `SetWindowLongPtr` in `OnSourceInitialized`. Renders a subtle crimson inner screen glow and top-center dark pill (`KEEP IT DOWN` / `ТИХІШЕ`) with smooth `DoubleAnimation` fade-in/fade-out on `Opacity`.
- **Sound alert:** Non-blocking synthesized soft two-tone chime WAV generated in memory at startup and played via `System.Media.SoundPlayer` (fallback to `SystemSounds.Exclamation.Play()`), gated by a `Stopwatch` cooldown (1.0-5.0s, default 3.0s).
- **Persistence:** `%LOCALAPPDATA%\Silencer\config.json` via `System.Text.Json`, atomic write, safe clamping and fallback on corruption.
- **Localization:** Embedded `Localization/en.json` and `Localization/uk.json`, switched live from a globe-icon dropdown in the header.
- **Visual tokens (from `Reeled` / `reeled.app`):** `#0b0b0b` outer, `#101010` window, `#161616` layer, `#1c1c1c` control/card, `#262626` / `#282828` hairlines, `#ededed` primary text & primary CTA fill, `#8e8e93` / `#b2b2b2` secondary text, `#666666` labels, `#e5484d` strictly for alert/overload state, `8px` window/card radius, `4px` control radius.

## 4. Project Structure
- `Silencer/Models/AppConfig.cs`
- `Silencer/Models/AudioDeviceItem.cs`
- `Silencer/Native/Win32.cs`
- `Silencer/Services/AudioSignalProcessor.cs`
- `Silencer/Services/AudioMonitorService.cs`
- `Silencer/Services/SoundAlertService.cs`
- `Silencer/Services/ConfigService.cs`
- `Silencer/Services/LocalizationService.cs`
- `Silencer/Services/TrayIconService.cs`
- `Silencer/ViewModels/MainViewModel.cs`
- `Silencer/Controls/LevelMeterControl.xaml` (+ `.xaml.cs`)
- `Silencer/Views/MainWindow.xaml` (+ `.xaml.cs`)
- `Silencer/Views/OverlayWindow.xaml` (+ `.xaml.cs`)
- `Silencer/Themes/DarkTheme.xaml`
- `Silencer/Localization/en.json`, `Silencer/Localization/uk.json`
- `Silencer.Tests/` (xUnit tests for DSP, cooldown/audio generation, config persistence, localization parity, view model, and STA WPF/Win32 verification)
