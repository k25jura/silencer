# Changelog

All notable changes to **Silencer** are documented in this file.

## [1.2.0] - 2026-12-18

### Added
- **Global hotkey manager:** System-wide `RegisterHotKey` support (anti-cheat safe, works in games and other apps) with live click-to-record controls, clear buttons, and inline conflict detection for 7 actions (all unbound by default):
  - Pause / resume monitoring
  - Show / hide loudness overlay
  - Move / lock loudness overlay
  - Mute / unmute alert sound
  - Raise / lower volume threshold (+/- 1 dB)
  - Quick switch microphone (cycles capture devices)
- **Desktop and Start Menu shortcuts:** Create or remove `Silencer.lnk` shortcuts directly from Settings (using native COM `IShellLinkW`), with automatic executable path syncing on startup.
- **Close to system tray:** Clicking **Minimize (`-`)** minimizes to the taskbar with native Windows DWM animations, while clicking **Close (`X`)** hides to the tray when **Close to system tray** is enabled (default on, migrating legacy `MinimizeToTray` configs) or exits when disabled.
- **Desktop loudness overlay pause indicator:** Desaturates/dims the overlay bar and threshold marker when paused and displays a centered, background-free dual-bar pause icon that scales cleanly for both compact (minimized) and expanded (maximized) overlay sizes.
- **Sticky Settings navigation bar:** Compact 8-icon jump bar integrated into the Settings title header with a subtle inset divider, smooth scrolling, and live scroll-spy highlighting.
- **First-launch system language auto-detection:** Automatically defaults to Ukrainian on `uk-*` Windows installations (and English otherwise) when no saved config exists.
- **Inline microphone error banner:** Surfaces actionable capture errors directly on the Home page (including a targeted hint for `0x88890008` unsupported sample format) with a one-click Retry button.

### Improved
- **UI motion system with Windows sync:** Nonlinear-eased animations across toggle switches (knob travel with smear stretch and color fade), slider and meter threshold handles (hover/drag scaling), level bar color transitions, enabled/disabled opacity fades, glow color swatches, 3x3 alert position tiles, hotkey recorder states, chevron rotations, overlay show/hide fades, and zero-flash page fade transitions. Respects Windows visual effects (`SystemParameters.ClientAreaAnimation`) live, auto-disabling and auto-re-enabling alongside an in-app **UI animations** toggle.
- **Settings organization & iconography:** Added **Visual / Sound** and **Startup & Tray / Preferences / Shortcuts** sub-headers, non-intrusive temporary edit preview when clicking **Edit overlay** while the overlay toggle is off, and Windows Fluent icons across Home, Settings, and Calibration action buttons.
- **Localization:** Added full English and Ukrainian translations for all v1.2 settings, hotkeys, shortcuts, and microphone diagnostics.

### Fixed
- Fixed microphone open failures being masked as "Monitoring paused" due to `!IsMonitoring` taking precedence over `HasDeviceError` in `MeterHeaderTitle`.
- Fixed `IsMonitoring` state desync when switching to a failing microphone and added automatic recovery when switching from an errored mic to a working one.
- Restored native Windows minimize/restore DWM animations by switching `MainWindow` from `WindowStyle="None"` to `SingleBorderWindow` with `WindowChrome`.
- Eliminated the 1-frame full-opacity flash, transparent resize band, and resize flicker when navigating between Home, Settings, and Calibration.
- Fixed active glow color swatch circle misalignment under DPI scaling using centered concentric `Ellipse` elements.
- Fixed the **Lock overlay** button deactivation race where clicking Lock immediately unlocked the overlay again, and added auto-reverting multi-trigger feedback for **Check for updates**.
- Fixed Settings dimming inconsistencies (alert subtitle double-dimming and alert cooldown dimming when sound alerts are off) and prevented clearing a hotkey from unexpectedly scrolling the Settings page.

## [1.1.0] - 2026-12-16

### Added
- **Desktop loudness bar overlay** (suggested by **@Шутняра**):
  - Pin the live microphone loudness bar directly onto the desktop from the new split **Overlay** button next to Calibrate on the Home page (with an embedded Settings gear icon separated by a vertical divider) or from the system tray menu.
  - Opens in unlocked edit mode on its first appearance per session with a dashed drag border, 4 corner resize grips, and floating Settings / Lock / Close circle controls. Clicking Lock, pressing Escape/Enter, or clicking anywhere outside smoothly switches it into click-through mode (`WS_EX_TRANSPARENT`).
  - Dedicated **Loudness overlay** Settings section with **Edit overlay / Lock overlay** right on the section header, live show/hide toggle, **Show overlay on startup**, **Overlay opacity** (20-100%), and **Background opacity** (0-100%, defaulting to 0% transparent backdrop).
  - Persists card position, size, and opacity settings across restarts and automatically clamps bounds onto active screens.
- **Start minimized to tray:** Enabled by default for Windows auto-startup (`--startup` argument in Registry Run entry), keeping the window tucked in the tray on boot while manual launches still open normally.
- **Test alert in Settings:** Pinned a compact **Test alert** button in the Settings header bar so alert changes can be previewed from any scroll position.
- **Visual 9-position alert picker:** Replaced the position dropdown with a symmetrical 3x3 monitor preview grid covering all 9 screen positions (added `Middle left` and `Middle right`).
- **Alert glow customization:** Added 6 color presets + `#RRGGBB` hex input (tinting the screen glow and warning icon) and a **Glow intensity** slider (0-100%).
- **Alert text customization:** Added custom alert title and subtitle fields (falling back to localized defaults when blank), **Show subtitle**, **Show text inline**, and **Visibility shadow** toggles.

### Improved
- **Smooth alert glow animations:** Added GPU layer caching (`BitmapCache`), pre-show monitor positioning, phased fade-in with deferred breathing pulse handoff, and smooth `SineEase` fade-out dissolve with seamless mid-fade retrigger continuity.
- **Level meter visual polish (Home, Calibration, Overlay):** Moved section ticks inside the progress bar as thin rounded pills with top/bottom padding, softened the threshold marker into rounded dual top and bottom pointers, tinted the beyond-threshold zone in subtle red, and matched the overlay card to pure `#101010` black with Manrope typography and tighter label spacing.
- **Windows Do Not Disturb behavior:** Delegated notifications directly to Windows Shell so notifications during Do Not Disturb / Focus Assist land silently in Windows Notification Center without desktop banners or sound instead of being dropped.
- **Localization:** Added full English and Ukrainian translations for all v1.1 settings, controls, and tray items.

### Fixed
- Fixed horizontal padding offset and text clipping in custom dark `TextBox` inputs (hex color and alert text fields).

## [1.0.0] - 2026-12-15

### Added
- Initial public release of **Silencer** (.NET 8 WPF + NAudio).
- Real-time WASAPI microphone loudness monitoring with attack/decay smoothing, configurable sustain duration, and hot-plug/default-device recovery.
- Focus-safe click-through screen-edge alert overlay with 7 screen positions, pulse animation, and hold-until-sound-ends mode.
- Built-in audio presets, custom audio file picker, live volume controls, and strict cooldown gating.
- Guided 3-step microphone calibration wizard.
- Customizable monitoring schedule (including overnight windows), native dark tray menu, Start with Windows, English & Ukrainian UI, and GitHub Releases update checker.
