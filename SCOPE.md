# Keyline — Product Scope

**Status:** v1.0 (current)
**Platform:** Windows 10 22H2 or Windows 11, x64
**Stack:** C# / .NET 10 / WPF + WPF-UI, self-contained portable build

---

## 1. Summary

Keyline is a lightweight, portable Windows input workbench that combines:

1. **An auto clicker** — fast, hotkey-driven clicking or key pressing (1 ms to 24 hours), with repeat modes, follow-cursor or fixed-point targets, hold-to-click, start delay, pause/resume, live telemetry, output log, and recent-run history.
2. **A manual-trigger macro recorder and player** — record keyboard and mouse input with timing, edit actions on a timeline, and replay them from hotkeys.
3. **Profiles and bundles** — isolated clicker settings, hotkeys, macros, and triggers per profile, with `.acprofile` export/import and `.acmacro` macro files.
4. **A responsive Workbench UI** — Auto Clicker, Macro, and Settings tabs, ten themes with accent presets, command palette, keyboard shortcut sheet, and optional mini HUD.

Keyline is a generic external input automation tool. Synthetic input goes through the documented Windows `SendInput` API, and global hotkeys use passive low-level hooks that observe input without swallowing it. Keyline does not inspect, modify, or communicate with other applications and makes no network connections.

## 2. Scope boundaries

**In scope**

- Manual-trigger clicking and key pressing with configurable timing, target, repeat mode, and fixed or cursor-following positions.
- User-recorded keyboard, mouse button, and wheel sequences with timing, replayable once, a set number of times, or in a loop.
- Explicit key/button down-up actions, fixed-coordinate mouse clicks, hold-to-repeat, hold-key, and hold-to-run trigger behavior.
- Multiple per-macro trigger hotkeys that work from any tab, including while minimized to the tray.
- Local profiles, encrypted local storage, and human-readable macro/profile export files.
- Keyboard-first, accessible, responsive desktop UI with light, dark, high-contrast, and coding themes.

**Out of scope**

- Screen capture, pixel/colour sampling, OCR, computer vision, audio cues, or game memory/network inspection.
- Process-specific integration, DLL injection, client modification, anti-cheat bypass, or input "humanization" for evasion.
- Built-in scripting languages, conditional/pixel logic, gamepads, touch input, or text/Unicode typing (macros replay physical keys only).
- Cloud sync, user accounts, remote control, telemetry, and auto-updates.
- macOS, Linux, mobile, or browser extensions.

## 3. Functional requirements

### 3.1 Auto Clicker

- Interval from 1 ms to 24 hours (hours/minutes/seconds/milliseconds inputs) with live CPS readout and a best-effort warning below 20 ms.
- Target: mouse clicker (Left/Right/Middle/X1/X2; single/double/triple) or keyboard key presser with configurable hold duration.
- Button hold duration and multi-click gap tuning.
- Repeat until stopped, after N clicks, or after a duration.
- Position: follow cursor or fixed point, with on-screen picker and capture hotkey.
- Activation: Toggle or Hold while the primary hotkey is held.
- Optional start delay (0–3600 s), pause/resume, live counter, progress ring, CPS sparkline, output log, and recent-run history.
- All output is released on stop, emergency stop, error, or application exit.

### 3.2 Macros

- Recording starts immediately on `F7` or Record; an optional pre-roll countdown (Off/1/2/3/5 s) is configured in Settings.
- The first captured input becomes 0 ms; leading idle time is trimmed.
- Live recording preview streams captured actions into the selected draft; Undo last (or `Ctrl+Z` while recording) removes the latest completed action.
- Recording stops automatically at 10,000 events or 30 minutes and keeps what was captured.
- Timeline editor: drag reorder, multi-select, bulk copy/paste/duplicate/delete/move, undo/redo, insert wait, add key/mouse/wait actions, edit delays/hold times, keys, buttons, and fixed click coordinates.
- Playback: once, repeat N, or loop, with loop gap, playback speed (0.5×–2.0×), and safe pause/resume.
- Per-macro trigger hotkeys (multiple per macro) and optional **Hold to run** behavior; Hold-to-Repeat and Hold Key macro types remain trigger-driven.
- Import/export individual `.acmacro` files; imported macros receive fresh IDs and no trigger binding.
- Validation rejects empty or malformed macros, unbalanced holds, invalid values, and conflicting hotkeys before playback.

### 3.3 Profiles and data

- Built-in **Default** profile plus user-created profiles; profiles keep separate clicker settings, global hotkeys, and macros.
- Built-in profiles cannot be deleted; user profiles can be created, duplicated, renamed, exported, imported, and deleted.
- `.acprofile` bundles contain a profile, its macros, and triggers/hotkeys; imports receive fresh profile/macro IDs and are validated and size-limited.
- Local configuration files (settings, profiles, macros) are encrypted at rest with Windows DPAPI (CurrentUser scope).
- User exports (`.acmacro`, `.acprofile`) remain plaintext JSON.
- Recent-run history and the temporary diagnostic error log are pruned after seven days.

### 3.4 Workbench UI

- Three primary tabs: **Auto Clicker**, **Macro**, **Settings** (`Ctrl+1/2/3`).
- Integrated title bar with profile picker, status pill, command palette (`Ctrl+K` / `Ctrl+Shift+P`), and Stop All.
- Responsive layouts from wide three-pane views down to 720×480 DIPs.
- Ten themes (System, Light, Dark, Nord, Dracula, Monokai, Tokyo Night, Catppuccin Mocha, Gruvbox, Solarized Light) plus accent colour presets; preferences persist across restarts.
- Keyboard shortcut cheat-sheet (`?` or `F1`), accessible names, visible focus rings, and reduced-motion support.
- Optional always-on-top mini HUD with live state, counter, elapsed timer, CPS graph, armed-tool badge, and Stop All; it never starts automation.
- Tray icon with quick actions when enabled.

## 4. Security and privacy requirements

- No network access, telemetry, analytics, auto-updates, ads, or bundled third-party software beyond the libraries and fonts listed in `THIRD-PARTY-NOTICES.md`.
- Input injection uses `SendInput` only; global hooks are passive and ignore injected events.
- File operations validate IDs and paths, write atomically, never overwrite corrupt files, and cap external import sizes.
- The application runs as the current user (`asInvoker`) and does not request elevation.
- Diagnostic logging is local, temporary, and automatically pruned.

## 5. Non-functional requirements

- Portable single-file executable built with `scripts/publish.ps1`; optional Authenticode signing via `signtool`.
- Automation runs on dedicated workers with monotonic deadlines so UI updates do not affect timing.
- Idle CPU under 1% and idle working set under 150 MB on the target machine.
- No launch-blocking modal dialogs; startup recovers gracefully if saved data cannot be loaded.
- Automated tests cover Core, Input, and App view models/XAML resource loading; the build script runs all three test projects.

## 6. Known limitations

See `README.md` for the current known-limitations list, including mouse-movement recording, elevated target windows, and optional code signing.
