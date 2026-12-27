# Workbench Design System (v1)

Chosen direction: **Workbench — IDE-Inspired**, with Telemetry + run history, Timeline 2.0, Hold-to-click + click tuning, Command palette + mini HUD, and Profile bundles.

This document is the source of truth for the UI revamp. Where this document and earlier UI notes disagree, this document wins. `SCOPE.md` covers product behaviour; this covers visual language, layout, and the new feature surfaces.

## 1. Design principles

1. **Developer tool, not a game utility.** Calm, flat, crisp, information-dense surfaces inspired by modern editors (VS Code / Zed / JetBrains / Linear) without copying any product's branding.
2. **Panels, not a stack of floating cards.** Each workspace pane is one flat bordered surface with internal dividers and section labels. Avoid the previous "four rounded cards in a column" pattern.
3. **Monospace for truth, sans for prose.** Every key name, shortcut, hotkey chip, metric, log line, duration, coordinate, and section micro-label is JetBrains Mono. Titles, descriptions, buttons, and form values are Inter.
4. **One accent, used with intent.** Accent marks active tab, primary action, live signal, selection, focus, and chart line. Everything else is neutral ink and hairline borders.
5. **No decorative glass or glow.** No background aurora, no gradient fills on cards, no heavy shadows. Flat surfaces, 1px borders, 6–8px radii, a single subtle accent top-line on the active editor tab. Depth comes from surface steps plus hairline borders.
6. **Density with breathing room.** Compact row rhythm (32–36px controls, 8px grid) with generous pane padding (20–24px). Nothing cramped, nothing oversized.
7. **Keyboard-first.** Ctrl+1/2/3 tabs, Ctrl+K command palette, Esc closes overlays, visible 2px focus rings everywhere.

## 2. Typography

Bundled fonts in `src/AutoClicker.App/Assets/Fonts/` (OFL): **Inter** (Regular, Medium, SemiBold, Bold) and **JetBrains Mono** (Regular, Medium, SemiBold, Bold).

| Token | Family | Size / weight | Use |
|---|---|---|---|
| `App.FontFamily` | Inter | — | UI text, buttons, body |
| `App.FontFamily.Mono` | JetBrains Mono | — | labels, keys, metrics, logs, status bar |
| `App.FontFamily.Display` | Inter | — | page titles, hero counter labels |
| Micro label | Mono | 10.5–11px, SemiBold, uppercase, letter-spacing ~0.08em | section headers, pane titles ("CONFIGURATION", "MONITOR", "EXPLORER", "TIMELINE", "INSPECTOR") |
| Body | Inter | 13.5–14px, Regular | descriptions, values |
| Body strong | Inter | 13.5px, SemiBold | row titles, button labels |
| Caption | Inter | 12px, Regular | helper text |
| Code meta | Mono | 11–12px | key names, hotkey chips, log lines, table values |
| Metric | Mono | 44–56px, SemiBold, tabular | live click counter |
| Page title | Inter | 22–24px, SemiBold | "Auto Clicker", "Macro", "Settings" |

Font URIs: `pack://application:,,,/AutoClicker;component/Assets/Fonts/#Inter` and `#JetBrains Mono`. Fonts are WPF `Resource` build items (`Assets\Fonts\*.ttf`). If a font cannot load, WPF's fallback is acceptable; do not crash.

## 3. Colour and themes

Keep all ten themes: **System, Light, Dark, Nord, Dracula, Monokai, Tokyo Night, Catppuccin Mocha, Gruvbox, Solarized Light**. Coding themes keep their existing token dictionaries and custom accent overrides. Re-tune the base three to a Workbench palette:

### Dark / Carbon (used by System when Windows is dark)
- Canvas/shell: `#0D1117` (alpha `#F20D1117` for Mica), header/status bar `#0B0F14`
- Surface: `#131922`; elevated/alt `#0F141B`; hover `#1B2430`; pressed `#222D3B`; selected `#16283F`; selected border `#2F5D8F`
- Borders: `#222C39`; strong `#344154`; divider `#1B2430`
- Text: primary `#E6EDF3`, secondary `#9AA8B9`, tertiary `#7D8A9B`, disabled `#566273`
- Fields: background `#0D1218`, hover `#111821`, focus `#0B1015`, disabled `#141A22`, border `#2A3442`, hover border `#3D4A5D`
- Semantic: running `#3FB950` on `#12261A` / border `#235C37`; warning `#D29922` on `#2B2213` / `#5C4A1F`; danger `#F85149` on `#34191A` / `#6E2F2C`; danger fill `#DA3633` (hover `#B62324`, pressed `#8E1B1C`); info `#58A6FF` on `#14263B` / `#2A4D75`
- Accent: Windows accent for System/Dark; coding themes override.

### Light / Daylight (used by System when Windows is light)
- Canvas/shell `#F6F8FA`; surface `#FFFFFF`; alt `#F0F3F6`; hover `#E9EEF4`; pressed `#DDE5EE`; selected `#DDEBFA`; selected border `#8BB8E8`; status bar `#EEF2F6`
- Borders `#D0D7DE`, strong `#AFBAC7`, divider `#E3E8EE`
- Text primary `#1F2328`, secondary `#57606A`, tertiary `#6B7480`, disabled `#9BA4AF`
- Fields `#FFFFFF` / hover `#F6F8FA` / focus `#FFFFFF` / disabled `#F1F3F5`; border `#D0D7DE`, hover `#AFBAC7`
- Semantic running `#1A7F37` on `#DAFBE1` / border `#A7E3B5`; warning `#9A6700` on `#FFF8C5` / border `#EAC54F`; danger `#CF222E` on `#FFEBE9` / border `#F5B5AE`; info `#0969DA` on `#DDF4FF` / border `#A5D6FF`
- Accent: Windows accent.

All existing `App.*` keys must remain available in every theme. Add any new Workbench keys to all 10 theme dictionaries. Coding themes keep their current accent and palette, but inherit the new fonts, radii, flat panel styles, and layout.

## 4. Shape, spacing, motion

- Radii: `Control 6`, `Card/Panel 8`, `Chip 4`, `Pill 10`, `Inner 5`.
- Spacing: 4 / 8 / 12 / 16 / 20 / 24 px. Pane padding 20–24px; settings page gutters 24px. Row gap 8–12px.
- Borders: 1px hairline always; 2px accent only for active tab top-line, selection borders, and focus.
- Shadows: none on cards; only floating surfaces (palette, dropdown popup, toast, mini HUD, dialogs) may use a subtle shadow.
- Motion: 100–160ms ease-out. No decorative pulses except a small live status dot; respect `SystemParameters.ClientAreaAnimation`.
- Status dot: 7px circle in semantic colour; accent/ running colour when active, neutral when idle; optional slow opacity pulse only while running/recording.

## 5. Shell

- **Title bar (row 0):** WPF-UI `TitleBar` for window drag, Snap Layouts, caption buttons. Left: app icon + "Keyline" + muted mono "WORKBENCH". Right: workspace/profile selector styled like an editor workspace picker (mono secondary label "PROFILE", ComboBox with current profile name) plus a compact "..." profile-actions menu (New, Duplicate, Rename, Export profile…, Import profile…, Delete). A `Ctrl+K` command button (search icon + "Commands" + keycap) sits before the status pill.
- **Editor tab strip (row 1):** rectangular tabs, left aligned, like editor tabs: each tab has an icon, label, and optional small status dot (Auto Clicker tab shows a dot while clicking/recording; Macro tab while macro active/recording). Active tab: `Surface` background, 2px accent top border, primary text; inactive: transparent/canvas, secondary text, hover `SurfaceHover`. Tabs keep `AutomationProperties.Name` = "Auto Clicker tab" / "Macro tab" / "Settings tab". Right side of the strip: status pill (LED + text, e.g. "Idle", "Clicking", "Paused", "Recording 00:12") and Stop All (square-ish danger-filled button, strong when active; `AutomationProperties.Name="Stop all automation"`).
- **Content (row 2):** active view. Content background = shell/canvas; panes use Surface with borders.
- **Status bar (row 3):** 28px, editor-style segmented bar. Left: state segment (dot + state text, tinted); next: trigger hint (mono, e.g. `F6 start/stop · F5 capture · F7 record`); flexible spacer; right segments separated by 1px dividers: profile name, "Saved"/"Saving…", active theme name, count of macros or "HUD on" indicator if enabled. Mono 11px.
- **Mini HUD toggle / state:** see section 10.

## 6. Auto Clicker — "Configuration" + "Monitor"

Two-pane workspace at width ≥ 900: left Configuration (≈ 58%), right Monitor (≈ 42%). Compact (< 900): condensed live strip at top (state dot, clicks, elapsed, Start/Stop), then a single scroll column: Configuration, Monitor.

### Left pane — Configuration
One flat panel (Surface, 1px border, 8px radius) with a mono pane header `CONFIGURATION` and sections separated by 1px dividers. Each section has a small mono label and an optional caption; controls align in a tidy form grid.

1. **INTERVAL** — four compact fields Hours / Minutes / Seconds / Ms with unit labels; right side shows `CPS` and a mono readout (e.g. `10.0 CPS`) in accent. Warning line when effective interval < 20 ms: "Best-effort timing below 20 ms." 
2. **CLICK** — segmented `Left / Right / Middle` and `Single / Double / Triple`. Below, a compact "advanced" row (always visible, not collapsed): `Button hold` numeric ms (0 = tap) and `Multi-click gap` numeric ms. Tooltips explain hold and gap behavior.
3. **REPEAT** — segmented `Until stopped / After N clicks / After duration`; inline numeric input appears for count or seconds.
4. **POSITION** — segmented `Follow cursor / Fixed point`; when Fixed: X/Y mono readout, "Pick on screen", "Use cursor", capture-hotkey keycap, and inline validation. No helper captions.
5. **ACTIVATION & TIMING** — `Activation` segmented `Toggle / Hold`: Toggle = press the hotkey to start/stop; Hold = click only while the hotkey is held (release stops). Start delay seconds field. Show the active hotkey as a keycap chip or "Not set" (from profile StartStopClickerHotkey). Validation messages inline beneath the relevant field; summary banner at the top of the pane if errors exist (and Start disabled). A short warning appears only when Hold mode is selected with no primary hotkey bound.

### Right pane — Monitor
One flat panel with mono header `MONITOR` and status pill at right.

- **Hero row:** circular progress ring (custom-drawn arc, 132–148px, track + accent arc; percent in mono at center when a finite target exists, otherwise show a small cursor glyph or infinity mark) beside a large JetBrains Mono live click counter with label `CLICKS`, elapsed mono `ELAPSED 00:00.0` and, when applicable, target text `of 500` or `12.0 / 30.0 s`. Ring animates smoothly (or at the 10 Hz status cadence) and shows full accent arc briefly at completion before resetting.
- **Primary action:** full-width tactile Start button: accent fill, dark/white readable label ("Start clicking" / "Stop clicking"), keycap chip `F6`; when error, show error text under it. No helper caption under the button.
- **CPS section:** `CPS` mono header + `NOW 9.9 · AVG 10.0 · PEAK 10.4` readouts; custom sparkline (last 60 samples, ~30–60 s window): accent 1.75px line, soft accent area fill underneath, hairline baseline grid, small accent dot at latest point. Empty state: flat baseline + "No samples yet".
- **OUTPUT log:** mono header `OUTPUT` with a clear icon button. Terminal-style inset (`#0D1218` in dark themes / SurfaceAlt in light, hairline border, 5px radius, max height ~150px, scrollable, auto-scroll to newest). Lines like:
  `12:04:31.250  ready   profile Default · 100 ms · 10 CPS`
  `12:04:33.112  start   clicker · toggle · until stopped`
  `12:04:35.008  done    clicks 128 · avg 9.9 cps · peak 10.4 cps`
  `12:04:41.020  error   <message>`
  Timestamps and tags in mono 11px; tags colored by kind (ready muted, start/ done accent or running, stop muted, error danger, record/warn warning). Keep last 60 lines.
- **RECENT RUNS:** listed below or as the bottom sub-section (max 5 visible with a scroll if more): compact rows with outcome dot, mode badge, profile/target name, mono clicks, duration, avg/peak CPS, relative start time (e.g. `14:02`). Empty state: "No runs yet." A small "Clear" text button clears history after updating settings.
- Compact layout puts Monitor after Configuration, with hero/Start condensed into the sticky strip; the full Monitor below keeps sparkline/log/history.

## 7. Macro — Explorer · Timeline · Inspector

Wide (≥1200): three panes `EXPLORER` 240px | `TIMELINE` flexible | `INSPECTOR` 300px. Medium (900–1199): Explorer 220px + single main column (toolbar, timeline, inspector stacked). Compact (<900): macro selector strip at top + toolbar + timeline + inspector. Re-parenting the existing Timeline/Inspector panel instances is fine if state stays intact.

### Explorer (library)
Flat Surface panel, header `EXPLORER` with count badge and `+` new-macro icon button. Search field below. Macro rows are compact (no chunky cards): type glyph (`Code24` for recorded, `ArrowRepeatAll20` for hold-to-repeat) in an icon tile, name, second line mono meta (`3 actions · 1.2 s` or `100 ms · 40 ms · Hold`), right-side trigger keycap or `No trigger`, accent 2px left bar + selected surface for selection, small live indicator when that macro is playing. Footer icon bar: import, export, duplicate, delete (disabled states + tooltips + AutomationProperties.Name). Buttons for New/Import also appear in the empty state.

### Timeline pane
Flat Surface panel, header row: selected `<macro name>` in mono + type badge; right side: `Insert wait`, `Record` (F7 red accent with record glyph; becomes Stop while recording/countdown), and playback controls `Play` / `Pause|Resume` / `Stop` with keycap hints. Record is visually primary when idle; Play primary for the selected macro. Toolbar also shows current playback speed (e.g. `1.25×`) when playing.

- **Timeline as editor lines:** a gutter column of right-aligned mono line numbers (`01`, `02`, …) separated by a hairline vertical rule, then each action row. Row structure: drag handle (`⋮⋮` glyph) at far left, action glyph tile, action label in semibold (e.g. `Key F`, `Left mouse`, `Wheel up`, `Wait`), inline editable fields: `delay` (ms before) and `hold` (ms, presses only) as compact numeric inputs with mono labels, and row actions: edit key/button (only presses), duplicate, delete. Hover highlights the row; selected row highlights with hairline accent border; drag-over shows an accent insertion line between rows. Empty state: centered icon + "No actions yet" + Record button.
- **Timeline 2.0 interactions:**
  - Drag reorder: pointer drag on the handle/row reorders `Macro.Actions`, updates line numbers, selects the moved row, marks dirty.
  - Duplicate action: inserts a copy immediately after the source and selects it.
  - Edit key/button: for key actions, clicking the key field enters capture mode ("Press a key…", Esc cancels, modifier keys are allowed as targets); next key sets `Code` and `ScanCode = HotkeyFormatter.GetScanCode(vk)` and updates the label. For mouse actions, a small inline ComboBox/menu selects Left/Right/Middle/X1/X2. Wheel rows may show delta sign in label.
  - Insert wait: adds `Wait 500 ms` after the selected action (or appends) and selects it.
  - Playback speed: inspector numeric/stepper 0.5–2.0 in 0.05 steps with quick chips 0.5×, 1×, 1.5×, 2×; displayed in toolbar while playing.
  - Pause/Resume: active while a recorded macro is playing; shows Pause when running and Resume when paused; engine paused state reflected in status pill, tab dot, macro row, and inspector banner. Disable editing while that macro is playing or paused; Stop first.
- For Hold-to-Repeat macros the timeline area shows a Workbench "properties" card (not a timeline): target key/mouse (read-only mono chip), Hold interval ms, Button hold ms, summary sentence, and a hint to assign a trigger; inspector handles trigger/name.

### Inspector pane
Flat Surface panel, header `INSPECTOR`. Fields: Name (text), Description (multiline optional), Type badge, Trigger hotkey (`HotkeyCaptureBox`), Playback segmented (`Once / Repeat N / Loop`), repeat count (when Repeat), Loop gap ms (for repeat/loop), Playback speed (for Recorded), duration summary in mono (effective duration = iteration duration / speed; loop shows per-iteration and total for repeat count), and for HoldToRepeat interval/hold editable values. Error messages inline. Active edit-lock notice banner at top (`Playing — editing locked. Stop playback to edit.`). Bottom actions: Duplicate, Export, Delete (danger ghost). Autosave as before.
- Play flow from UI: if any activity is active, StopAll first, then Configure + ToggleMacro. Pause button calls `engine.ToggleMacroPause()`. For Hold-to-Repeat and Hold Key, Play is disabled and the properties summary shows the hold binding.

## 8. Settings — full-width Workbench grid

No centered narrow column and no About/risk/README card. Use full available width with 24px horizontal padding and a 12-column grid. At content width ≥ 960 DIP use two columns per row: row 1 `Appearance` (5/12) + `Global hotkeys` (7/12); row 2 `Application` (5/12) + `Data` (7/12). Below 960 DIP stack all four full-width in one column. Panes are flat Surface panels with mono pane headers, not chunky cards.

- **APPEARANCE** — Theme dropdown (custom Workbench ComboBox) plus palette preview. The dropdown is the only theme selector: closed state shows a 4-swatch palette strip + theme name + badge + chevron; opened list shows 10 items each with 4-swatch strip, name, badge (`Follows Windows`, `Light`, `Dark`, `Coding · Dark`, `Coding · Light`), selected check; keyboard navigable, scrollable if needed, grouped visually with subtle separator labels via item templates or simply ordered and badged. Selecting applies live and persists. No tile gallery. Below the dropdown: a compact "Palette preview" inset showing Canvas / Surface / Text / Accent / Secondary swatches with mono hex or labels. Keep helper copy minimal.
- **GLOBAL HOTKEYS** — Six rows plus Next profile with title + short description left and HotkeyCaptureBox right; use `HotkeyCaptureBox` unchanged functionally. Reset to defaults button + short note; validation error inline.
- **APPLICATION** — toggles for Show tray icon, Minimize to tray on close, Show mini HUD (persists and shows/hides the HUD immediately), Mini HUD content toggles, and Recording pre-roll. Descriptions stay brief; the tray-icon and minimize-to-tray dependency is explained inline when relevant.
- **DATA** — data folder path in mono inset, Copy path + Open folder buttons, data note when persistence disabled.
- Remove `App.ThemeTile` gallery usage from SettingsView; if the style becomes unused, remove or repurpose it. Keep SettingsView x:Name if code-behind relies on it none.

## 9. Command palette

Triggered by `Ctrl+K` (also `Ctrl+Shift+P` optional) or the header Commands button. Overlay inside the main window above all content (scrim `App.Scrim`, click scrim closes). Panel width = min(640, window width − 48), positioned near the top (≈ 10–12% from top), max height ≈ 420px. Flat Workbench floating panel (Surface, 1px BorderStrong, 8px radius, subtle shadow).

- Search field at top (auto-focused) with search glyph and placeholder "Search commands…"; Esc closes; Up/Down moves selection; Enter executes; Home/End optional; mouse hover selects, click executes; wheel/keys scroll selected item into view.
- Commands (at minimum):
  - Navigate: Go to Auto Clicker, Go to Macro, Go to Settings.
  - Automation: Start/Stop Auto Clicker, Stop All, Start/Stop Recording, Pause/Resume Macro Playback, Stop Macro Playback, Toggle Mini HUD, New Macro.
  - Profiles: each profile "Switch profile: <name>", Export current profile…, Import profile bundle….
  - Macros: "Play macro: <name>" for up to 12 recorded macros in the active profile (disabled or omitted for hold-to-repeat).
  - Theme: "Theme: <name>" for each of the 10 themes.
  - Data: Open data folder.
- Row layout: icon tile, title (semibold), group label mono muted at right, optional shortcut hint keycap. Selected row uses accent-tinted surface + 2px accent bar or border. Empty search result state: "No commands match “query”." Filtering is case-insensitive over title + group + keywords. Commands rebuild when opened or when relevant state changes. Execute closes palette then runs the action (except while dialog open).
- Add unit-testable command palette view model in App (no engine dependency beyond MainViewModel methods). Code-behind handles focus, key navigation, scroll into view.

## 10. Mini HUD

A small optional always-on-top HUD window (`MiniHudWindow`), owned by the app, shown/hidden by `AppSettings.ShowMiniHud` (default off) via Settings toggle and palette command.

- Size ~300×104 DIP, borderless, transparent-allowed, rounded 10px, Workbench surface with 1px border and floating shadow; draggable by its body; positioned near the top-right of the primary work area on first show; not in taskbar.
- Content: top row = live status dot + state label (Clicking / Holding / Macro / Paused / Recording / Idle / Error) + small mono profile name; middle = big mono click count (or elapsed for non-clicker modes) with small caption (`CLICKS` / `ELAPSED`); right = compact red Stop All button + small "open" icon button (restores/focuses main window); a tiny "×" hides the HUD (sets ShowMiniHud=false and saves).
- HUD binds to the same MainViewModel live state; theme tokens via DynamicResource so it follows the active theme. Stop All works while the main window is minimized/hidden to tray. Closing the main window to tray does not destroy the HUD. App exit disposes HUD cleanly. HUD must never start automation.
- Keep it robust: no owner binding that fails when main window hidden; `ShowActivated=False`, `Topmost=True`, `ShowInTaskbar=False`; `Closing` hides/cancels when toggled off (actual app exit should close it).

## 11. Settings/viewmodel hooks for new features

- `AppSettings.ShowMiniHud`, `AppSettings.RecentRuns` (Core).
- `ClickerConfig.ActivationMode` (Toggle/Hold), `ClickerConfig.HoldMs`, `ClickerConfig.MultiClickGapMs` (Core + engine).
- `MacroDefinition.PlaybackSpeed` (0.5–2.0), `IAutomationEngine.ToggleMacroPause()`, `EngineStatus.IsPaused` (Core + engine).
- `ProfileBundleService.Export(profile, path)` / `Import(path)` (Core).
- Run history entries: `RunHistoryEntry` (Core) appended to settings.RecentRuns newest first, capped at `HistoryLimits.MaxEntries` (10); saved via settings. Telemetry computed from engine status updates; log lines kept in memory (last 60).

## 12. Testing policy for this revamp

Do **not** launch the app during implementation. Verify with builds, unit tests, and static/XAML checks only. The integrator will run one end-to-end runtime pass after all work is merged.

## 13. Revision v1.1 — tab-scoped tools, Hold-to-run, live immediate recording

This section supersedes earlier notes about a 3-second recording countdown, per-macro trigger scope, and hotkey hints where they differ.

- **Primary action hotkey is tab-scoped.** The setting formerly labeled "Start / stop Auto Clicker" is now **Primary action hotkey** (default `F6`). On the Auto Clicker tab it controls the clicker (toggle or hold-to-click). On the Macro tab it plays/stops the selected recorded macro (or holds/starts a Hold-to-Repeat target). On the Settings tab it is inactive. Capture Point (`F5`) is active only on the Auto Clicker tab. Record (`F7`), Stop Macro (`F8`), and Emergency Stop (`Pause`) remain global control hotkeys; `F7` switches to the Macro tab automatically when recording starts.
- **One armed tool, global macro triggers.** Per-macro trigger hotkeys work from every tab (and while minimized to tray); they can't reuse another macro trigger, a global hotkey, or the primary hotkey. The primary action hotkey and Capture Point remain tab-scoped. Switching tabs while a clicker, macro playback, or held run is active stops it first (log + toast). While recording, tab switches are ignored with a toast until recording stops. Play/Start from the command palette or tray routes through the matching tab so the primary hotkey always stays meaningful.
- **Hold to run.** The Inspector "When triggered" segmented control for recorded macros chooses **Tap** (uses Playback Mode) or **Hold to run** (`MacroDefinition.HoldToRun`). Hold to run repeats the macro while its trigger, or the tab's primary hotkey, is physically held. Releasing lets the current pass finish and then stops; `F8`/Stop All/Emergency abort immediately and always release held inputs. Explicit Play still follows Playback Mode.
- **Instant recording.** `F7` or Record enters `Recording` immediately: no countdown, no pre-roll. The recording clock starts at `F7`, but the macro timeline starts at the first captured physical input; leading idle time is not baked into the macro. Status bar/tab dot/Explorer row/toolbar/Inspector all show recording state.
- **Live recording preview.** A temporary `Recording…` draft is inserted at the top of the Explorer and selected. `RecordingProgress` snapshots stream at ~10 Hz (first input immediately) using `MacroRecordingBuilder.BuildLive`, which includes still-held keys/buttons with growing hold durations. The Explorer meta, timeline rows, and durations update in place; editing and macro-library operations are locked. The draft is not written to disk during recording. On stop: empty drafts are discarded with a toast; non-empty drafts become `Recording N`, are saved as `.acmacro`, and stay selected with the primary hotkey armed.
- **Known UI gaps for the next polish pass:** empty-state Record button lacks an AutomationProperties name; recording Explorer meta can truncate at narrow widths; the recording empty state repeats "Listening for first input…" in both the banner and empty card; ComboBoxItem and palette item UIA names are not customized.

## 14. Revision v1.2 — Keyline brand + polish pass

- **Brand:** product and executable renamed to **Keyline** (`Keyline.exe`, version 1.0.0, `Keyline WORKBENCH` titlebar, new K + cyan-playline icon, tray/dialog copy). Internal namespaces remain `AutoClicker.*`; pack URIs use `/Keyline;component/...`. Per-user fallback data now lives in `%APPDATA%\Keyline`, migrating and removing legacy `%APPDATA%\AutoClicker` data after copy verification.
- **Timeline editor polish:** snapshot undo/redo (100 entries, Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z, coalesced text edits), Ctrl/Shift multi-selection with accent bars, bulk strip (move up/down, copy, paste, duplicate, delete; Ctrl+C/V/D, Alt+Up/Down, Delete, Esc), block drag for multi-selection, accessible row/button names.
- **Recording polish:** optional pre-roll in Settings → Application (Off / 1 / 2 / 3 / 5 s, default Off); amber `PRE-ROLL x.xs` tab/panel/progress/cancel; engine returns to `CountdownRecording` only when enabled; recording undo (`Undo last` banner button and Ctrl+Z while recording) calls `RemoveLastRecordedAction`; draft Explorer meta is just the action count plus the red REC chip; recording empty state is de-duplicated.
- **Command palette v2:** scored fuzzy subsequence matching with title match spans highlighted in accent, session recents (max 6) shown first under RECENT for empty query, readable UIA item names, "Show keyboard shortcuts" and "Undo last recorded action" commands.
- **Shortcut cheat-sheet:** `?`, `F1`, or palette command; scrim overlay with Primary action, Recording & global, In-app, and Timeline Editor sections; suppressed while typing or when another overlay/capture is active; Esc/scrim/close button dismisses.
- **HUD v2:** expanded (316×128 window) / compact (256×88) layouts with collapse toggle persisted via `MiniHudCompact`; saved position (`MiniHudLeft`/`MiniHudTop`, DIPs); 48-DIP virtual-screen edge snapping with on-screen clamping; edge-anchored resize; `ArmedToolText` badge; red REC / amber pre-roll styling; compact Stop icon; accessible names.
- **Theme extras:** accent override (`AppSettings.AccentColorOverride`, `ThemeService.SetAccentOverride`, `Initialize(theme, accentOverride)`) with nine presets + Theme default chips; override beats coding/system accents with luminance/contrast-safe derived brushes and on-accent ink; clearing restores theme/system accent; palette preview reflects the override. Settings theme ComboBox items get runtime UIA names; HelpText on hotkey capture.
- **Accessibility/polish:** accessible names on new bulk/undo/overlay/HUD controls; palette/theme item names; compact/expanded HUD names; README/SCOPE updated for Keyline. Remaining small known items: HUD bottom snap uses the virtual-screen bottom (may overlap a bottom taskbar); timeline shortcuts only act with focus in the timeline pane; pre-roll Settings copy says "after the pre-roll if set".
