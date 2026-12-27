<p align="center">
  <img src="docs/assets/keyline-logo.png" alt="Keyline logo — K with cyan cursor on a dark terminal tile" width="128" height="128">
</p>

<h1 align="center">Keyline</h1>

<p align="center"><strong>Precision clicking and macro workbench for Windows.</strong></p>

Keyline is a lightweight, portable Windows desktop app that combines a fast auto clicker with a manual-trigger macro recorder and timeline editor, wrapped in an IDE-inspired WPF interface built with [WPF-UI](https://github.com/lepoco/wpfui), Inter, and JetBrains Mono.

![Keyline Workbench — Macro tab](docs/assets/screenshots/macro.png)

## Features

- **Auto Clicker**
  - Mouse clicker (Left/Right/Middle/X1/X2; single/double/triple) or keyboard key presser.
  - Interval from 1 ms to 24 hours with live CPS readout and a best-effort warning below 20 ms.
  - Repeat until stopped, after N clicks, or after a duration.
  - Follow the cursor or click a fixed point (on-screen picker, current cursor, or capture hotkey).
  - Toggle or hold activation, start delay, button-hold duration, multi-click gap, and pause/resume.
  - Live counter, progress ring, CPS sparkline, output log, and recent-run history.
- **Macro recorder and timeline editor**
  - Press `F7` or Record to start immediately; optional pre-roll countdown (Off/1/2/3/5 s) in Settings.
  - Live preview while recording; leading idle time is trimmed and Undo last (`Ctrl+Z`) removes the latest action.
  - Timeline editing: drag reorder, multi-select, copy/paste/duplicate/delete/move, undo/redo, insert waits, add key/mouse actions, edit delays, hold times, keys, and fixed click coordinates.
  - Playback once, repeat N times, or loop with loop gap, speed (0.5×–2.0×), and safe pause/resume.
  - Multiple per-macro triggers (work from any tab, including while in the tray) and optional **Hold to run** behavior.
  - Hold-to-Repeat and Hold Key macro types for trigger-driven repeated actions or held keys/buttons.
  - Import/export single macros as `.acmacro` files; hard limits of 10,000 events or 30 minutes per recording.
- **Profiles and bundles**
  - Built-in **Default** profile plus user profiles, each with its own clicker settings, global hotkeys, macros, and triggers.
  - Export/import `.acprofile` bundles; imported profiles and macros get fresh IDs. Only import bundles from sources you trust, as bundles preserve macro triggers and hotkeys.
- **Workbench UI**
  - Auto Clicker, Macro, and Settings tabs (`Ctrl+1/2/3`), integrated title bar with profile picker, status pill, and Stop All.
  - Ten themes — System, Light, Dark, Nord, Dracula, Monokai, Tokyo Night, Catppuccin Mocha, Gruvbox, and Solarized Light — plus nine accent presets.
  - Command palette (`Ctrl+K` / `Ctrl+Shift+P`) with fuzzy search and recents, and a keyboard shortcut cheat-sheet (`?` or `F1`).
  - Responsive layouts down to 720×480 DIPs, keyboard-friendly controls, accessible names, and reduced-motion support.
  - Optional always-on-top mini HUD with live state, counter, elapsed timer, CPS graph, armed-tool badge, and Stop All.
- **Privacy and safety**
  - No network access, telemetry, ads, auto-updates, drivers, DLL injection, or game integration.
  - All synthetic input goes through the documented Windows `SendInput` API; global hotkeys use passive low-level hooks.
  - Local configuration files are encrypted at rest with Windows DPAPI (current Windows user); user exports remain readable JSON.
  - Emergency Stop always releases held keys and buttons.

## Screenshots

| Auto Clicker | Settings |
|---|---|
| ![Auto Clicker tab](docs/assets/screenshots/auto-clicker.png) | ![Settings tab](docs/assets/screenshots/settings.png) |

## Download / run

Requirements:

- Windows 10 22H2 or Windows 11, x64.
- Portable build: nothing else.
- Building from source: [.NET 10 SDK](https://dotnet.microsoft.com/download).

### Build from source

```powershell
./scripts/build.ps1            # build Release solution + run all tests
./scripts/run.ps1              # run the app from source
./scripts/publish.ps1          # self-contained single-file build into artifacts/publish
./scripts/set-version.ps1 1.0.1
./scripts/package-release.ps1  # zip + SHA-256 into artifacts/release
```

Maintainers: see [docs/RELEASING.md](docs/RELEASING.md) for the manual release checklist and signing steps.

The scripts prefer a local SDK at `%USERPROFILE%\.dotnet\dotnet.exe` and otherwise fall back to `dotnet` on `PATH`.

The portable build places `Keyline.exe` in `artifacts\publish`, alongside `README.md`, `THIRD-PARTY-NOTICES.md`, `licenses/`, and `docs/assets/` (for README images). Run it directly; settings and macros are stored in a `data` folder beside the executable when that folder is writable, otherwise in `%APPDATA%\Keyline`. On first use of `%APPDATA%\Keyline`, existing data from the legacy `%APPDATA%\AutoClicker` folder is copied over, verified, and the legacy folder is removed.

### Code signing (avoids SmartScreen warnings)

`publish.ps1` supports Authenticode signing with `signtool.exe` (Windows SDK). Provide a trusted code-signing certificate via environment variables:

```powershell
# PFX file:
$env:KEYLINE_SIGN_PFX = 'C:\certs\keyline-codesign.pfx'
$env:KEYLINE_SIGN_PFX_PASSWORD = '...'
./scripts/publish.ps1

# Or a certificate installed in the current user certificate store (recommended):
$env:KEYLINE_SIGN_THUMBPRINT = 'ABCDEF...'
./scripts/publish.ps1
```

Optional: `KEYLINE_SIGN_TIMESTAMP_URL` overrides the default RFC3161 timestamp server (`http://timestamp.digicert.com`). Without a certificate the build still succeeds but prints a warning that `Keyline.exe` is unsigned. A trusted OV/EV code-signing certificate is required for SmartScreen reputation — a self-signed certificate does not remove SmartScreen warnings.

## Default hotkeys and shortcuts

| Action | Default |
|---|---|
| **Primary action hotkey** — follows the active tab | `F6` |
| Auto Clicker tab: start/stop clicking (or hold to click in Hold mode) | `F6` |
| Macro tab: play/stop the selected macro (or hold to run) | `F6` |
| Settings tab: inactive | — |
| Capture fixed point (Auto Clicker tab) | `F5` |
| Start/stop recording immediately (works from any tab) | `F7` |
| Stop active macro / held run / hold-key | `F8` |
| Pause/resume active clicker or recorded macro | `F9` |
| Emergency stop everything | `Pause` |
| Next profile (cycles profiles, app-wide) | Unbound by default |
| Command palette (in-app) | `Ctrl+K` or `Ctrl+Shift+P` |
| Keyboard shortcuts cheat-sheet (in-app) | `?` or `F1` |
| Undo last captured action while recording | `Ctrl+Z` |
| Switch tabs (in-app) | `Ctrl+1`, `Ctrl+2`, `Ctrl+3` |

**Timeline editor shortcuts (focus in the timeline):** `Ctrl+Z` Undo, `Ctrl+Y` / `Ctrl+Shift+Z` Redo, `Ctrl+C` / `Ctrl+V` Copy/Paste, `Ctrl+D` Duplicate, `Alt+Up` / `Alt+Down` Move, `Delete` Remove, `Esc` Clear selection.

Global hotkeys are configured in **Settings → Global hotkeys**. Macro trigger hotkeys are configured in the **Macro** tab Inspector and work from any tab while Keyline is running; they can't reuse another macro trigger, a global hotkey, or the primary hotkey. Hotkeys are passive: the app observes them but does not swallow them from other applications. **One tool at a time:** the active tab decides which tool is armed; switching tabs stops any running clicker or macro, and tab switching is blocked while recording.

## Using macros

1. Press **Record** on the Macro tab or press `F7` from anywhere. With pre-roll **Off** (default), recording starts immediately; if a pre-roll is enabled, an amber countdown panel appears first (`F7` or **Cancel** stops it). A live draft appears in the Explorer and timeline as you type.
2. Press **Undo last** (or `Ctrl+Z` while recording) to remove the most recent captured action without stopping. Press **Stop** (or `F7`) to finish; the draft is saved as `Recording N`. Empty recordings are discarded.
3. Reorder actions by dragging, use the selection strip for bulk move/copy/paste/duplicate/delete, edit keys/buttons and delays/hold times, or insert waits and actions.
4. To run without the Play button, assign a per-macro trigger (works from any tab), press `F6` on the Macro tab, or enable **When triggered → Hold to run** and hold the trigger. With Hold to run, releasing lets the current pass finish.
5. **Pause/Resume** freezes playback safely at the next boundary; **Stop**, `F8`, or **Stop All** ends playback immediately and releases held inputs.

A **Hold-to-Repeat** macro repeats its target while its trigger (or the tab primary hotkey while selected) is held. A **Hold Key** macro presses and holds its target until the trigger is released. A recorded macro with Tap behavior and no trigger or primary hotkey cannot fire by hotkey.

## Data and privacy

- Local data files are encrypted at rest with Windows DPAPI (CurrentUser scope). Legacy plaintext files are read transparently and re-encrypted on load; files moved to another Windows user account cannot be decrypted.
- `settings.json` stores appearance/theme, tray and mini-HUD preferences, active profile, and recent run history (capped at 10 entries; entries older than **7 days** are deleted on save/load).
- `profiles/<profileId>.json` stores clicker settings and global hotkeys.
- `macros/<profileId>/<macroId>.acmacro` stores each macro as a versioned encrypted envelope.
- `.acmacro` and `.acprofile` exports remain plaintext, human-readable JSON; importing never modifies the source file and rejects oversized or invalid files.
- Unhandled UI error diagnostics are written to `%TEMP%\keyline-errors.log`; entries older than **7 days** are deleted on startup and before each write.
- No screen capture, pixel/color sampling, screen recording, clipboard reading, telemetry, analytics, process/memory inspection, or network connections are performed. The screen point picker only reads the cursor position while its overlay is open.
- Writes are atomic. A malformed file raises a clear error and is never overwritten.
- No third-party software is bundled beyond the libraries and fonts listed in `THIRD-PARTY-NOTICES.md`.

## Project structure

```
AutoClicker.slnx
src/
  AutoClicker.Core/    Models, validation, recording builder, profiles, bundles, persistence
  AutoClicker.Input/   Win32 hooks, SendInput injector, precise waiter, AutomationEngine
  AutoClicker.App/     Workbench WPF UI, view models, theme tokens, fonts, tray, mini HUD
tests/
  AutoClicker.Tests/        Core tests: validation, recording builder, storage, history, bundles, encryption
  AutoClicker.Input.Tests/  Input tests: formatting, hotkeys, clicker, macros, pause, speed (fakes)
  AutoClicker.App.Tests/    UI tests: HUD placement, view-model persistence/commands, XAML resource loading
scripts/                    build, run, publish, version bump, release packaging, icon generation
docs/RELEASING.md           Manual release checklist and code-signing steps
docs/WORKBENCH.md           Workbench design system and UI notes
SCOPE.md                    Product scope
THIRD-PARTY-NOTICES.md      Third-party libraries and bundled font licenses
```

The engine is independent of the UI: click scheduling and macro playback run on worker threads with monotonic absolute deadlines, while status snapshots are throttled so repainting never affects input timing. Theme tokens and reusable styles live in `src/AutoClicker.App/Themes/`.

## Testing

```powershell
./scripts/build.ps1
```

Automated tests cover Core (profiles, validation, recording conversion and live snapshots, encrypted persistence, 7-day retention, history, profile bundles), Input (hotkey matching, workspace routing, clicker scheduling, hold/hold-to-run, macro playback, speed, pause/resume, recording and progress, errors), and App UI logic (HUD placement, preferences, clicker/macro view-model commands, and XAML resource initialization) using fake input/hook/waiter/engine implementations — they never send real clicks or keystrokes.

## Security

Please report security issues privately using GitHub Security Advisories — see [SECURITY.md](SECURITY.md) for details.

## Known limitations

- Macros support keys, mouse buttons, wheel, waits, explicit key/button down/up holds, and fixed-coordinate mouse clicks. Mouse-movement recording and window-relative coordinates are not included yet.
- Pausing completes any press in progress before showing Paused, so no key or button is left held. A macro paused between an explicit Key down and its Key up keeps that key held until resumed or stopped (use Stop/Stop All to release immediately).
- Releasing during a Hold-to-run pass lets the current pass finish before stopping. Use `F8`, **Stop All**, or `Pause` to abort immediately.
- Hold-to-click, primary action, and per-macro triggers are hotkey behaviors; on-screen Start/Play buttons, the tray command, and command palette actions execute their explicit action.
- Switching tabs while automation is active stops it; recording blocks tab switching until stopped.
- Recording capture sees only real physical input. Windows blocks synthetic input to elevated windows, and injected/test input is ignored by the recorder.
- Undo last during recording removes the most recent completed wheel event or press pair; it refuses while a captured key/button is still held or if the captured stream began before recording started.
- Portable builds are signed only when a code-signing certificate is supplied to `publish.ps1`; otherwise Windows SmartScreen may show a warning.
