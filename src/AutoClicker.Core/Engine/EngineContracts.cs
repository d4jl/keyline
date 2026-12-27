using AutoClicker.Core.Models;

namespace AutoClicker.Core.Engine;

/// <summary>A throttle-friendly snapshot of what the automation engine is doing.</summary>
public sealed record EngineStatus
{
    public static EngineStatus Idle { get; } = new();

    public EngineActivity Activity { get; init; } = EngineActivity.Idle;

    /// <summary>Name of the active macro, or a countdown label.</summary>
    public string? Detail { get; init; }

    /// <summary>Last user-facing message. Used for errors and informational notices.</summary>
    public string? Message { get; init; }

    public long ClickCount { get; init; }

    public double ElapsedMs { get; init; }

    public long? TargetClicks { get; init; }

    public double? TargetDurationMs { get; init; }

    /// <summary>True while recorded macro playback is paused (Activity stays RunningMacro).</summary>
    public bool IsPaused { get; init; }

    public bool IsActive => Activity is not (EngineActivity.Idle or EngineActivity.Error);

    public bool IsError => Activity == EngineActivity.Error;
}

public sealed class PointCapturedEventArgs : EventArgs
{
    public PointCapturedEventArgs(CursorPoint position)
    {
        Position = position;
    }

    public CursorPoint Position { get; }
}

/// <summary>Throttled live preview of the recording in progress. Actions include presses still being held, closed at the current time.</summary>
public sealed class RecordingProgressEventArgs : EventArgs
{
    public RecordingProgressEventArgs(IReadOnlyList<MacroAction> actions, double elapsedMs, int rawEventCount)
    {
        Actions = actions;
        ElapsedMs = elapsedMs;
        RawEventCount = rawEventCount;
    }

    /// <summary>Grouped actions so far; timestamps are normalized so the first captured input starts at delay 0.</summary>
    public IReadOnlyList<MacroAction> Actions { get; }

    /// <summary>Time since recording actually started (for the REC timer), in milliseconds.</summary>
    public double ElapsedMs { get; }

    public int RawEventCount { get; }
}

public sealed class RecordingCompletedEventArgs : EventArgs
{
    public RecordingCompletedEventArgs(
        IReadOnlyList<MacroAction> actions,
        RecordingStopReason reason,
        double durationMs)
    {
        Actions = actions;
        Reason = reason;
        DurationMs = durationMs;
    }

    public IReadOnlyList<MacroAction> Actions { get; }

    public RecordingStopReason Reason { get; }

    public double DurationMs { get; }
}

/// <summary>
/// High-level automation engine implemented by <c>AutoClicker.Input.AutomationEngine</c>.
/// All methods are safe to call from the UI thread. State changes are published through
/// <see cref="StatusChanged"/>; live updates while running are throttled to about 10 per second.
/// </summary>
public interface IAutomationEngine : IDisposable
{
    EngineStatus Status { get; }

    event EventHandler<EngineStatus>? StatusChanged;

    /// <summary>Raised when the configured Capture Point hotkey is pressed while idle or while the clicker is active.</summary>
    event EventHandler<PointCapturedEventArgs>? PointCaptured;

    /// <summary>Raised once when a recording stops for any reason. Actions may be empty.</summary>
    event EventHandler<RecordingCompletedEventArgs>? RecordingCompleted;

    /// <summary>
    /// Raised while recording, throttled to about 10 Hz, with a live snapshot of grouped actions.
    /// The first progress event is raised as soon as the first physical input is captured. Leading idle time
    /// between pressing Record and the first input is not included in action delays.
    /// </summary>
    event EventHandler<RecordingProgressEventArgs>? RecordingProgress;

    /// <summary>
    /// When true, all global hotkeys are ignored. The UI sets this while capturing a new hotkey binding.
    /// </summary>
    bool IsHotkeySuspended { get; set; }

    /// <summary>
    /// Supplies the clicker settings, macro library (including triggers), and global hotkeys.
    /// Copies the inputs. Safe to call at any time; changes apply to the next start request.
    /// </summary>
    void Configure(ClickerConfig clicker, IReadOnlyList<MacroDefinition> macros, HotkeySettings hotkeys);

    /// <summary>
    /// Selects which workspace owns the tab-scoped primary action and Capture Point hotkeys:
    /// <list type="bullet">
    /// <item><see cref="WorkspaceTool.AutoClicker"/>: the primary hotkey (StartStopClicker) drives the clicker and CapturePoint works.</item>
    /// <item><see cref="WorkspaceTool.Macro"/>: the primary hotkey drives the selected macro (<paramref name="selectedMacroId"/>; recorded tap/HoldToRun or HoldToRepeat); capture is ignored.</item>
    /// <item><see cref="WorkspaceTool.None"/>: primary and capture hotkeys are ignored (Settings tab).</item>
    /// </list>
    /// Per-macro trigger hotkeys are global and active in every workspace. Record, StopMacro, and
    /// EmergencyStop also remain global control hotkeys. Default before the first call is AutoClicker.
    /// Manual methods (StartClicker, ToggleMacro, StopAll, ...) are unaffected and remain mutually exclusive through engine state.
    /// </summary>
    void SetActiveWorkspace(WorkspaceTool workspace, string? selectedMacroId);

    /// <summary>
    /// Starts the clicker when idle; stops (or cancels the countdown) when the clicker is active.
    /// Returns true if clicking/countdown was started, false otherwise.
    /// </summary>
    bool ToggleClicker();

    /// <summary>Starts the clicker or its countdown when idle. Returns false if another activity is active or input is invalid.</summary>
    bool StartClicker();

    void StopClicker();

    /// <summary>
    /// Sets the optional recording pre-roll (0–5 seconds, default 0). When non-zero, StartRecording enters
    /// EngineActivity.CountdownRecording for that many seconds (Status.ElapsedMs counts up, TargetDurationMs = pre-roll ms)
    /// before entering Recording. StopRecording/F7/Emergency during the countdown cancel it to Idle with no RecordingCompleted.
    /// </summary>
    void SetRecordingPreRoll(int seconds);

    /// <summary>
    /// Starts recording when idle (after the configured pre-roll, which is 0 by default). Returns false if another activity is active.
    /// Once Recording starts, leading idle time before the first captured input is trimmed from the macro
    /// (the first action's DelayBeforeMs is 0). While recording, <see cref="RecordingProgress"/> fires at about 10 Hz.
    /// </summary>
    bool StartRecording();

    /// <summary>
    /// While Recording only: removes the most recently completed captured action (the last wheel event, or the last
    /// completed key/button press pair) when no captured key or button is currently held. Remaining events are
    /// re-normalized so the first remaining (or next) captured input is at 0 ms; a RecordingProgress snapshot is emitted
    /// immediately afterwards (possibly with zero actions). Returns false when not recording, when a captured key/button is
    /// still held, when there are no actions to remove, or when an excluded/control key is held that would corrupt pairing.
    /// </summary>
    bool RemoveLastRecordedAction();

    /// <summary>Stops/cancels recording or the recording countdown. Completed recordings raise <see cref="RecordingCompleted"/>.</summary>
    void StopRecording();

    /// <summary>
    /// Starts a recorded macro (once, N times, or loop toggle) when idle, or stops it when already active.
    /// This explicit method is unaffected by HoldToRun (UI Play / command palette always use PlaybackMode).
    /// Hold-to-repeat macros cannot be started with this method and return false. Returns true if playback started.
    /// </summary>
    bool ToggleMacro(string macroId);

    /// <summary>
    /// Pauses or resumes recorded macro playback while Activity is RunningMacro. Pausing completes any press already
    /// in progress, releases its input, and freezes before/inside the next wait so no key stays held. Returns true when
    /// playback is running after the call and the pause state was toggled; false when no recorded macro is playing.
    /// </summary>
    bool ToggleMacroPause();

    /// <summary>
    /// Pauses or resumes the active pausable automation: a running clicker or recorded macro playback.
    /// Returns true when the pause state was toggled; false when nothing pausable is active.
    /// </summary>
    bool TogglePause();

    /// <summary>Stops recorded macro playback, hold-to-repeat, or hold-key.</summary>
    void StopMacro();

    /// <summary>Raised on the input dispatcher thread when the app-level Next Profile hotkey is pressed.</summary>
    event EventHandler? ProfileSwitchRequested;

    /// <summary>Immediately stops every activity, releases all held inputs, and returns to Idle (or Error if stopping failed).</summary>
    void StopAll();

    CursorPoint GetCursorPosition();

    /// <summary>Clears a sticky error state and returns to Idle.</summary>
    void ClearError();
}
