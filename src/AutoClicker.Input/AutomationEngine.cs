using System.Collections.Concurrent;
using System.ComponentModel;
using AutoClicker.Core.Engine;
using AutoClicker.Core.Models;
using AutoClicker.Core.Services;
using AutoClicker.Input.Win32;

namespace AutoClicker.Input;

/// <summary>
/// Windows implementation of <see cref="IAutomationEngine"/> using low-level hooks and SendInput.
/// Use the public parameterless constructor from the application.
/// </summary>
public sealed class AutomationEngine : IAutomationEngine
{
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLShift = 0xA0;
    private const int VkRShift = 0xA1;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;
    private const int VkLMenu = 0xA4;
    private const int VkRMenu = 0xA5;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    private const int WorkerJoinTimeoutMs = 2000;
    private const double LiveThrottleMs = 100.0;
    private const double RecordingProgressThrottleMs = 100.0;

    private enum ControlHotkey
    {
        StartStopClicker,
        CapturePoint,
        Record,
        StopMacro,
        PauseResume,
        ProfileSwitch,
        EmergencyStop,
    }

    private enum SessionKind
    {
        ClickerCountdown,
        ClickerRun,
        RecordCountdown,
        Recording,
        RecordingFinalizing,
        Macro,
        Hold,
        HoldKey,
    }

    private enum InputEventKind
    {
        KeyDown,
        KeyUp,
        MouseDown,
        MouseUp,
        Wheel,
    }

    private readonly record struct InputEvent(InputEventKind Kind, int Code, int ScanCode, int WheelDelta = 0);

    private sealed record RecordingClaim(
        List<RecordedInput> Raw,
        RecordingStopReason Reason,
        double DurationMs,
        string? ForcedError = null);

    private sealed class TriggerBinding
    {
        public HotkeyBinding Binding { get; init; } = null!;

        public MacroDefinition Macro { get; init; } = null!;
    }

    private sealed class ConfigSnapshot
    {
        public ClickerConfig Clicker { get; init; } = new();

        public List<MacroDefinition> Macros { get; init; } = new();

        public HotkeySettings Hotkeys { get; init; } = new();

        public Dictionary<HotkeyBinding, ControlHotkey> ControlHotkeys { get; init; } = new();

        public List<TriggerBinding> Triggers { get; init; } = new();

        public HashSet<int> ExcludedKeys { get; init; } = new();

        public HashSet<int> ExcludedMouseButtons { get; init; } = new();
    }

    private sealed class WorkSession
    {
        public SessionKind Kind;

        public ConfigSnapshot Config = null!;

        public CancellationTokenSource Cts { get; } = new();

        public Thread? Worker;

        public string? MacroId;

        public MacroDefinition? Macro;

        /// <summary>Session request time (before any countdown).</summary>
        public long StartTicks;

        /// <summary>Clicker run start (after countdown) or recording start (after countdown).</summary>
        public long RunStartTicks;

        public bool StopRequested;

        // Hold-to-repeat trigger (kind + code are compared on release; modifiers only matter on press).
        public HotkeyBinding? Trigger;

        // Clicker hold-to-click trigger: set when this clicker run was started by holding the
        // Start/Stop hotkey in Hold activation mode. Cleared automatically when the session ends.
        public HotkeyBinding? ClickerHoldTrigger;

        // Held run: a recorded macro with HoldToRun started by holding the primary hotkey or a macro trigger.
        public bool HoldToRun;

        /// <summary>Set on physical trigger release: finish the current iteration, then end Idle.</summary>
        public bool FinishIterationRequested;

        /// <summary>Binding that started this held run (Kind+Code compared on release, modifiers ignored).</summary>
        public HotkeyBinding? HeldRunTrigger;

        /// <summary>Cancelled when the held-run trigger is released so waits/pauses wake promptly.</summary>
        public CancellationTokenSource? HeldRunReleaseWakeCts;

        // Recording pre-roll countdown (0 = immediate recording).
        public long PreRollMs;

        public long CountdownEndTicks;

        // Recording live-progress state (guarded by _gate).
        public bool HasFirstInput;

        public long FirstInputTicks;

        public double LatestNormalizedMs;

        public bool ProgressEmitted;

        public long LastProgressTicks;

        /// <summary>Incremented on every captured-event mutation (append or undo) so stale snapshots can be skipped.</summary>
        public long ProgressEpoch;

        /// <summary>Epoch of the most recently emitted progress snapshot (guarded by _gate).</summary>
        public long LastEmittedProgressEpoch;

        /// <summary>Cancelled to wake the recording worker for the first immediate progress snapshot; replaced when consumed.</summary>
        public CancellationTokenSource? ProgressWakeCts;

        public List<CancellationTokenSource>? RetiredProgressWakeCts;

        // Recorded macro pause/resume state (guarded by _gate unless noted).
        public bool PauseRequested;

        /// <summary>True while the worker is actually parked in the paused state (no input held).</summary>
        public bool IsPaused;

        /// <summary>Worker-thread pause accounting: pause start timestamp and accumulated paused ticks.</summary>
        public long PauseStartedTicks;

        public long PausedTicksTotal;

        /// <summary>Cancelled to wake delay/gap waits when a pause is requested; replaced on resume.</summary>
        public CancellationTokenSource? PauseWakeCts;

        /// <summary>Superseded wake sources, disposed when the macro worker exits.</summary>
        public List<CancellationTokenSource>? RetiredPauseCts;

        /// <summary>Set while playback may run; reset while paused. Worker waits on this to resume.</summary>
        public readonly ManualResetEventSlim ResumeSignal = new(true);

        // Clicker state.
        public ClickerConfig? Clicker;

        public long ClickCount;

        public int ClicksPerTick;

        public long? TargetClicks;

        public double? TargetDurationMs;

        // Recording state (guarded by _gate).
        public List<RecordedInput>? Recorded;

        public bool FinalizeClaimed;

        /// <summary>Set once recording finalization (status + RecordingCompleted) has finished.</summary>
        public readonly ManualResetEventSlim Finalized = new(false);

        // Currently held synthetic inputs (guarded by _gate). Multiple keys/buttons can be held
        // simultaneously for overlapping holds (KeyDown/KeyUp and MouseButtonDown/Up actions).
        public readonly Dictionary<int, int> HeldKeys = new();

        public readonly HashSet<MouseButtonKind> HeldMouseButtons = new();
    }

    private readonly IInputInjector _injector;
    private readonly IInputHook _hook;
    private readonly IPreciseWaiter _waiter;
    private readonly IEngineClock _clock;
    private readonly double _throttleTicks;

    private readonly object _gate = new();
    private readonly object _eventGate = new();

    private EngineStatus _status = EngineStatus.Idle;
    private long _statusSeq;
    private long _raisedSeq;

    private ConfigSnapshot _config = new();
    private WorkSession? _session;
    private long _lastLiveTicks;

    // Workspace-scoped hotkey routing (guarded by _gate).
    private WorkspaceTool _activeWorkspace = WorkspaceTool.AutoClicker;
    private string? _selectedMacroId;

    // Optional recording pre-roll in milliseconds (guarded by _gate; default 0 = immediate recording).
    private long _recordingPreRollMs;

    // Dispatcher-thread-only state.
    private readonly HashSet<int> _keysDown = new();
    private readonly HashSet<MouseButtonKind> _buttonsDown = new();

    private int _hotkeySuspended;
    private int _disposed;

    // Input dispatch queue (hook thread -> dispatcher thread).
    private readonly ConcurrentQueue<InputEvent> _inputQueue = new();
    private readonly AutoResetEvent _inputSignal = new(false);
    private readonly Thread _dispatcherThread;
    private volatile bool _dispatcherStop;
    private long _inputEnqueued;
    private long _inputProcessed;

    /// <summary>
    /// Windows implementation of <see cref="IAutomationEngine"/> using real low-level hooks,
    /// SendInput injection, and a high-resolution waitable timer.
    /// </summary>
    public AutomationEngine()
        : this(CreateDefaultDependencies())
    {
    }

    private AutomationEngine((IInputInjector Injector, IInputHook Hook, IPreciseWaiter Waiter, IEngineClock Clock) deps)
        : this(deps.Injector, deps.Hook, deps.Waiter, deps.Clock)
    {
    }

    private static (IInputInjector, IInputHook, IPreciseWaiter, IEngineClock) CreateDefaultDependencies()
    {
        var clock = new StopwatchClock();
        return (new SendInputInjector(), new WindowsInputHook(), new HighResolutionWaiter(clock), clock);
    }

    /// <summary>Test seam: injects fake input, hook, waiter, and clock implementations.</summary>
    internal AutomationEngine(IInputInjector injector, IInputHook hook, IPreciseWaiter waiter, IEngineClock clock)
    {
        _injector = injector ?? throw new ArgumentNullException(nameof(injector));
        _hook = hook ?? throw new ArgumentNullException(nameof(hook));
        _waiter = waiter ?? throw new ArgumentNullException(nameof(waiter));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _throttleTicks = Math.Max(1, (long)Math.Round(_clock.Frequency * LiveThrottleMs / 1000.0));
        _lastLiveTicks = long.MinValue / 2;

        _hook.KeyChanged += OnHookKeyChanged;
        _hook.MouseButtonChanged += OnHookMouseButtonChanged;
        _hook.Wheel += OnHookWheel;

        _dispatcherThread = new Thread(DispatcherMain)
        {
            IsBackground = true,
            Name = "AutoClicker.InputDispatch",
        };
        _dispatcherThread.Start();

        try
        {
            _hook.Start();
        }
        catch (Exception ex)
        {
            // The engine still works without global hotkeys; surface the failure.
            var status = new EngineStatus
            {
                Activity = EngineActivity.Error,
                Message = "Global hotkeys could not be started: " + ex.Message,
            };
            lock (_gate)
            {
                _status = status;
                _statusSeq++;
            }
        }
    }

    // ------------------------------------------------------------------
    // IAutomationEngine
    // ------------------------------------------------------------------

    public EngineStatus Status => Volatile.Read(ref _status);

    public event EventHandler<EngineStatus>? StatusChanged;

    public event EventHandler<PointCapturedEventArgs>? PointCaptured;

    public event EventHandler<RecordingCompletedEventArgs>? RecordingCompleted;

    public event EventHandler<RecordingProgressEventArgs>? RecordingProgress;

    public event EventHandler? ProfileSwitchRequested;

    public void SetActiveWorkspace(WorkspaceTool workspace, string? selectedMacroId)
    {
        if (!Enum.IsDefined(typeof(WorkspaceTool), workspace))
        {
            workspace = WorkspaceTool.None;
        }

        lock (_gate)
        {
            _activeWorkspace = workspace;
            _selectedMacroId = selectedMacroId;
        }
    }

    public bool IsHotkeySuspended
    {
        get => Volatile.Read(ref _hotkeySuspended) != 0;
        set => Volatile.Write(ref _hotkeySuspended, value ? 1 : 0);
    }

    public void Configure(ClickerConfig clicker, IReadOnlyList<MacroDefinition> macros, HotkeySettings hotkeys)
    {
        ArgumentNullException.ThrowIfNull(clicker);
        ArgumentNullException.ThrowIfNull(macros);
        ArgumentNullException.ThrowIfNull(hotkeys);

        var snapshot = BuildConfigSnapshot(clicker, macros, hotkeys);
        Volatile.Write(ref _config, snapshot);
    }

    public bool ToggleClicker()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        SessionKind? kind;
        lock (_gate)
        {
            kind = _session?.Kind;
        }

        if (kind is SessionKind.ClickerCountdown or SessionKind.ClickerRun)
        {
            StopClickerCore();
            return false;
        }

        if (kind != null)
        {
            return false;
        }

        return StartClicker();
    }

    public bool StartClicker() => StartClickerCore(holdHotkey: null);

    /// <summary>
    /// Starts the clicker. When <paramref name="holdHotkey"/> is supplied the run is latched to that
    /// physical trigger and stops when the trigger is released (Hold activation mode).
    /// </summary>
    private bool StartClickerCore(HotkeyBinding? holdHotkey)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        var cfg = Volatile.Read(ref _config);
        ClickerConfig clicker = cfg.Clicker.Clone();

        ValidationResult result;
        try
        {
            result = ClickerConfigValidator.Validate(clicker);
        }
        catch (Exception ex)
        {
            return SetErrorIfIdle("Clicker settings could not be validated: " + ex.Message);
        }

        // Defensive guard for fields whose validation may lag behind the contract.
        if (result.IsValid && (!double.IsFinite(clicker.HoldMs) || clicker.HoldMs < 0))
        {
            result = ValidationResult.Error("HoldMs", "Click hold duration must be 0 ms or greater.");
        }

        if (result.IsValid && !Enum.IsDefined(clicker.ActivationMode))
        {
            result = ValidationResult.Error("ActivationMode", "Choose a supported clicker activation mode.");
        }

        WorkSession? session = null;
        EngineStatus? status = null;
        long seq = 0;

        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || _session != null)
            {
                return false;
            }

            if (!result.IsValid)
            {
                string message = string.IsNullOrWhiteSpace(result.ErrorSummary)
                    ? "The clicker settings are invalid."
                    : result.ErrorSummary;
                status = ErrorStatus(message);
                seq = SetStatusLocked(status);
            }
            else
            {
                session = CreateClickerSession(cfg, clicker);
                session.ClickerHoldTrigger = holdHotkey;
                _session = session;
                status = BuildClickerStartStatus(session);
                seq = SetStatusLocked(status);
            }
        }

        RaiseStatus(status!, seq);
        if (session != null)
        {
            StartWorker(session, "AutoClicker.Clicker", () => ClickerWorkerMain(session));
            return true;
        }

        return false;
    }

    public void StopClicker()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        StopClickerCore();
    }

    private void StopClickerCore()
    {
        WorkSession? s;
        lock (_gate)
        {
            s = _session;
            if (s == null || s.Kind is not (SessionKind.ClickerCountdown or SessionKind.ClickerRun))
            {
                return;
            }

            CancelSessionLocked(s);
        }

        FinishStoppingClicker(s);
    }

    private void FinishStoppingClicker(WorkSession s)
    {
        FinishStopping(s, () => s.Kind == SessionKind.ClickerRun ? BuildClickerFinalStatus(s) : EngineStatus.Idle);
    }

    /// <summary>
    /// Stops a Hold-activation clicker when its physical trigger is released. Runs even when
    /// <see cref="IsHotkeySuspended"/> is true (safety), and never stops unrelated activities.
    /// </summary>
    private void StopHeldClickerIfTriggerReleased(bool isKey, int code)
    {
        WorkSession? s;
        lock (_gate)
        {
            s = _session;
            if (s == null || s.Kind is not (SessionKind.ClickerCountdown or SessionKind.ClickerRun))
            {
                return;
            }

            var trigger = s.ClickerHoldTrigger;
            if (trigger == null)
            {
                return;
            }

            var expectedKind = isKey ? HotkeyKind.Key : HotkeyKind.MouseButton;
            if (trigger.Kind != expectedKind || trigger.Code != code)
            {
                return;
            }

            CancelSessionLocked(s);
        }

        FinishStoppingClicker(s);
    }

    public void SetRecordingPreRoll(int seconds)
    {
        int clamped = Math.Clamp(seconds, RecordingLimits.MinPreRollSeconds, RecordingLimits.MaxPreRollSeconds);
        lock (_gate)
        {
            _recordingPreRollMs = clamped * 1000L;
        }
    }

    public bool RemoveLastRecordedAction()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        WorkSession? s;
        List<RecordedInput>? snapshot;
        double normalizedNowMs = 0;
        double rawElapsedMs;
        int rawCount;
        long epoch;

        lock (_gate)
        {
            s = _session;
            if (s == null || s.Kind != SessionKind.Recording || s.FinalizeClaimed || s.Recorded == null || s.Recorded.Count == 0)
            {
                return false;
            }

            var recorded = s.Recorded;
            if (!TryComputeUndoRemoval(recorded, out int removeA, out int removeB))
            {
                return false;
            }

            // Remove the most recently completed action's raw events (higher index first).
            if (removeB >= 0)
            {
                recorded.RemoveAt(removeB);
            }

            recorded.RemoveAt(removeA);

            long now = _clock.GetTimestamp();
            rawElapsedMs = Math.Max(0, ClockMath.TicksToMs(now - s.RunStartTicks, _clock.Frequency));

            if (recorded.Count == 0)
            {
                // Back to an empty draft: the next captured input becomes the first input again (normalized 0).
                s.HasFirstInput = false;
                s.FirstInputTicks = 0;
                s.LatestNormalizedMs = 0;
                s.ProgressEmitted = false;
                s.LastProgressTicks = 0;
                normalizedNowMs = 0;
            }
            else
            {
                // Re-normalize so the first remaining event sits at 0, and shift the raw baseline so
                // future captured events keep their correct relative timing.
                double t0 = Math.Max(0, recorded[0].TimestampMs);
                if (t0 > 0)
                {
                    for (int i = 0; i < recorded.Count; i++)
                    {
                        var e = recorded[i];
                        recorded[i] = e with { TimestampMs = Math.Max(0, e.TimestampMs - t0) };
                    }

                    s.FirstInputTicks += ClockMath.MsToTicks(t0, _clock.Frequency);
                }

                s.HasFirstInput = true;
                s.LatestNormalizedMs = recorded[^1].TimestampMs;
                s.ProgressEmitted = true;
                s.LastProgressTicks = now;
                normalizedNowMs = Math.Max(s.LatestNormalizedMs, Math.Max(0, ClockMath.TicksToMs(now - s.FirstInputTicks, _clock.Frequency)));
            }

            s.ProgressEpoch++;
            epoch = s.ProgressEpoch;
            rawCount = recorded.Count;
            snapshot = new List<RecordedInput>(recorded);
        }

        // Emit the undo snapshot immediately (bypassing the 10 Hz throttle). Never raises RecordingCompleted.
        RaiseRecordingProgress(s, snapshot, normalizedNowMs, rawElapsedMs, rawCount, epoch);
        return true;
    }

    /// <summary>
    /// Validates the captured event stream for undo and locates the raw events of the most recently
    /// completed action. Returns false when nothing can be removed safely (pending/held captured input,
    /// unmatched events, or duplicate downs).
    /// </summary>
    private static bool TryComputeUndoRemoval(List<RecordedInput> events, out int removeA, out int removeB)
    {
        removeA = -1;
        removeB = -1;
        if (events.Count == 0)
        {
            return false;
        }

        var keyDowns = new Dictionary<int, int>();
        var mouseDowns = new Dictionary<int, int>();
        int lastUpDownIndex = -1;

        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            switch (e.Kind)
            {
                case RecordedInputKind.KeyDown:
                    if (keyDowns.ContainsKey(e.Code))
                    {
                        return false; // duplicate down while already held: inconsistent stream
                    }

                    keyDowns[e.Code] = i;
                    break;

                case RecordedInputKind.KeyUp:
                    if (!keyDowns.Remove(e.Code, out int keyDownIndex))
                    {
                        return false; // up without a matching captured down
                    }

                    if (i == events.Count - 1)
                    {
                        lastUpDownIndex = keyDownIndex;
                    }

                    break;

                case RecordedInputKind.MouseButtonDown:
                    if (mouseDowns.ContainsKey(e.Code))
                    {
                        return false;
                    }

                    mouseDowns[e.Code] = i;
                    break;

                case RecordedInputKind.MouseButtonUp:
                    if (!mouseDowns.Remove(e.Code, out int mouseDownIndex))
                    {
                        return false;
                    }

                    if (i == events.Count - 1)
                    {
                        lastUpDownIndex = mouseDownIndex;
                    }

                    break;

                case RecordedInputKind.MouseWheel:
                    break;

                default:
                    return false;
            }
        }

        if (keyDowns.Count > 0 || mouseDowns.Count > 0)
        {
            // A captured key or button is still held: do not undo underneath it.
            return false;
        }

        var last = events[events.Count - 1];
        if (last.Kind == RecordedInputKind.MouseWheel)
        {
            removeA = events.Count - 1;
            return true;
        }

        if (last.Kind is RecordedInputKind.KeyUp or RecordedInputKind.MouseButtonUp)
        {
            if (lastUpDownIndex < 0 || lastUpDownIndex >= events.Count - 1)
            {
                return false;
            }

            removeA = lastUpDownIndex;
            removeB = events.Count - 1;
            return true;
        }

        return false;
    }

    public bool StartRecording()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        WorkSession session;
        EngineStatus status;
        long seq;

        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || _session != null)
            {
                return false;
            }

            long now = _clock.GetTimestamp();
            long preRollMs = _recordingPreRollMs;
            bool countdown = preRollMs > 0;
            session = new WorkSession
            {
                Kind = countdown ? SessionKind.RecordCountdown : SessionKind.Recording,
                Config = Volatile.Read(ref _config),
                Recorded = new List<RecordedInput>(),
                StartTicks = now,
                RunStartTicks = countdown ? 0 : now,
                PreRollMs = preRollMs,
                CountdownEndTicks = countdown ? now + ClockMath.MsToTicks(preRollMs, _clock.Frequency) : now,
                ProgressWakeCts = new CancellationTokenSource(),
            };
            _session = session;
            status = countdown
                ? new EngineStatus
                {
                    Activity = EngineActivity.CountdownRecording,
                    Detail = null,
                    Message = null,
                    ClickCount = 0,
                    ElapsedMs = 0,
                    TargetDurationMs = preRollMs,
                }
                : new EngineStatus
                {
                    Activity = EngineActivity.Recording,
                    Detail = null,
                    Message = null,
                };
            seq = SetStatusLocked(status);
        }

        RaiseStatus(status, seq);
        StartWorker(session, "AutoClicker.Recording", () => RecordingWorkerMain(session));
        return true;
    }

    public void StopRecording()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        StopRecordingCore(emergency: false);
    }

    public bool ToggleMacro(string macroId)
    {
        if (Volatile.Read(ref _disposed) != 0 || string.IsNullOrEmpty(macroId))
        {
            return false;
        }

        var cfg = Volatile.Read(ref _config);
        MacroDefinition? macro = null;
        foreach (var m in cfg.Macros)
        {
            if (m.Id == macroId)
            {
                macro = m;
                break;
            }
        }

        if (macro == null)
        {
            return false;
        }

        WorkSession? toStop = null;
        lock (_gate)
        {
            var active = _session;
            if (active != null)
            {
                if (active.Kind == SessionKind.Macro && active.MacroId == macroId)
                {
                    CancelSessionLocked(active);
                    toStop = active;
                }
                else
                {
                    return false;
                }
            }
        }

        if (toStop != null)
        {
            FinishStopping(toStop, () => EngineStatus.Idle);
            return false;
        }

        if (macro.Type is MacroType.HoldToRepeat or MacroType.HoldKey)
        {
            return false;
        }

        ValidationResult result;
        try
        {
            result = MacroValidator.Validate(macro);
        }
        catch (Exception ex)
        {
            SetErrorIfIdle("Macro could not be validated: " + ex.Message);
            return false;
        }

        if (!result.IsValid)
        {
            string message = string.IsNullOrWhiteSpace(result.ErrorSummary)
                ? "The macro is invalid and cannot be played."
                : result.ErrorSummary;
            SetErrorIfIdle(message);
            return false;
        }

        string? extraError = DefensivePlaybackCheck(macro);
        if (extraError != null)
        {
            SetErrorIfIdle(extraError);
            return false;
        }

        WorkSession? session = null;
        EngineStatus? status = null;
        long seq = 0;

        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || _session != null)
            {
                return false;
            }

            session = new WorkSession
            {
                Kind = SessionKind.Macro,
                Config = cfg,
                Macro = macro,
                MacroId = macro.Id,
                StartTicks = _clock.GetTimestamp(),
                PauseWakeCts = new CancellationTokenSource(),
            };
            _session = session;
            status = new EngineStatus
            {
                Activity = EngineActivity.RunningMacro,
                Detail = macro.Name,
                Message = null,
                ElapsedMs = 0,
            };
            seq = SetStatusLocked(status);
        }

        RaiseStatus(status, seq);
        StartWorker(session, "AutoClicker.Macro", () => MacroWorkerMain(session));
        return true;
    }

    public bool ToggleMacroPause()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        // Toggles the pause request for a recorded macro that is currently playing.
        // Returns true when the request was accepted (pause -> paused, or resume -> running);
        // false when no recorded macro is playing (Idle/Error, clicker, hold-to-repeat, recording).
        // The worker acknowledges the pause once any press in progress has completed and been released.
        lock (_gate)
        {
            var s = _session;
            if (s == null || s.Kind != SessionKind.Macro || s.Macro == null || s.StopRequested)
            {
                return false;
            }

            return TogglePauseRequestLocked(s);
        }
    }

    public bool TogglePause()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        // Unified global Pause/Resume hotkey target: running clicker or recorded macro playback.
        lock (_gate)
        {
            var s = _session;
            if (s == null || s.StopRequested)
            {
                return false;
            }

            if (s.Kind == SessionKind.Macro && s.Macro != null)
            {
                return TogglePauseRequestLocked(s);
            }

            if (s.Kind == SessionKind.ClickerRun)
            {
                return TogglePauseRequestLocked(s);
            }

            return false;
        }
    }

    /// <summary>Must be called while holding <see cref="_gate"/>.</summary>
    private static bool TogglePauseRequestLocked(WorkSession s)
    {
        if (!s.PauseRequested)
        {
            // Request pause: wake any wait so it freezes its remaining time.
            s.PauseRequested = true;
            s.ResumeSignal.Reset();
            try
            {
                s.PauseWakeCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // ignored
            }

            return true;
        }

        // Request resume (or cancel a not-yet-acknowledged pause request).
        s.PauseRequested = false;
        if (s.PauseWakeCts != null)
        {
            (s.RetiredPauseCts ??= new List<CancellationTokenSource>()).Add(s.PauseWakeCts);
        }

        s.PauseWakeCts = new CancellationTokenSource();
        s.ResumeSignal.Set();
        return true;
    }

    public void StopMacro()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        WorkSession? s;
        lock (_gate)
        {
            s = _session;
            if (s == null || s.Kind is not (SessionKind.Macro or SessionKind.Hold or SessionKind.HoldKey))
            {
                return;
            }

            CancelSessionLocked(s);
        }

        FinishStopping(s, () => EngineStatus.Idle);
    }

    public void StopAll()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        StopAllCore();
    }

    public CursorPoint GetCursorPosition() => _injector.GetCursorPosition();

    public void ClearError()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        EngineStatus? idle = null;
        long seq = 0;
        lock (_gate)
        {
            if (_session == null && _status.Activity == EngineActivity.Error)
            {
                idle = EngineStatus.Idle;
                seq = SetStatusLocked(idle);
            }
        }

        if (idle != null)
        {
            RaiseStatus(idle, seq);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            StopAllCore();
        }
        catch
        {
            // Dispose must not throw.
        }

        // Unhook first so no further hook events are queued, then stop the dispatcher.
        try
        {
            _hook.Dispose();
        }
        catch
        {
            // ignored
        }

        _dispatcherStop = true;
        try
        {
            _inputSignal.Set();
        }
        catch
        {
            // ignored
        }

        if (_dispatcherThread != Thread.CurrentThread)
        {
            try
            {
                _dispatcherThread.Join(2000);
            }
            catch
            {
                // ignored
            }
        }

        try
        {
            _waiter.Dispose();
        }
        catch
        {
            // ignored
        }

        try
        {
            _inputSignal.Dispose();
        }
        catch
        {
            // ignored
        }
    }

    // ------------------------------------------------------------------
    // Test helpers (internal)
    // ------------------------------------------------------------------

    /// <summary>Waits until every hook event raised so far has been processed by the dispatcher.</summary>
    internal bool WaitForInputDrain(int timeoutMs = 2000)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        int stable = 0;
        while (Environment.TickCount64 < deadline)
        {
            long enqueued = Interlocked.Read(ref _inputEnqueued);
            long processed = Interlocked.Read(ref _inputProcessed);
            if (processed >= enqueued && _inputQueue.IsEmpty)
            {
                stable++;
                if (stable >= 3)
                {
                    return true;
                }

                Thread.Sleep(1);
            }
            else
            {
                stable = 0;
                Thread.SpinWait(100);
            }
        }

        return false;
    }

    // ------------------------------------------------------------------
    // Config snapshot
    // ------------------------------------------------------------------

    private static ConfigSnapshot BuildConfigSnapshot(
        ClickerConfig clicker,
        IReadOnlyList<MacroDefinition> macros,
        HotkeySettings hotkeys)
    {
        var clickerCopy = clicker.Clone();
        var macroCopies = new List<MacroDefinition>(macros.Count);
        foreach (var m in macros)
        {
            if (m != null)
            {
                macroCopies.Add(m.Clone());
            }
        }

        var hotkeyCopy = new HotkeySettings
        {
            StartStopClicker = hotkeys.StartStopClicker,
            CapturePoint = hotkeys.CapturePoint,
            Record = hotkeys.Record,
            StopMacro = hotkeys.StopMacro,
            PauseResume = hotkeys.PauseResume,
            EmergencyStop = hotkeys.EmergencyStop,
            ProfileSwitch = hotkeys.ProfileSwitch,
        };

        var controls = new Dictionary<HotkeyBinding, ControlHotkey>();
        var excludedKeys = new HashSet<int>();
        var excludedMouse = new HashSet<int>();

        void AddControl(HotkeyBinding? binding, ControlHotkey action)
        {
            if (binding == null)
            {
                return;
            }

            controls.TryAdd(binding, action);
            AddExcluded(excludedKeys, excludedMouse, binding);
        }

        // Priority order if (invalid) duplicate control bindings are supplied.
        AddControl(hotkeyCopy.EmergencyStop, ControlHotkey.EmergencyStop);
        AddControl(hotkeyCopy.StopMacro, ControlHotkey.StopMacro);
        AddControl(hotkeyCopy.PauseResume, ControlHotkey.PauseResume);
        AddControl(hotkeyCopy.Record, ControlHotkey.Record);
        AddControl(hotkeyCopy.CapturePoint, ControlHotkey.CapturePoint);
        AddControl(hotkeyCopy.StartStopClicker, ControlHotkey.StartStopClicker);
        AddControl(hotkeyCopy.ProfileSwitch, ControlHotkey.ProfileSwitch);

        var triggers = new List<TriggerBinding>();
        foreach (var macro in macroCopies)
        {
            foreach (var triggerBinding in macro.AllTriggers())
            {
                if (triggerBinding == null)
                {
                    continue;
                }

                triggers.Add(new TriggerBinding { Binding = triggerBinding, Macro = macro });
                AddExcluded(excludedKeys, excludedMouse, triggerBinding);
            }
        }

        return new ConfigSnapshot
        {
            Clicker = clickerCopy,
            Macros = macroCopies,
            Hotkeys = hotkeyCopy,
            ControlHotkeys = controls,
            Triggers = triggers,
            ExcludedKeys = excludedKeys,
            ExcludedMouseButtons = excludedMouse,
        };
    }

    private static void AddExcluded(HashSet<int> keys, HashSet<int> mouseButtons, HotkeyBinding binding)
    {
        if (binding.Kind == HotkeyKind.Key)
        {
            keys.Add(binding.Code);
        }
        else
        {
            mouseButtons.Add(binding.Code);
        }
    }

    private static TriggerBinding? FindTrigger(ConfigSnapshot cfg, HotkeyBinding binding)
    {
        foreach (var t in cfg.Triggers)
        {
            if (t.Binding.Equals(binding))
            {
                return t;
            }
        }

        return null;
    }

    // ------------------------------------------------------------------
    // Status publication
    // ------------------------------------------------------------------

    private static EngineStatus ErrorStatus(string message) => new()
    {
        Activity = EngineActivity.Error,
        Message = message,
    };

    /// <summary>Must be called while holding <see cref="_gate"/>.</summary>
    private long SetStatusLocked(EngineStatus status)
    {
        _status = status;
        _lastLiveTicks = _clock.GetTimestamp();
        return ++_statusSeq;
    }

    private void RaiseStatus(EngineStatus status, long seq)
    {
        lock (_eventGate)
        {
            if (seq <= _raisedSeq)
            {
                return;
            }

            _raisedSeq = seq;
            try
            {
                StatusChanged?.Invoke(this, status);
            }
            catch
            {
                // Subscriber failures must never break the engine or its worker threads.
            }
        }
    }

    private void RaiseStatusThen(EngineStatus status, long seq, Action afterStatus)
    {
        lock (_eventGate)
        {
            if (seq > _raisedSeq)
            {
                _raisedSeq = seq;
                try
                {
                    StatusChanged?.Invoke(this, status);
                }
                catch
                {
                    // ignored
                }
            }

            try
            {
                afterStatus();
            }
            catch
            {
                // ignored
            }
        }
    }

    private void RaisePointCaptured(CursorPoint position)
    {
        lock (_eventGate)
        {
            try
            {
                PointCaptured?.Invoke(this, new PointCapturedEventArgs(position));
            }
            catch
            {
                // ignored
            }
        }
    }

    private bool SetErrorIfIdle(string message)
    {
        EngineStatus? status = null;
        long seq = 0;
        lock (_gate)
        {
            if (_session != null)
            {
                return false;
            }

            status = ErrorStatus(message);
            seq = SetStatusLocked(status);
        }

        RaiseStatus(status, seq);
        return false;
    }

    private void TryPublishLive(WorkSession s, Func<EngineStatus> buildStatus)
    {
        EngineStatus? status = null;
        long seq = 0;
        lock (_gate)
        {
            if (_session != s || s.StopRequested)
            {
                return;
            }

            long now = _clock.GetTimestamp();
            if (now - _lastLiveTicks < _throttleTicks)
            {
                return;
            }

            status = buildStatus();
            seq = SetStatusLocked(status);
        }

        RaiseStatus(status, seq);
    }

    // ------------------------------------------------------------------
    // Session lifecycle helpers
    // ------------------------------------------------------------------

    private static void CancelSessionLocked(WorkSession s)
    {
        s.StopRequested = true;
        try
        {
            s.Cts.Cancel();
        }
        catch
        {
            // ignored
        }
    }

    private void StartWorker(WorkSession s, string name, Action body)
    {
        lock (_gate)
        {
            if (_session != s || s.StopRequested)
            {
                return;
            }
        }

        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                // Last-resort guard: worker bodies handle their own failures.
                TryReleaseHeldInputs(s);
                CompleteSession(s, ErrorStatus("Automation stopped unexpectedly: " + ex.Message));
            }
        })
        {
            IsBackground = true,
            Name = name,
        };

        s.Worker = thread;
        try
        {
            thread.Start();
        }
        catch (Exception ex)
        {
            CompleteSession(s, ErrorStatus("Could not start the automation worker: " + ex.Message));
        }
    }

    private bool JoinWorker(WorkSession s, int timeoutMs = WorkerJoinTimeoutMs)
    {
        var t = s.Worker;
        if (t == null || t == Thread.CurrentThread)
        {
            return true;
        }

        return t.Join(timeoutMs);
    }

    /// <summary>Clears the active session (if it is still this one) and publishes the final status.</summary>
    private void CompleteSession(WorkSession s, EngineStatus finalStatus)
    {
        EngineStatus? toPublish = null;
        long seq = 0;
        lock (_gate)
        {
            if (_session == s)
            {
                _session = null;
                toPublish = finalStatus;
                seq = SetStatusLocked(finalStatus);
            }
        }

        if (toPublish != null)
        {
            RaiseStatus(toPublish, seq);
        }
    }

    private void CompleteIfStillActive(WorkSession s, EngineStatus finalStatus)
    {
        CompleteSession(s, finalStatus);
    }

    /// <summary>Cancels the session (already cancelled by caller), waits briefly, and falls back to a forced abort.</summary>
    private void FinishStopping(WorkSession s, Func<EngineStatus> finalStatusFactory)
    {
        bool joined = JoinWorker(s);
        if (!joined)
        {
            ForceAbortSession(s, "The active automation did not stop in time and was force-stopped.");
            return;
        }

        CompleteIfStillActive(s, finalStatusFactory());
    }

    private void ForceAbortSession(WorkSession s, string message)
    {
        TryReleaseHeldInputs(s);
        EngineStatus? status = null;
        long seq = 0;
        lock (_gate)
        {
            if (_session == s)
            {
                _session = null;
                status = ErrorStatus(message);
                seq = SetStatusLocked(status);
            }
        }

        if (status != null)
        {
            RaiseStatus(status, seq);
        }
    }

    private void ReleaseHeldInputs(WorkSession s)
    {
        List<KeyValuePair<int, int>> keys;
        List<MouseButtonKind> mouseButtons;
        lock (_gate)
        {
            keys = s.HeldKeys.ToList();
            mouseButtons = s.HeldMouseButtons.ToList();
        }

        Exception? first = null;
        foreach (var key in keys)
        {
            try
            {
                _injector.KeyUp(key.Key, key.Value);
                lock (_gate)
                {
                    if (s.HeldKeys.TryGetValue(key.Key, out var currentScan) && currentScan == key.Value)
                    {
                        s.HeldKeys.Remove(key.Key);
                    }
                }
            }
            catch (Exception ex)
            {
                first ??= ex;
            }
        }

        foreach (var button in mouseButtons)
        {
            try
            {
                _injector.MouseButtonUp(button);
                lock (_gate)
                {
                    s.HeldMouseButtons.Remove(button);
                }
            }
            catch (Exception ex)
            {
                first ??= ex;
            }
        }

        if (first != null)
        {
            throw first;
        }
    }

    private Exception? TryReleaseHeldInputs(WorkSession s)
    {
        try
        {
            ReleaseHeldInputs(s);
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private static string DescribeError(Exception ex)
    {
        if (ex is Win32Exception or InvalidOperationException)
        {
            return "Input injection failed: " + ex.Message;
        }

        return "Automation stopped unexpectedly: " + ex.Message;
    }

    private void StopAllCore()
    {
        WorkSession? s;
        bool recordingPath = false;
        EngineStatus? idle = null;
        long idleSeq = 0;

        lock (_gate)
        {
            s = _session;
            if (s == null)
            {
                // Clear a sticky error on Stop All; otherwise there is nothing to do.
                if (_status.Activity == EngineActivity.Error)
                {
                    idle = EngineStatus.Idle;
                    idleSeq = SetStatusLocked(idle);
                }
            }
            else if (s.Kind is SessionKind.Recording or SessionKind.RecordingFinalizing)
            {
                recordingPath = true;
            }
            else
            {
                CancelSessionLocked(s);
            }
        }

        if (idle != null)
        {
            RaiseStatus(idle, idleSeq);
            return;
        }

        if (s == null)
        {
            return;
        }

        if (recordingPath)
        {
            StopRecordingCore(emergency: true);
            return;
        }

        FinishStopping(s, () => s.Kind switch
        {
            SessionKind.ClickerRun => BuildClickerFinalStatus(s),
            _ => EngineStatus.Idle,
        });
    }

    // ------------------------------------------------------------------
    // Clicker
    // ------------------------------------------------------------------

    private WorkSession CreateClickerSession(ConfigSnapshot cfg, ClickerConfig clicker)
    {
        var session = new WorkSession
        {
            Config = cfg,
            Clicker = clicker,
            ClickCount = 0,
            ClicksPerTick = clicker.TargetKind == ClickerTargetKind.Key
                ? 1
                : clicker.ClickType switch
                {
                    ClickType.Single => 1,
                    ClickType.Double => 2,
                    ClickType.Triple => 3,
                    _ => 1,
                },
            StartTicks = _clock.GetTimestamp(),
            PauseWakeCts = new CancellationTokenSource(),
        };

        if (clicker.RepeatMode == RepeatMode.FixedCount)
        {
            session.TargetClicks = clicker.RepeatCount;
        }
        else if (clicker.RepeatMode == RepeatMode.FixedDuration)
        {
            session.TargetDurationMs = Math.Max(0, clicker.RepeatDurationSeconds) * 1000.0;
        }

        if (clicker.StartDelaySeconds > 0)
        {
            session.Kind = SessionKind.ClickerCountdown;
        }
        else
        {
            session.Kind = SessionKind.ClickerRun;
            session.RunStartTicks = session.StartTicks;
        }

        return session;
    }

    private static EngineStatus BuildClickerStartStatus(WorkSession s)
    {
        bool countdown = s.Kind == SessionKind.ClickerCountdown;
        return new EngineStatus
        {
            Activity = countdown ? EngineActivity.CountdownClicker : EngineActivity.RunningClicker,
            Detail = countdown ? "Clicker countdown" : null,
            Message = null,
            ClickCount = 0,
            ElapsedMs = 0,
            TargetClicks = s.TargetClicks,
            TargetDurationMs = s.TargetDurationMs,
        };
    }

    private void ClickerWorkerMain(WorkSession s)
    {
        Exception? failure = null;
        try
        {
            var ct = s.Cts.Token;
            var cfg = s.Clicker!;

            if (s.Kind == SessionKind.ClickerCountdown)
            {
                double delayMs = Math.Max(0, cfg.StartDelaySeconds) * 1000.0;
                long countdownDeadline = s.StartTicks + ClockMath.MsToTicks(delayMs, _clock.Frequency);
                bool elapsed = _waiter.WaitUntil(countdownDeadline, ct);
                if (elapsed && !ct.IsCancellationRequested && TransitionClickerToRunning(s))
                {
                    RunClickerLoop(s, ct);
                }
            }
            else
            {
                RunClickerLoop(s, ct);
            }
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            lock (_gate)
            {
                try
                {
                    s.PauseWakeCts?.Dispose();
                }
                catch
                {
                    // ignored
                }

                s.PauseWakeCts = null;
                if (s.RetiredPauseCts != null)
                {
                    foreach (var cts in s.RetiredPauseCts)
                    {
                        try
                        {
                            cts.Dispose();
                        }
                        catch
                        {
                            // ignored
                        }
                    }

                    s.RetiredPauseCts.Clear();
                }
            }

            Exception? releaseError = TryReleaseHeldInputs(s);
            EngineStatus final;
            if (failure != null)
            {
                final = ErrorStatus(DescribeError(failure));
            }
            else if (releaseError != null)
            {
                final = ErrorStatus(DescribeError(releaseError));
            }
            else
            {
                final = s.Kind == SessionKind.ClickerRun ? BuildClickerFinalStatusLocked(s) : EngineStatus.Idle;
            }

            CompleteSession(s, final);
        }
    }

    private bool TransitionClickerToRunning(WorkSession s)
    {
        EngineStatus? status = null;
        long seq = 0;
        lock (_gate)
        {
            if (_session != s || s.StopRequested || s.Kind != SessionKind.ClickerCountdown)
            {
                return false;
            }

            s.Kind = SessionKind.ClickerRun;
            s.RunStartTicks = _clock.GetTimestamp();
            status = new EngineStatus
            {
                Activity = EngineActivity.RunningClicker,
                Detail = null,
                Message = null,
                ClickCount = 0,
                ElapsedMs = 0,
                TargetClicks = s.TargetClicks,
                TargetDurationMs = s.TargetDurationMs,
            };
            seq = SetStatusLocked(status);
        }

        RaiseStatus(status, seq);
        return true;
    }

    private EngineStatus BuildClickerFinalStatus(WorkSession s)
    {
        if (s.Kind != SessionKind.ClickerRun)
        {
            return EngineStatus.Idle;
        }

        long clickCount;
        double elapsed;
        lock (_gate)
        {
            clickCount = s.ClickCount;
            elapsed = GetClickerElapsedMsLocked(s, _clock.GetTimestamp());
        }

        return new EngineStatus
        {
            Activity = EngineActivity.Idle,
            Detail = null,
            Message = null,
            ClickCount = clickCount,
            ElapsedMs = elapsed,
        };
    }

    private EngineStatus BuildClickerFinalStatusLocked(WorkSession s)
    {
        return new EngineStatus
        {
            Activity = EngineActivity.Idle,
            Detail = null,
            Message = null,
            ClickCount = s.ClickCount,
            ElapsedMs = GetClickerElapsedMsLocked(s, _clock.GetTimestamp()),
        };
    }

    private double GetClickerElapsedMsLocked(WorkSession s, long nowTicks)
    {
        long effectiveNow = s.IsPaused ? s.PauseStartedTicks : nowTicks;
        long activeTicks = Math.Max(0, effectiveNow - s.RunStartTicks - s.PausedTicksTotal);
        return Math.Max(0, ClockMath.TicksToMs(activeTicks, _clock.Frequency));
    }

    private EngineStatus BuildClickerStatusLocked(WorkSession s, bool paused, long nowTicks)
    {
        long effectiveNow = paused ? s.PauseStartedTicks : nowTicks;
        long activeTicks = Math.Max(0, effectiveNow - s.RunStartTicks - s.PausedTicksTotal);
        return new EngineStatus
        {
            Activity = EngineActivity.RunningClicker,
            Detail = null,
            Message = null,
            ClickCount = s.ClickCount,
            ElapsedMs = Math.Max(0, ClockMath.TicksToMs(activeTicks, _clock.Frequency)),
            TargetClicks = s.TargetClicks,
            TargetDurationMs = s.TargetDurationMs,
            IsPaused = paused,
        };
    }

    private void PublishClickerLive(WorkSession s)
    {
        TryPublishLive(s, () =>
        {
            lock (_gate)
            {
                return BuildClickerStatusLocked(s, s.IsPaused, _clock.GetTimestamp());
            }
        });
    }

    private bool ClickerPauseCheckpoint(WorkSession s, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return false;
        }

        bool pauseRequested;
        lock (_gate)
        {
            if (_session != s || s.StopRequested)
            {
                return false;
            }

            pauseRequested = s.PauseRequested;
        }

        return !pauseRequested || EnterPausedState(s, ct);
    }

    /// <summary>
    /// Worker thread: waits until a clicker schedule deadline, honoring pause/resume by shifting the
    /// deadline by accumulated paused ticks. Returns false when stopped/cancelled.
    /// </summary>
    private bool WaitClickerDeadline(WorkSession s, long baseDeadlineTicks, CancellationToken ct)
    {
        while (true)
        {
            if (!ClickerPauseCheckpoint(s, ct))
            {
                return false;
            }

            long shiftTicks;
            CancellationToken pauseToken;
            lock (_gate)
            {
                if (_session != s || s.StopRequested)
                {
                    return false;
                }

                shiftTicks = s.PausedTicksTotal;
                pauseToken = s.PauseWakeCts?.Token ?? CancellationToken.None;
            }

            long deadline = baseDeadlineTicks + shiftTicks;
            if (_clock.GetTimestamp() >= deadline)
            {
                return true;
            }

            bool reached;
            if (pauseToken.CanBeCanceled)
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, pauseToken);
                reached = _waiter.WaitUntil(deadline, linked.Token);
            }
            else
            {
                reached = _waiter.WaitUntil(deadline, ct);
            }

            if (ct.IsCancellationRequested)
            {
                return false;
            }

            if (!reached)
            {
                // Woken by a pause request or a superseded token: re-check flags.
                continue;
            }

            // Deadline reached; loop once more so a pause requested at the deadline is honored before a click.
        }
    }

    private void RunClickerLoop(WorkSession s, CancellationToken ct)
    {
        var cfg = s.Clicker!;
        double freq = _clock.Frequency;
        long start = s.RunStartTicks;
        long intervalTicks = Math.Max(1, ClockMath.MsToTicks(cfg.IntervalMs, freq));
        double gapMs = double.IsFinite(cfg.MultiClickGapMs) && cfg.MultiClickGapMs > 0 ? cfg.MultiClickGapMs : 0;
        double holdMs = double.IsFinite(cfg.HoldMs) && cfg.HoldMs > 0 ? cfg.HoldMs : 0;
        long gapTicks = ClockMath.MsToTicks(gapMs, freq);
        long? durationTicks = cfg.RepeatMode == RepeatMode.FixedDuration
            ? ClockMath.MsToTicks(Math.Max(0, cfg.RepeatDurationSeconds) * 1000.0, freq)
            : null;
        long? maxClicks = cfg.RepeatMode == RepeatMode.FixedCount ? cfg.RepeatCount : null;
        bool keyTarget = cfg.TargetKind == ClickerTargetKind.Key;
        int clicksPerTick = keyTarget ? 1 : s.ClicksPerTick;
        var button = cfg.MouseButton;

        // One physical click / key press: down -> optional precise hold wait -> up, always releasing input.
        // Returns false when playback was stopped/cancelled (the pair is still released and counted).
        bool ClickOnce()
        {
            if (ct.IsCancellationRequested)
            {
                return false;
            }

            if (keyTarget)
            {
                int vk = cfg.KeyCode;
                int scan = cfg.KeyScanCode;
                // Anchor the hold deadline before injection so slow injection cannot extend the scheduled hold.
                long holdDeadline = _clock.GetTimestamp() + ClockMath.MsToTicks(holdMs, freq);
                _injector.KeyDown(vk, scan);
                lock (_gate)
                {
                    s.HeldKeys[vk] = scan;
                }

                bool holdCompleted = true;
                try
                {
                    if (holdMs > 0)
                    {
                        holdCompleted = _waiter.WaitUntil(holdDeadline, ct);
                    }
                }
                finally
                {
                    // Always release the key on completion, cancellation, or error.
                    _injector.KeyUp(vk, scan);
                    lock (_gate)
                    {
                        s.HeldKeys.Remove(vk);
                        s.ClickCount++;
                    }
                }

                PublishClickerLive(s);
                return holdCompleted && !ct.IsCancellationRequested;
            }

            CursorPoint position = cfg.PositionMode == PositionMode.FixedPoint
                ? new CursorPoint(cfg.FixedX, cfg.FixedY)
                : _injector.GetCursorPosition();

            // Anchor the hold deadline before injection so slow injection cannot extend the scheduled hold.
            long mouseHoldDeadline = _clock.GetTimestamp() + ClockMath.MsToTicks(holdMs, freq);
            _injector.MouseMoveAbsolute(position.X, position.Y);
            _injector.MouseButtonDown(button);
            lock (_gate)
            {
                s.HeldMouseButtons.Add(button);
            }

            bool mouseHoldCompleted = true;
            try
            {
                if (holdMs > 0)
                {
                    mouseHoldCompleted = _waiter.WaitUntil(mouseHoldDeadline, ct);
                }
            }
            finally
            {
                // Always release the button on completion, cancellation, or error.
                // If the release itself throws, the held set stays populated so final cleanup retries.
                _injector.MouseButtonUp(button);
                lock (_gate)
                {
                    s.HeldMouseButtons.Remove(button);
                    s.ClickCount++;
                }
            }

            PublishClickerLive(s);

            return mouseHoldCompleted && !ct.IsCancellationRequested;
        }

        long k = 0;
        while (!ct.IsCancellationRequested)
        {
            if (durationTicks.HasValue && (double)k * intervalTicks >= durationTicks.Value)
            {
                // No more ticks fit. Run out the configured duration so FixedDuration really lasts it.
                WaitClickerDeadline(s, start + durationTicks.Value, ct);
                break;
            }

            if (maxClicks.HasValue && s.ClickCount >= maxClicks.Value)
            {
                break;
            }

            long tickDeadline = start + k * intervalTicks;
            if (!WaitClickerDeadline(s, tickDeadline, ct) || ct.IsCancellationRequested)
            {
                break;
            }

            if (!ClickerPauseCheckpoint(s, ct))
            {
                break;
            }

            int clicksThisTick = clicksPerTick;
            if (maxClicks.HasValue)
            {
                clicksThisTick = (int)Math.Min(clicksThisTick, Math.Max(0, maxClicks.Value - s.ClickCount));
            }

            bool stop = false;
            for (int j = 0; j < clicksThisTick; j++)
            {
                if (ct.IsCancellationRequested)
                {
                    stop = true;
                    break;
                }

                if (j > 0)
                {
                    // Gap after the previous pair's release and before this pair's press.
                    if (gapTicks > 0 && !_waiter.WaitFor(gapMs, ct))
                    {
                        stop = true;
                        break;
                    }

                    if (ct.IsCancellationRequested)
                    {
                        stop = true;
                        break;
                    }
                }

                if (!ClickOnce())
                {
                    stop = true;
                    break;
                }
            }

            if (stop)
            {
                break;
            }

            // Advance to the next tick; skip missed ticks rather than bursting. Paused time is excluded.
            long now = _clock.GetTimestamp();
            long pausedTicks;
            lock (_gate)
            {
                pausedTicks = s.PausedTicksTotal;
            }

            long activeNow = now - pausedTicks;
            long nextK = k + 1;
            long nextDeadline = start + nextK * intervalTicks;
            if (activeNow > nextDeadline)
            {
                long computed = (activeNow - start) / intervalTicks + 1;
                if (computed > nextK)
                {
                    nextK = computed;
                }
            }

            k = nextK;
        }
    }

    // ------------------------------------------------------------------
    // Macro playback
    // ------------------------------------------------------------------

    private static string? DefensivePlaybackCheck(MacroDefinition macro)
    {
        if (macro.Actions == null || macro.Actions.Count == 0)
        {
            return "The macro has no actions to play.";
        }

        if (macro.PlaybackMode == MacroPlaybackMode.RepeatCount && macro.RepeatCount < 1)
        {
            return "Repeat count must be at least 1.";
        }

        if (!double.IsFinite(macro.PlaybackSpeed) || macro.PlaybackSpeed < 0.5 || macro.PlaybackSpeed > 2.0)
        {
            return "Playback speed must be between 0.5x and 2x.";
        }

        if (macro.PlaybackMode == MacroPlaybackMode.LoopUntilStopped && macro.IterationDurationMs <= 0)
        {
            return "A looping macro must have a total duration greater than 0 ms.";
        }

        return null;
    }

    private void MacroWorkerMain(WorkSession s)
    {
        Exception? failure = null;
        try
        {
            RunMacroLoop(s, s.Cts.Token);
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            lock (_gate)
            {
                try
                {
                    s.PauseWakeCts?.Dispose();
                }
                catch
                {
                    // ignored
                }

                s.PauseWakeCts = null;
                try
                {
                    s.HeldRunReleaseWakeCts?.Dispose();
                }
                catch
                {
                    // ignored
                }

                s.HeldRunReleaseWakeCts = null;
                if (s.RetiredPauseCts != null)
                {
                    foreach (var cts in s.RetiredPauseCts)
                    {
                        try
                        {
                            cts.Dispose();
                        }
                        catch
                        {
                            // ignored
                        }
                    }

                    s.RetiredPauseCts.Clear();
                }
            }

            Exception? releaseError = TryReleaseHeldInputs(s);
            EngineStatus final;
            if (failure != null)
            {
                final = ErrorStatus(DescribeError(failure));
            }
            else if (releaseError != null)
            {
                final = ErrorStatus(DescribeError(releaseError));
            }
            else
            {
                final = EngineStatus.Idle;
            }

            CompleteSession(s, final);
        }
    }

    private EngineStatus BuildMacroStatusLocked(WorkSession s, bool paused, long nowTicks)
    {
        long effectiveNow = paused ? s.PauseStartedTicks : nowTicks;
        long activeTicks = effectiveNow - s.StartTicks - s.PausedTicksTotal;
        return new EngineStatus
        {
            Activity = EngineActivity.RunningMacro,
            Detail = s.Macro?.Name,
            Message = null,
            ElapsedMs = Math.Max(0, ClockMath.TicksToMs(activeTicks, _clock.Frequency)),
            IsPaused = paused,
        };
    }

    private EngineStatus BuildLiveStatusLocked(WorkSession s, bool paused, long nowTicks) =>
        s.Kind == SessionKind.ClickerRun
            ? BuildClickerStatusLocked(s, paused, nowTicks)
            : BuildMacroStatusLocked(s, paused, nowTicks);

    /// <summary>
    /// Worker checkpoint: if a pause has been requested, enters the paused state (after any press in
    /// progress has finished and been released) and blocks until resumed or stopped.
    /// Returns false when playback was stopped/cancelled.
    /// </summary>
    private bool PauseCheckpoint(WorkSession s, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return false;
        }

        bool pauseRequested;
        lock (_gate)
        {
            if (_session != s || s.StopRequested)
            {
                return false;
            }

            if (s.HoldToRun && s.FinishIterationRequested && s.PauseRequested)
            {
                // Release arrived while a pause was requested/active for a held run: end promptly and safely.
                return false;
            }

            pauseRequested = s.PauseRequested;
        }

        return !pauseRequested || EnterPausedState(s, ct);
    }

    /// <summary>
    /// Worker thread: acknowledges the pause (no input is held at this point), publishes
    /// <see cref="EngineStatus.IsPaused"/> immediately, and blocks until resumed or stopped.
    /// </summary>
    private bool EnterPausedState(WorkSession s, CancellationToken ct)
    {
        EngineStatus pauseStatus;
        long pauseSeq;
        lock (_gate)
        {
            if (_session != s || s.StopRequested || ct.IsCancellationRequested)
            {
                return false;
            }

            if (s.HoldToRun && s.FinishIterationRequested)
            {
                // A held run whose trigger was released while paused (or pause pending) ends promptly.
                return false;
            }

            if (!s.PauseRequested)
            {
                return true;
            }

            s.ResumeSignal.Reset();
            long pauseStart = _clock.GetTimestamp();
            s.IsPaused = true;
            s.PauseStartedTicks = pauseStart;
            pauseStatus = BuildLiveStatusLocked(s, paused: true, nowTicks: pauseStart);
            pauseSeq = SetStatusLocked(pauseStatus);
        }

        RaiseStatus(pauseStatus, pauseSeq);

        while (true)
        {
            if (ct.IsCancellationRequested)
            {
                return false;
            }

            bool stopOrGone;
            bool stillPaused;
            bool heldRunReleased;
            CancellationToken releaseToken;
            lock (_gate)
            {
                stopOrGone = _session != s || s.StopRequested;
                stillPaused = s.PauseRequested;
                heldRunReleased = s.HoldToRun && s.FinishIterationRequested;
                releaseToken = s.HeldRunReleaseWakeCts?.Token ?? CancellationToken.None;
            }

            if (stopOrGone || heldRunReleased)
            {
                return false;
            }

            if (!stillPaused)
            {
                break;
            }

            int signaled;
            try
            {
                signaled = releaseToken.CanBeCanceled
                    ? WaitHandle.WaitAny(new[] { s.ResumeSignal.WaitHandle, ct.WaitHandle, releaseToken.WaitHandle })
                    : WaitHandle.WaitAny(new[] { s.ResumeSignal.WaitHandle, ct.WaitHandle });
            }
            catch (ObjectDisposedException)
            {
                return false;
            }

            if (signaled == 1)
            {
                return false;
            }
        }

        // Resumed: account the paused duration so remaining waits and active elapsed stay frozen correctly.
        long resumeNow = _clock.GetTimestamp();
        EngineStatus resumedStatus;
        long resumedSeq;
        lock (_gate)
        {
            if (_session != s || s.StopRequested || (s.HoldToRun && s.FinishIterationRequested))
            {
                return false;
            }

            long pausedDuration = Math.Max(0, resumeNow - s.PauseStartedTicks);
            s.PausedTicksTotal += pausedDuration;
            s.PauseStartedTicks = 0;
            s.IsPaused = false;
            resumedStatus = BuildLiveStatusLocked(s, paused: false, nowTicks: resumeNow);
            resumedSeq = SetStatusLocked(resumedStatus);
        }

        RaiseStatus(resumedStatus, resumedSeq);
        return true;
    }

    /// <summary>
    /// Worker thread: waits until a macro schedule deadline (expressed in unscaled playback time).
    /// Pause requests interrupt the wait; after resume, the deadline shifts by the paused duration
    /// so the remaining wait is preserved. Returns false when stopped/cancelled.
    /// </summary>
    private bool WaitMacroTimeline(WorkSession s, long baseDeadlineTicks, CancellationToken ct, bool stopOnHeldRelease = false)
    {
        while (true)
        {
            if (stopOnHeldRelease && IsHeldRunFinishRequested(s))
            {
                return false;
            }

            if (!PauseCheckpoint(s, ct))
            {
                return false;
            }

            long shiftTicks;
            CancellationToken pauseToken;
            CancellationToken releaseToken = CancellationToken.None;
            lock (_gate)
            {
                if (_session != s || s.StopRequested)
                {
                    return false;
                }

                if (stopOnHeldRelease && s.HoldToRun && s.FinishIterationRequested)
                {
                    return false;
                }

                shiftTicks = s.PausedTicksTotal;
                pauseToken = s.PauseWakeCts?.Token ?? CancellationToken.None;
                if (stopOnHeldRelease)
                {
                    releaseToken = s.HeldRunReleaseWakeCts?.Token ?? CancellationToken.None;
                }
            }

            long deadline = baseDeadlineTicks + shiftTicks;
            if (_clock.GetTimestamp() >= deadline)
            {
                return true;
            }

            bool reached;
            if (pauseToken.CanBeCanceled || releaseToken.CanBeCanceled)
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, pauseToken, releaseToken);
                reached = _waiter.WaitUntil(deadline, linked.Token);
            }
            else
            {
                reached = _waiter.WaitUntil(deadline, ct);
            }

            if (ct.IsCancellationRequested)
            {
                return false;
            }

            if (!reached)
            {
                // Woken by a pause request, a held-run release, or a superseded token: re-check flags.
                continue;
            }

            // Deadline reached; loop once more so a pause/release requested at the deadline is honored
            // before any input is emitted.
        }
    }

    private void RunMacroLoop(WorkSession s, CancellationToken ct)
    {
        var macro = s.Macro!;
        var actions = macro.Actions;
        double freq = _clock.Frequency;
        long start = s.StartTicks;

        // Playback speed scales every recorded-macro timing: delay, hold, wait and loop gap.
        double speed = double.IsFinite(macro.PlaybackSpeed) && macro.PlaybackSpeed > 0 ? macro.PlaybackSpeed : 1.0;
        double invSpeed = 1.0 / speed;

        // A held run (HoldToRun) ignores PlaybackMode and repeats iterations until its trigger is released.
        bool holdToRun = s.HoldToRun;
        int totalIterations = holdToRun
            ? int.MaxValue
            : macro.PlaybackMode switch
            {
                MacroPlaybackMode.Once => 1,
                MacroPlaybackMode.RepeatCount => Math.Max(1, macro.RepeatCount),
                MacroPlaybackMode.LoopUntilStopped => int.MaxValue,
                _ => 1,
            };

        double iterationMs = 0;
        foreach (var action in actions)
        {
            iterationMs += Math.Max(0, action.ExecutionDurationMs) * invSpeed;
        }

        double gapMs = Math.Max(0, macro.LoopGapMs) * invSpeed;
        double cycleMs = iterationMs + gapMs;

        for (int iteration = 0; iteration < totalIterations; iteration++)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (holdToRun && iteration > 0 && IsHeldRunFinishRequested(s))
            {
                // Release happened between iterations: stop without starting another one.
                return;
            }

            double iterStartMs = iteration * cycleMs;
            double offsetMs = 0;

            foreach (var action in actions)
            {
                double delayMs = Math.Max(0, action.DelayBeforeMs) * invSpeed;
                double actionBaseMs = iterStartMs + offsetMs;
                if (delayMs > 0)
                {
                    long waitBase = start + ClockMath.MsToTicks(actionBaseMs + delayMs, freq);
                    if (!WaitMacroTimeline(s, waitBase, ct))
                    {
                        return;
                    }
                }

                if (!PauseCheckpoint(s, ct))
                {
                    return;
                }

                switch (action.Type)
                {
                    case MacroActionType.KeyPress:
                    {
                        int vk = action.Code;
                        int scan = action.ScanCode;
                        double holdMs = Math.Max(0, action.HoldMs) * invSpeed;
                        _injector.KeyDown(vk, scan);
                        lock (_gate)
                        {
                            s.HeldKeys[vk] = scan;
                        }

                        long holdBase = start + ClockMath.MsToTicks(actionBaseMs + delayMs + holdMs, freq);
                        long shift;
                        lock (_gate)
                        {
                            if (_session != s || s.StopRequested)
                            {
                                return;
                            }

                            shift = s.PausedTicksTotal;
                        }

                        // A press already in progress always finishes its hold and is released before pausing.
                        bool held = _waiter.WaitUntil(holdBase + shift, ct);
                        if (!held || ct.IsCancellationRequested)
                        {
                            return;
                        }

                        _injector.KeyUp(vk, scan);
                        lock (_gate)
                        {
                            s.HeldKeys.Remove(vk);
                        }

                        break;
                    }

                    case MacroActionType.KeyDown:
                    {
                        int vk = action.Code;
                        int scan = action.ScanCode;
                        _injector.KeyDown(vk, scan);
                        lock (_gate)
                        {
                            s.HeldKeys[vk] = scan;
                        }

                        break;
                    }

                    case MacroActionType.KeyUp:
                    {
                        int vk = action.Code;
                        int scan = action.ScanCode;
                        _injector.KeyUp(vk, scan);
                        lock (_gate)
                        {
                            s.HeldKeys.Remove(vk);
                        }

                        break;
                    }

                    case MacroActionType.MouseButtonPress:
                    {
                        if (!Enum.IsDefined(typeof(MouseButtonKind), action.Code))
                        {
                            throw new InvalidOperationException($"Macro action has an invalid mouse button ({action.Code}).");
                        }

                        var button = (MouseButtonKind)action.Code;
                        double holdMs = Math.Max(0, action.HoldMs) * invSpeed;
                        if (action.HasFixedPoint)
                        {
                            _injector.MouseMoveAbsolute(action.FixedX, action.FixedY);
                        }

                        _injector.MouseButtonDown(button);
                        lock (_gate)
                        {
                            s.HeldMouseButtons.Add(button);
                        }

                        long holdBase = start + ClockMath.MsToTicks(actionBaseMs + delayMs + holdMs, freq);
                        long shift;
                        lock (_gate)
                        {
                            if (_session != s || s.StopRequested)
                            {
                                return;
                            }

                            shift = s.PausedTicksTotal;
                        }

                        bool held = _waiter.WaitUntil(holdBase + shift, ct);
                        if (!held || ct.IsCancellationRequested)
                        {
                            return;
                        }

                        _injector.MouseButtonUp(button);
                        lock (_gate)
                        {
                            s.HeldMouseButtons.Remove(button);
                        }

                        break;
                    }

                    case MacroActionType.MouseButtonDown:
                    {
                        if (!Enum.IsDefined(typeof(MouseButtonKind), action.Code))
                        {
                            throw new InvalidOperationException($"Macro action has an invalid mouse button ({action.Code}).");
                        }

                        var button = (MouseButtonKind)action.Code;
                        _injector.MouseButtonDown(button);
                        lock (_gate)
                        {
                            s.HeldMouseButtons.Add(button);
                        }

                        break;
                    }

                    case MacroActionType.MouseButtonUp:
                    {
                        if (!Enum.IsDefined(typeof(MouseButtonKind), action.Code))
                        {
                            throw new InvalidOperationException($"Macro action has an invalid mouse button ({action.Code}).");
                        }

                        var button = (MouseButtonKind)action.Code;
                        _injector.MouseButtonUp(button);
                        lock (_gate)
                        {
                            s.HeldMouseButtons.Remove(button);
                        }

                        break;
                    }

                    case MacroActionType.MouseWheel:
                        _injector.MouseWheel(action.WheelDelta);
                        break;

                    case MacroActionType.Wait:
                        // The wait is the scaled DelayBeforeMs consumed above.
                        break;

                    default:
                        throw new InvalidOperationException($"Unsupported macro action type ({action.Type}).");
                }

                // Any press is now released. Honor a pause request before the next action/iteration.
                if (!PauseCheckpoint(s, ct))
                {
                    return;
                }

                offsetMs += Math.Max(0, action.ExecutionDurationMs) * invSpeed;
                PublishMacroLive(s);
            }

            if (holdToRun && IsHeldRunFinishRequested(s))
            {
                // The trigger was released: the current iteration has fully completed (all presses released).
                return;
            }

            bool hasNext = iteration + 1 < totalIterations;
            if (hasNext && gapMs > 0)
            {
                long gapBase = start + ClockMath.MsToTicks(iterStartMs + iterationMs + gapMs, freq);
                if (!WaitMacroTimeline(s, gapBase, ct, stopOnHeldRelease: holdToRun))
                {
                    return;
                }
            }
        }
    }

    private void PublishMacroLive(WorkSession s)
    {
        TryPublishLive(s, () =>
        {
            long now = _clock.GetTimestamp();
            bool paused = s.IsPaused;
            long effectiveNow = paused ? s.PauseStartedTicks : now;
            return new EngineStatus
            {
                Activity = EngineActivity.RunningMacro,
                Detail = s.Macro?.Name,
                Message = null,
                ElapsedMs = Math.Max(0, ClockMath.TicksToMs(effectiveNow - s.StartTicks - s.PausedTicksTotal, _clock.Frequency)),
                IsPaused = paused,
            };
        });
    }

    // ------------------------------------------------------------------
    // Hold-to-repeat
    // ------------------------------------------------------------------

    private static string? ValidateHoldMacro(MacroDefinition macro)
    {
        if (macro.Type != MacroType.HoldToRepeat)
        {
            return "This macro is not a hold-to-repeat macro.";
        }

        var h = macro.HoldToRepeat;
        if (h == null)
        {
            return "Hold-to-repeat settings are missing.";
        }

        if (double.IsNaN(h.IntervalMs) || h.IntervalMs < MacroLimits.MinIntervalMs)
        {
            return "Hold-to-repeat interval must be at least 1 ms.";
        }

        if (double.IsNaN(h.HoldMs) || h.HoldMs < 0)
        {
            return "Hold duration cannot be negative.";
        }

        if (h.HoldMs >= h.IntervalMs)
        {
            return "Hold duration must be shorter than the repeat interval.";
        }

        if (h.TargetKind == InputTargetKind.Key)
        {
            if (h.Code <= 0 || h.Code > 0xFF)
            {
                return "Hold-to-repeat target key is invalid.";
            }
        }
        else if (h.TargetKind == InputTargetKind.MouseButton)
        {
            if (!Enum.IsDefined(typeof(MouseButtonKind), h.Code))
            {
                return "Hold-to-repeat target mouse button is invalid.";
            }
        }
        else
        {
            return "Hold-to-repeat target kind is invalid.";
        }

        return null;
    }

    private void TryStartHold(MacroDefinition macro, HotkeyBinding trigger)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_gate)
        {
            if (_session != null)
            {
                return; // another activity (or the same hold) is active: ignore
            }
        }

        ValidationResult result;
        try
        {
            result = MacroValidator.Validate(macro);
        }
        catch (Exception ex)
        {
            SetErrorIfIdle("Macro could not be validated: " + ex.Message);
            return;
        }

        if (!result.IsValid)
        {
            string message = string.IsNullOrWhiteSpace(result.ErrorSummary)
                ? "The hold-to-repeat macro is invalid."
                : result.ErrorSummary;
            SetErrorIfIdle(message);
            return;
        }

        string? holdError = ValidateHoldMacro(macro);
        if (holdError != null)
        {
            SetErrorIfIdle(holdError);
            return;
        }

        WorkSession? session = null;
        EngineStatus? status = null;
        long seq = 0;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || _session != null)
            {
                return;
            }

            session = new WorkSession
            {
                Kind = SessionKind.Hold,
                Config = Volatile.Read(ref _config),
                Macro = macro,
                MacroId = macro.Id,
                Trigger = trigger,
                StartTicks = _clock.GetTimestamp(),
            };
            _session = session;
            status = new EngineStatus
            {
                Activity = EngineActivity.HoldToRepeat,
                Detail = macro.Name,
                Message = null,
            };
            seq = SetStatusLocked(status);
        }

        RaiseStatus(status, seq);
        StartWorker(session, "AutoClicker.Hold", () => HoldWorkerMain(session));
    }

    private void HoldWorkerMain(WorkSession s)
    {
        Exception? failure = null;
        try
        {
            var macro = s.Macro!;
            var h = macro.HoldToRepeat!;
            var ct = s.Cts.Token;
            double freq = _clock.Frequency;
            long start = s.StartTicks;
            long intervalTicks = Math.Max(1, ClockMath.MsToTicks(h.IntervalMs, freq));
            double holdMs = Math.Clamp(h.HoldMs, 0, Math.Max(0, h.IntervalMs));
            long holdTicks = ClockMath.MsToTicks(holdMs, freq);

            long k = 0;
            while (!ct.IsCancellationRequested)
            {
                long tickDeadline = start + k * intervalTicks;
                if (!_waiter.WaitUntil(tickDeadline, ct) || ct.IsCancellationRequested)
                {
                    break;
                }

                PressHoldTarget(s, h);
                long holdDeadline = tickDeadline + holdTicks;
                bool completed = _waiter.WaitUntil(holdDeadline, ct);
                ReleaseHeldInputs(s);
                if (!completed || ct.IsCancellationRequested)
                {
                    break;
                }

                long now = _clock.GetTimestamp();
                long nextK = k + 1;
                long nextDeadline = start + nextK * intervalTicks;
                if (now > nextDeadline)
                {
                    long computed = (now - start) / intervalTicks + 1;
                    if (computed > nextK)
                    {
                        nextK = computed;
                    }
                }

                k = nextK;
            }
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            Exception? releaseError = TryReleaseHeldInputs(s);
            EngineStatus final;
            if (failure != null)
            {
                final = ErrorStatus(DescribeError(failure));
            }
            else if (releaseError != null)
            {
                final = ErrorStatus(DescribeError(releaseError));
            }
            else
            {
                final = EngineStatus.Idle;
            }

            CompleteSession(s, final);
        }
    }

    private void PressHoldTarget(WorkSession s, HoldToRepeatConfig h)
    {
        if (h.TargetKind == InputTargetKind.Key)
        {
            int vk = h.Code;
            int scan = h.ScanCode;
            _injector.KeyDown(vk, scan);
            lock (_gate)
            {
                s.HeldKeys[vk] = scan;
            }
        }
        else
        {
            if (!Enum.IsDefined(typeof(MouseButtonKind), h.Code))
            {
                throw new InvalidOperationException($"Hold-to-repeat target has an invalid mouse button ({h.Code}).");
            }

            var button = (MouseButtonKind)h.Code;
            _injector.MouseButtonDown(button);
            lock (_gate)
            {
                s.HeldMouseButtons.Add(button);
            }
        }
    }

    private void StopHoldIfTriggerReleased(bool isKey, int code)
    {
        WorkSession? s;
        lock (_gate)
        {
            s = _session;
            if (s == null || s.Kind is not (SessionKind.Hold or SessionKind.HoldKey) || s.Trigger == null)
            {
                return;
            }

            var expectedKind = isKey ? HotkeyKind.Key : HotkeyKind.MouseButton;
            if (s.Trigger.Kind != expectedKind || s.Trigger.Code != code)
            {
                return;
            }

            CancelSessionLocked(s);
        }

        FinishStopping(s, () => EngineStatus.Idle);
    }

    // ------------------------------------------------------------------
    // Hold-key (hold a key/button while the trigger is held)
    // ------------------------------------------------------------------

    private static string? ValidateHoldKeyMacro(MacroDefinition macro)
    {
        if (macro.Type != MacroType.HoldKey)
        {
            return "This macro is not a hold-key macro.";
        }

        if (macro.HoldKey == null)
        {
            return "Hold-key settings are missing.";
        }

        return null;
    }

    private void TryStartHoldKey(MacroDefinition macro, HotkeyBinding trigger)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_gate)
        {
            if (_session != null)
            {
                return;
            }
        }

        ValidationResult result;
        try
        {
            result = MacroValidator.Validate(macro);
        }
        catch (Exception ex)
        {
            SetErrorIfIdle("Macro could not be validated: " + ex.Message);
            return;
        }

        if (!result.IsValid)
        {
            var message = string.IsNullOrWhiteSpace(result.ErrorSummary)
                ? "The hold-key macro is invalid."
                : result.ErrorSummary;
            SetErrorIfIdle(message);
            return;
        }

        var holdError = ValidateHoldKeyMacro(macro);
        if (holdError != null)
        {
            SetErrorIfIdle(holdError);
            return;
        }

        WorkSession? session = null;
        EngineStatus? status = null;
        long seq = 0;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || _session != null)
            {
                return;
            }

            session = new WorkSession
            {
                Kind = SessionKind.HoldKey,
                Config = Volatile.Read(ref _config),
                Macro = macro,
                MacroId = macro.Id,
                Trigger = trigger,
                StartTicks = _clock.GetTimestamp(),
            };
            _session = session;
            status = new EngineStatus
            {
                Activity = EngineActivity.HoldKey,
                Detail = macro.Name,
                Message = null,
            };
            seq = SetStatusLocked(status);
        }

        RaiseStatus(status, seq);
        StartWorker(session, "AutoClicker.HoldKey", () => HoldKeyWorkerMain(session));
    }

    private void HoldKeyWorkerMain(WorkSession s)
    {
        Exception? failure = null;
        try
        {
            var ct = s.Cts.Token;
            var h = s.Macro!.HoldKey!;
            if (!ct.IsCancellationRequested)
            {
                if (h.TargetKind == InputTargetKind.Key)
                {
                    int vk = h.Code;
                    int scan = h.ScanCode;
                    _injector.KeyDown(vk, scan);
                    lock (_gate)
                    {
                        s.HeldKeys[vk] = scan;
                    }
                }
                else
                {
                    if (!Enum.IsDefined(typeof(MouseButtonKind), h.Code))
                    {
                        throw new InvalidOperationException($"Hold-key target has an invalid mouse button ({h.Code}).");
                    }

                    var button = (MouseButtonKind)h.Code;
                    _injector.MouseButtonDown(button);
                    lock (_gate)
                    {
                        s.HeldMouseButtons.Add(button);
                    }
                }
            }

            try
            {
                ct.WaitHandle.WaitOne();
            }
            catch (ObjectDisposedException)
            {
                // cancelled/disposed
            }
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            Exception? releaseError = TryReleaseHeldInputs(s);
            EngineStatus final;
            if (failure != null)
            {
                final = ErrorStatus(DescribeError(failure));
            }
            else if (releaseError != null)
            {
                final = ErrorStatus(DescribeError(releaseError));
            }
            else
            {
                final = EngineStatus.Idle;
            }

            CompleteSession(s, final);
        }
    }

    // ------------------------------------------------------------------
    // Recording
    // ------------------------------------------------------------------

    private void StopRecordingCore(bool emergency)
    {
        WorkSession? s;
        RecordingClaim? claim = null;
        bool countdownCancel = false;
        bool waitForOtherFinalize = false;

        lock (_gate)
        {
            s = _session;
            if (s == null)
            {
                return;
            }

            if (s.Kind == SessionKind.RecordCountdown)
            {
                // Cancelling a pre-roll countdown never raises RecordingCompleted.
                CancelSessionLocked(s);
                countdownCancel = true;
            }
            else if (s.Kind == SessionKind.Recording)
            {
                claim = ClaimRecordingFinalizeLocked(s, emergency ? RecordingStopReason.Emergency : RecordingStopReason.User);
            }
            else if (s.Kind == SessionKind.RecordingFinalizing)
            {
                waitForOtherFinalize = true;
            }
            else
            {
                return;
            }
        }

        if (countdownCancel)
        {
            JoinWorker(s);
            CompleteIfStillActive(s, EngineStatus.Idle);
            return;
        }

        if (claim != null)
        {
            // The recording worker wakes on cancellation and exits; wait for it before publishing.
            JoinWorker(s);
            ExecuteRecordingFinalize(s, claim);
            return;
        }

        if (waitForOtherFinalize)
        {
            // Another thread already claimed finalization and will publish Idle/Error and raise the event.
            s.Finalized.Wait(WorkerJoinTimeoutMs);
        }
    }

    /// <summary>Must be called while holding <see cref="_gate"/>.</summary>
    private RecordingClaim? ClaimRecordingFinalizeLocked(WorkSession s, RecordingStopReason reason, string? forcedError = null)
    {
        if (_session != s || s.Kind != SessionKind.Recording || s.FinalizeClaimed)
        {
            return null;
        }

        s.FinalizeClaimed = true;
        s.Kind = SessionKind.RecordingFinalizing;

        long now = _clock.GetTimestamp();
        double durationMs = Math.Max(0, ClockMath.TicksToMs(now - s.RunStartTicks, _clock.Frequency));
        if (reason == RecordingStopReason.Limit)
        {
            durationMs = Math.Min(durationMs, RecordingLimits.MaxDurationMs);
        }

        var raw = s.Recorded?.ToList() ?? new List<RecordedInput>();
        s.Recorded = null;

        try
        {
            s.Cts.Cancel();
        }
        catch
        {
            // ignored
        }

        return new RecordingClaim(raw, reason, durationMs, forcedError);
    }

    private void ExecuteRecordingFinalize(WorkSession s, RecordingClaim claim)
    {
        IReadOnlyList<MacroAction> actions;
        string? error = claim.ForcedError;

        if (error == null)
        {
            try
            {
                actions = MacroRecordingBuilder.Build(claim.Raw).ToList();
            }
            catch (Exception ex)
            {
                actions = Array.Empty<MacroAction>();
                error = "The recording could not be converted into a macro: " + ex.Message;
            }
        }
        else
        {
            // Keep whatever could be built from the captured events.
            try
            {
                actions = MacroRecordingBuilder.Build(claim.Raw).ToList();
            }
            catch
            {
                actions = Array.Empty<MacroAction>();
            }
        }

        var finalReason = error != null ? RecordingStopReason.Error : claim.Reason;
        var status = error != null ? ErrorStatus(error) : EngineStatus.Idle;
        long seq = 0;
        lock (_gate)
        {
            if (_session == s)
            {
                _session = null;
            }

            seq = SetStatusLocked(status);
        }

        var args = new RecordingCompletedEventArgs(actions, finalReason, claim.DurationMs);
        try
        {
            RaiseStatusThen(status, seq, () => RecordingCompleted?.Invoke(this, args));
        }
        finally
        {
            s.Finalized.Set();
        }
    }

    /// <summary>
    /// Builds a live preview outside locks and raises it under the serialized event gate, but only
    /// while the recording is still active (never after finalization/completion).
    /// </summary>
    private void RaiseRecordingProgress(
        WorkSession s,
        List<RecordedInput> eventsSnapshot,
        double normalizedNowMs,
        double rawElapsedMs,
        int rawEventCount,
        long epoch)
    {
        List<MacroAction> actions;
        try
        {
            actions = MacroRecordingBuilder.BuildLive(eventsSnapshot, normalizedNowMs);
        }
        catch
        {
            // The live preview is best-effort and must never disturb the actual recording.
            return;
        }

        var args = new RecordingProgressEventArgs(actions, rawElapsedMs, rawEventCount);
        lock (_eventGate)
        {
            bool shouldRaise;
            lock (_gate)
            {
                // Only raise while still actively recording, and never raise a snapshot captured
                // before a newer mutation/undo that has already been published.
                shouldRaise = _session == s
                    && s.Kind == SessionKind.Recording
                    && !s.FinalizeClaimed
                    && epoch >= s.LastEmittedProgressEpoch;
                if (shouldRaise)
                {
                    s.LastEmittedProgressEpoch = epoch;
                }
            }

            if (!shouldRaise)
            {
                return;
            }

            try
            {
                RecordingProgress?.Invoke(this, args);
            }
            catch
            {
                // ignored
            }
        }
    }

    private void RecordingWorkerMain(WorkSession s)
    {
        try
        {
            var ct = s.Cts.Token;
            double freq = _clock.Frequency;
            long throttleTicks = Math.Max(1, ClockMath.MsToTicks(RecordingProgressThrottleMs, freq));

            if (s.PreRollMs > 0)
            {
                // Optional pre-roll: stay in CountdownRecording until the deadline, publishing throttled
                // countdown status updates (ElapsedMs counts up, TargetDurationMs = pre-roll length).
                long countdownStart = s.StartTicks;
                long countdownEnd = s.CountdownEndTicks;
                long nextWake = countdownStart + throttleTicks;

                while (true)
                {
                    if (ct.IsCancellationRequested)
                    {
                        return;
                    }

                    long now = _clock.GetTimestamp();
                    if (now >= countdownEnd)
                    {
                        break;
                    }

                    long waitDeadline = Math.Min(nextWake, countdownEnd);
                    if (!_waiter.WaitUntil(waitDeadline, ct))
                    {
                        return; // cancelled (StopRecording/F7/Emergency/StopAll/Dispose)
                    }

                    now = _clock.GetTimestamp();
                    if (now >= countdownEnd)
                    {
                        break;
                    }

                    double elapsedMs = Math.Max(0, ClockMath.TicksToMs(now - countdownStart, freq));
                    TryPublishLive(s, () => new EngineStatus
                    {
                        Activity = EngineActivity.CountdownRecording,
                        Detail = null,
                        Message = null,
                        ClickCount = 0,
                        ElapsedMs = elapsedMs,
                        TargetDurationMs = s.PreRollMs,
                    });

                    nextWake += throttleTicks;
                    if (nextWake <= now)
                    {
                        nextWake = now + throttleTicks; // skip missed boundaries; no burst
                    }
                }

                EngineStatus recordingStatus;
                long recordingSeq;
                long transitionNow = _clock.GetTimestamp();
                lock (_gate)
                {
                    if (_session != s || s.StopRequested || s.Kind != SessionKind.RecordCountdown)
                    {
                        return; // cancelled at the boundary; Stop path owns the Idle status
                    }

                    // The recording clock starts when Recording actually begins (not at countdown start).
                    s.Kind = SessionKind.Recording;
                    s.RunStartTicks = transitionNow;
                    recordingStatus = new EngineStatus
                    {
                        Activity = EngineActivity.Recording,
                        Detail = null,
                        Message = null,
                    };
                    recordingSeq = SetStatusLocked(recordingStatus);
                }

                RaiseStatus(recordingStatus, recordingSeq);
            }

            long limitDeadline = s.RunStartTicks + ClockMath.MsToTicks(RecordingLimits.MaxDurationMs, freq);

            while (true)
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                long waitDeadline = 0;
                CancellationToken wakeToken = CancellationToken.None;
                bool emitProgress = false;
                double rawElapsedMs = 0;
                double normalizedNowMs = 0;
                int rawEventCount = 0;
                long progressEpoch = 0;
                List<RecordedInput>? eventsSnapshot = null;
                RecordingClaim? limitClaim = null;

                lock (_gate)
                {
                    if (_session != s || s.Kind != SessionKind.Recording || s.FinalizeClaimed)
                    {
                        return;
                    }

                    long now = _clock.GetTimestamp();
                    if (now >= limitDeadline)
                    {
                        limitClaim = ClaimRecordingFinalizeLocked(s, RecordingStopReason.Limit);
                    }
                    else
                    {
                        if (s.ProgressWakeCts == null || s.ProgressWakeCts.IsCancellationRequested)
                        {
                            if (s.ProgressWakeCts != null)
                            {
                                (s.RetiredProgressWakeCts ??= new List<CancellationTokenSource>()).Add(s.ProgressWakeCts);
                            }

                            s.ProgressWakeCts = new CancellationTokenSource();
                        }

                        wakeToken = s.ProgressWakeCts.Token;

                        if (!s.HasFirstInput)
                        {
                            // No captured input yet: sleep until a first-input signal or the duration limit.
                            waitDeadline = limitDeadline;
                        }
                        else
                        {
                            // First snapshot is emitted immediately; subsequent snapshots are throttled.
                            long dueTicks = s.ProgressEmitted ? s.LastProgressTicks + throttleTicks : now;
                            if (dueTicks <= now)
                            {
                                emitProgress = true;
                                waitDeadline = now;
                                rawElapsedMs = Math.Max(0, ClockMath.TicksToMs(now - s.RunStartTicks, freq));
                                normalizedNowMs = Math.Max(s.LatestNormalizedMs, Math.Max(0, ClockMath.TicksToMs(now - s.FirstInputTicks, freq)));
                                rawEventCount = s.Recorded?.Count ?? 0;
                                progressEpoch = s.ProgressEpoch;
                                eventsSnapshot = s.Recorded != null ? new List<RecordedInput>(s.Recorded) : null;
                                s.ProgressEmitted = true;
                                s.LastProgressTicks = now;
                            }
                            else
                            {
                                waitDeadline = Math.Min(dueTicks, limitDeadline);
                            }
                        }
                    }
                }

                if (limitClaim != null)
                {
                    JoinWorker(s);
                    ExecuteRecordingFinalize(s, limitClaim);
                    return;
                }

                if (emitProgress && eventsSnapshot != null)
                {
                    RaiseRecordingProgress(s, eventsSnapshot, normalizedNowMs, rawElapsedMs, rawEventCount, progressEpoch);
                    continue;
                }

                bool reached;
                if (wakeToken.CanBeCanceled)
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, wakeToken);
                    reached = _waiter.WaitUntil(waitDeadline, linked.Token);
                }
                else
                {
                    reached = _waiter.WaitUntil(waitDeadline, ct);
                }

                if (ct.IsCancellationRequested)
                {
                    return;
                }

                // Loop: re-evaluate the schedule (deadline reached, first-input signal, or limit).
            }
        }
        catch (Exception ex)
        {
            RecordingClaim? claim = null;
            EngineStatus? errorStatus = null;
            long errorSeq = 0;
            lock (_gate)
            {
                if (_session == s)
                {
                    if (s.Kind == SessionKind.Recording)
                    {
                        claim = ClaimRecordingFinalizeLocked(s, RecordingStopReason.Error, "Recording stopped unexpectedly: " + ex.Message);
                    }
                    else if (s.Kind == SessionKind.RecordCountdown)
                    {
                        errorStatus = ErrorStatus("Recording pre-roll failed: " + ex.Message);
                        _session = null;
                        errorSeq = SetStatusLocked(errorStatus);
                    }
                }
            }

            if (errorStatus != null)
            {
                RaiseStatus(errorStatus, errorSeq);
            }
            else if (claim != null)
            {
                ExecuteRecordingFinalize(s, claim);
            }
        }
        finally
        {
            lock (_gate)
            {
                try
                {
                    s.ProgressWakeCts?.Dispose();
                }
                catch
                {
                    // ignored
                }

                s.ProgressWakeCts = null;
                if (s.RetiredProgressWakeCts != null)
                {
                    foreach (var cts in s.RetiredProgressWakeCts)
                    {
                        try
                        {
                            cts.Dispose();
                        }
                        catch
                        {
                            // ignored
                        }
                    }

                    s.RetiredProgressWakeCts.Clear();
                }
            }
        }
    }

    private void RecordPhysicalEvent(RecordedInputKind kind, int code, int scanCode, int wheelDelta, bool checkExclusion)
    {
        WorkSession? s;
        RecordingClaim? claim = null;
        lock (_gate)
        {
            s = _session;
            if (s == null || s.Kind != SessionKind.Recording || s.FinalizeClaimed || s.Recorded == null)
            {
                return;
            }

            if (checkExclusion)
            {
                var cfg = s.Config;
                bool excluded = kind is RecordedInputKind.KeyDown or RecordedInputKind.KeyUp
                    ? cfg.ExcludedKeys.Contains(code)
                    : cfg.ExcludedMouseButtons.Contains(code);
                if (excluded)
                {
                    return;
                }
            }

            long now = _clock.GetTimestamp();
            double rawElapsedMs = Math.Max(0, ClockMath.TicksToMs(now - s.RunStartTicks, _clock.Frequency));
            double normalizedMs;
            bool isFirstInput = !s.HasFirstInput;
            if (isFirstInput)
            {
                // Leading idle time is trimmed: the first captured input starts the macro timeline at 0.
                s.HasFirstInput = true;
                s.FirstInputTicks = now;
                normalizedMs = 0;
            }
            else
            {
                double delta = Math.Max(0, ClockMath.TicksToMs(now - s.FirstInputTicks, _clock.Frequency));
                normalizedMs = Math.Max(delta, s.LatestNormalizedMs);
            }

            s.LatestNormalizedMs = normalizedMs;
            s.Recorded.Add(new RecordedInput(kind, code, scanCode, normalizedMs, wheelDelta));
            s.ProgressEpoch++;

            if (isFirstInput)
            {
                // Wake the worker so the first progress snapshot is raised immediately (not throttled).
                try
                {
                    s.ProgressWakeCts?.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // ignored
                }
            }

            if (s.Recorded.Count >= RecordingLimits.MaxEvents || rawElapsedMs >= RecordingLimits.MaxDurationMs)
            {
                claim = ClaimRecordingFinalizeLocked(s, RecordingStopReason.Limit);
            }
        }

        if (claim != null && s != null)
        {
            JoinWorker(s);
            ExecuteRecordingFinalize(s, claim);
        }
    }

    // ------------------------------------------------------------------
    // Hook events and input dispatch
    // ------------------------------------------------------------------

    private void OnHookKeyChanged(int virtualKey, int scanCode, bool isDown, bool isInjected)
    {
        if (isInjected)
        {
            return;
        }

        EnqueueInput(new InputEvent(isDown ? InputEventKind.KeyDown : InputEventKind.KeyUp, virtualKey, scanCode));
    }

    private void OnHookMouseButtonChanged(MouseButtonKind button, bool isDown, bool isInjected)
    {
        if (isInjected)
        {
            return;
        }

        EnqueueInput(new InputEvent(isDown ? InputEventKind.MouseDown : InputEventKind.MouseUp, (int)button, 0));
    }

    private void OnHookWheel(int delta, bool isInjected)
    {
        if (isInjected)
        {
            return;
        }

        EnqueueInput(new InputEvent(InputEventKind.Wheel, 0, 0, delta));
    }

    private void EnqueueInput(InputEvent evt)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _inputQueue.Enqueue(evt);
        Interlocked.Increment(ref _inputEnqueued);
        try
        {
            _inputSignal.Set();
        }
        catch (ObjectDisposedException)
        {
            // ignored
        }
    }

    private void DispatcherMain()
    {
        while (!_dispatcherStop)
        {
            try
            {
                _inputSignal.WaitOne(100);
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            DrainInputQueue();
        }

        DrainInputQueue();
    }

    private void DrainInputQueue()
    {
        while (_inputQueue.TryDequeue(out var evt))
        {
            try
            {
                ProcessInputEvent(evt);
            }
            catch (Exception ex)
            {
                ReportUnexpectedInputError(ex);
            }
            finally
            {
                Interlocked.Increment(ref _inputProcessed);
            }
        }
    }

    private void ReportUnexpectedInputError(Exception ex)
    {
        try
        {
            if (_session == null)
            {
                SetErrorIfIdle("Input handling failed: " + ex.Message);
            }
        }
        catch
        {
            // ignored
        }
    }

    private void ProcessInputEvent(InputEvent evt)
    {
        switch (evt.Kind)
        {
            case InputEventKind.KeyDown:
                ProcessKeyDown(evt.Code, evt.ScanCode);
                break;
            case InputEventKind.KeyUp:
                ProcessKeyUp(evt.Code, evt.ScanCode);
                break;
            case InputEventKind.MouseDown:
                ProcessMouseDown((MouseButtonKind)evt.Code);
                break;
            case InputEventKind.MouseUp:
                ProcessMouseUp((MouseButtonKind)evt.Code);
                break;
            case InputEventKind.Wheel:
                ProcessWheel(evt.WheelDelta);
                break;
        }
    }

    private HotkeyModifiers GetCurrentModifiers()
    {
        var modifiers = HotkeyModifiers.None;
        foreach (int vk in _keysDown)
        {
            switch (vk)
            {
                case VkLShift:
                case VkRShift:
                case VkShift:
                    modifiers |= HotkeyModifiers.Shift;
                    break;
                case VkLControl:
                case VkRControl:
                case VkControl:
                    modifiers |= HotkeyModifiers.Control;
                    break;
                case VkLMenu:
                case VkRMenu:
                case VkMenu:
                    modifiers |= HotkeyModifiers.Alt;
                    break;
                case VkLWin:
                case VkRWin:
                    modifiers |= HotkeyModifiers.Windows;
                    break;
            }
        }

        return modifiers;
    }

    private void ProcessKeyDown(int vk, int scan)
    {
        // Ignore auto-repeat key downs (held key generating repeated key downs).
        if (!_keysDown.Add(vk))
        {
            return;
        }

        var modifiers = GetCurrentModifiers();
        var binding = new HotkeyBinding(HotkeyKind.Key, vk, modifiers);
        var cfg = Volatile.Read(ref _config);

        SessionKind? kind;
        ConfigSnapshot activeCfg;
        lock (_gate)
        {
            kind = _session?.Kind;
            activeCfg = _session?.Config ?? cfg;
        }

        if (kind == SessionKind.Recording)
        {
            RecordPhysicalEvent(RecordedInputKind.KeyDown, vk, scan, 0, checkExclusion: true);
            HandleRecordingControlHotkey(activeCfg, binding);
            return;
        }

        if (kind is SessionKind.RecordCountdown or SessionKind.RecordingFinalizing)
        {
            // Pre-roll countdown: nothing is captured; only Record (cancels) and Emergency Stop act.
            HandleRecordingControlHotkey(activeCfg, binding);
            return;
        }

        if (IsHotkeySuspended)
        {
            return;
        }

        if (cfg.ControlHotkeys.TryGetValue(binding, out var control))
        {
            if (control is ControlHotkey.StartStopClicker or ControlHotkey.CapturePoint)
            {
                HandleWorkspaceHotkey(control, binding, cfg);
            }
            else
            {
                ExecuteControlHotkey(control, binding);
            }

            return;
        }

        // Per-macro triggers are global: they work from any workspace/tab. Control hotkeys
        // (including the primary action hotkey) take priority if an invalid profile duplicates them.
        var trigger = FindTrigger(cfg, binding);
        if (trigger != null)
        {
            HandleMacroTriggerPress(trigger, binding);
        }
    }

    private void ProcessKeyUp(int vk, int scan)
    {
        _keysDown.Remove(vk);

        StopHoldIfTriggerReleased(isKey: true, code: vk);
        StopHeldClickerIfTriggerReleased(isKey: true, code: vk);
        StopHeldRunIfTriggerReleased(isKey: true, code: vk);

        SessionKind? kind;
        lock (_gate)
        {
            kind = _session?.Kind;
        }

        if (kind == SessionKind.Recording)
        {
            RecordPhysicalEvent(RecordedInputKind.KeyUp, vk, scan, 0, checkExclusion: true);
        }
    }

    private void ProcessMouseDown(MouseButtonKind button)
    {
        if (!_buttonsDown.Add(button))
        {
            return;
        }

        var modifiers = GetCurrentModifiers();
        var binding = new HotkeyBinding(HotkeyKind.MouseButton, (int)button, modifiers);
        var cfg = Volatile.Read(ref _config);

        SessionKind? kind;
        ConfigSnapshot activeCfg;
        lock (_gate)
        {
            kind = _session?.Kind;
            activeCfg = _session?.Config ?? cfg;
        }

        if (kind == SessionKind.Recording)
        {
            RecordPhysicalEvent(RecordedInputKind.MouseButtonDown, (int)button, 0, 0, checkExclusion: true);
            HandleRecordingControlHotkey(activeCfg, binding);
            return;
        }

        if (kind is SessionKind.RecordCountdown or SessionKind.RecordingFinalizing)
        {
            // Pre-roll countdown: nothing is captured; only Record (cancels) and Emergency Stop act.
            HandleRecordingControlHotkey(activeCfg, binding);
            return;
        }

        if (IsHotkeySuspended)
        {
            return;
        }

        if (cfg.ControlHotkeys.TryGetValue(binding, out var control))
        {
            if (control is ControlHotkey.StartStopClicker or ControlHotkey.CapturePoint)
            {
                HandleWorkspaceHotkey(control, binding, cfg);
            }
            else
            {
                ExecuteControlHotkey(control, binding);
            }

            return;
        }

        // Per-macro triggers are global: they work from any workspace/tab. Control hotkeys
        // (including the primary action hotkey) take priority if an invalid profile duplicates them.
        var trigger = FindTrigger(cfg, binding);
        if (trigger != null)
        {
            HandleMacroTriggerPress(trigger, binding);
        }
    }

    private void ProcessMouseUp(MouseButtonKind button)
    {
        _buttonsDown.Remove(button);

        StopHoldIfTriggerReleased(isKey: false, code: (int)button);
        StopHeldClickerIfTriggerReleased(isKey: false, code: (int)button);
        StopHeldRunIfTriggerReleased(isKey: false, code: (int)button);

        SessionKind? kind;
        lock (_gate)
        {
            kind = _session?.Kind;
        }

        if (kind == SessionKind.Recording)
        {
            RecordPhysicalEvent(RecordedInputKind.MouseButtonUp, (int)button, 0, 0, checkExclusion: true);
        }
    }

    private void ProcessWheel(int delta)
    {
        SessionKind? kind;
        lock (_gate)
        {
            kind = _session?.Kind;
        }

        if (kind == SessionKind.Recording)
        {
            RecordPhysicalEvent(RecordedInputKind.MouseWheel, 0, 0, delta, checkExclusion: false);
        }
    }

    private void HandleRecordingControlHotkey(ConfigSnapshot cfg, HotkeyBinding binding)
    {
        if (!cfg.ControlHotkeys.TryGetValue(binding, out var control))
        {
            return;
        }

        if (control == ControlHotkey.Record)
        {
            StopRecordingCore(emergency: false);
        }
        else if (control == ControlHotkey.EmergencyStop)
        {
            StopAllCore();
        }
    }

    /// <summary>
    /// Routes workspace-scoped control hotkeys: the primary action (StartStopClicker binding) and
    /// CapturePoint. In the AutoClicker workspace the primary drives the clicker; in the Macro
    /// workspace it drives the selected macro; in None both are ignored. CapturePoint works in both
    /// AutoClicker and Macro (the app routes the captured point to the clicker or selected macro action).
    /// Per-macro triggers are global and are handled separately in ProcessKeyDown/ProcessMouseDown.
    /// </summary>
    private void HandleWorkspaceHotkey(ControlHotkey control, HotkeyBinding binding, ConfigSnapshot cfg)
    {
        WorkspaceTool workspace;
        string? selectedMacroId;
        lock (_gate)
        {
            workspace = _activeWorkspace;
            selectedMacroId = _selectedMacroId;
        }

        if (control == ControlHotkey.StartStopClicker)
        {
            switch (workspace)
            {
                case WorkspaceTool.AutoClicker:
                    HandleStartStopClickerHotkey(binding, cfg);
                    break;

                case WorkspaceTool.Macro:
                    HandleMacroWorkspacePrimary(binding, selectedMacroId, cfg);
                    break;

                default:
                    // None/Settings: the primary hotkey is ignored entirely.
                    break;
            }
        }
        else if (control == ControlHotkey.CapturePoint)
        {
            if (workspace is not (WorkspaceTool.AutoClicker or WorkspaceTool.Macro))
            {
                return;
            }

            CapturePointCore();
        }
    }

    private void CapturePointCore()
    {
        CursorPoint position;
        try
        {
            position = _injector.GetCursorPosition();
        }
        catch (Exception ex)
        {
            ReportUnexpectedInputError(ex);
            return;
        }

        RaisePointCaptured(position);
    }

    private void HandleMacroWorkspacePrimary(HotkeyBinding binding, string? selectedMacroId, ConfigSnapshot cfg)
    {
        if (string.IsNullOrEmpty(selectedMacroId))
        {
            return;
        }

        MacroDefinition? selected = null;
        foreach (var macro in cfg.Macros)
        {
            if (macro.Id == selectedMacroId)
            {
                selected = macro;
                break;
            }
        }

        if (selected == null)
        {
            return; // missing selected macro: no-op
        }

        DispatchMacroHotkeyPress(selected, binding);
    }

    private void HandleMacroTriggerPress(TriggerBinding trigger, HotkeyBinding binding)
    {
        DispatchMacroHotkeyPress(trigger.Macro, binding);
    }

    /// <summary>
    /// Down-press behavior for a macro driven by the primary hotkey (Macro workspace) or by its own trigger.
    /// </summary>
    private void DispatchMacroHotkeyPress(MacroDefinition macro, HotkeyBinding binding)
    {
        if (macro.Type == MacroType.HoldToRepeat)
        {
            TryStartHold(macro, binding);
            return;
        }

        if (macro.Type == MacroType.HoldKey)
        {
            TryStartHoldKey(macro, binding);
            return;
        }

        if (macro.HoldToRun)
        {
            TryStartHeldRun(macro, binding);
            return;
        }

        // Recorded macro without HoldToRun: same as explicit Play/ToggleMacro.
        ToggleMacro(macro.Id);
    }

    /// <summary>
    /// Starts a "held run" of a recorded macro with HoldToRun: repeats iterations until the physical
    /// press that started it is released, which lets the current iteration finish and then ends Idle.
    /// </summary>
    private void TryStartHeldRun(MacroDefinition macro, HotkeyBinding trigger)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_gate)
        {
            if (_session != null)
            {
                // Already active (UI Play/toggle or another run) or another activity is active: ignore, do not latch.
                return;
            }
        }

        ValidationResult result;
        try
        {
            result = MacroValidator.Validate(macro);
        }
        catch (Exception ex)
        {
            SetErrorIfIdle("Macro could not be validated: " + ex.Message);
            return;
        }

        if (!result.IsValid)
        {
            string message = string.IsNullOrWhiteSpace(result.ErrorSummary)
                ? "The macro is invalid and cannot be played."
                : result.ErrorSummary;
            SetErrorIfIdle(message);
            return;
        }

        string? extraError = DefensivePlaybackCheck(macro);
        if (extraError != null)
        {
            SetErrorIfIdle(extraError);
            return;
        }

        double iterationMs = 0;
        foreach (var action in macro.Actions)
        {
            iterationMs += Math.Max(0, action.ExecutionDurationMs);
        }

        if (iterationMs <= 0 && !(macro.LoopGapMs > 0))
        {
            SetErrorIfIdle("A held macro must have a total iteration duration greater than 0 ms.");
            return;
        }

        var cfg = Volatile.Read(ref _config);
        WorkSession? session = null;
        EngineStatus? status = null;
        long seq = 0;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || _session != null)
            {
                return;
            }

            session = new WorkSession
            {
                Kind = SessionKind.Macro,
                Config = cfg,
                Macro = macro,
                MacroId = macro.Id,
                StartTicks = _clock.GetTimestamp(),
                PauseWakeCts = new CancellationTokenSource(),
                HoldToRun = true,
                HeldRunTrigger = trigger,
                HeldRunReleaseWakeCts = new CancellationTokenSource(),
            };
            _session = session;
            status = new EngineStatus
            {
                Activity = EngineActivity.RunningMacro,
                Detail = macro.Name,
                Message = null,
                ElapsedMs = 0,
            };
            seq = SetStatusLocked(status);
        }

        RaiseStatus(status, seq);
        StartWorker(session, "AutoClicker.Macro", () => MacroWorkerMain(session));
    }

    /// <summary>
    /// Physical release of the binding that started a held run: request "finish current iteration then stop".
    /// Matches Kind+Code only (modifiers at release are ignored) and runs even when hotkeys are suspended.
    /// </summary>
    private void StopHeldRunIfTriggerReleased(bool isKey, int code)
    {
        lock (_gate)
        {
            var s = _session;
            if (s == null || s.Kind != SessionKind.Macro || !s.HoldToRun || s.HeldRunTrigger == null)
            {
                return;
            }

            var trigger = s.HeldRunTrigger;
            var expectedKind = isKey ? HotkeyKind.Key : HotkeyKind.MouseButton;
            if (trigger.Kind != expectedKind || trigger.Code != code)
            {
                return;
            }

            if (s.FinishIterationRequested)
            {
                return;
            }

            s.FinishIterationRequested = true;
            try
            {
                s.HeldRunReleaseWakeCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // ignored
            }
        }
    }

    private bool IsHeldRunFinishRequested(WorkSession s)
    {
        lock (_gate)
        {
            return s.HoldToRun && s.FinishIterationRequested;
        }
    }

    /// <summary>
    /// Start/Stop Clicker hotkey press in the AutoClicker workspace. In Toggle mode this behaves exactly
    /// like <see cref="ToggleClicker"/>. In Hold mode it starts the clicker on press (latched to this
    /// binding, which then stops it on release), but keeps toggle-stop behavior when the clicker is
    /// already active from another path.
    /// </summary>
    private void HandleStartStopClickerHotkey(HotkeyBinding binding, ConfigSnapshot cfg)
    {
        bool holdMode = cfg.Clicker.ActivationMode == ClickerActivationMode.Hold;

        SessionKind? kind;
        lock (_gate)
        {
            kind = _session?.Kind;
        }

        if (!holdMode)
        {
            ToggleClicker();
            return;
        }

        if (kind is SessionKind.ClickerCountdown or SessionKind.ClickerRun)
        {
            // Clicker is already active (started from UI/tray/toggle path, or a fresh press): toggle-stop.
            ToggleClicker();
            return;
        }

        if (kind != null)
        {
            // Another activity is active: ignore Hold-mode trigger presses.
            return;
        }

        // Idle or Error: start exactly like StartClicker(); latch only if validation succeeds.
        StartClickerCore(binding);
    }

    private void ExecuteControlHotkey(ControlHotkey control, HotkeyBinding binding)
    {
        switch (control)
        {
            case ControlHotkey.StartStopClicker:
                HandleWorkspaceHotkey(control, binding, Volatile.Read(ref _config));
                break;

            case ControlHotkey.CapturePoint:
                HandleWorkspaceHotkey(control, binding, Volatile.Read(ref _config));
                break;

            case ControlHotkey.Record:
                ToggleRecordingFromHotkey();
                break;

            case ControlHotkey.StopMacro:
                StopMacro();
                break;

            case ControlHotkey.PauseResume:
                TogglePause();
                break;

            case ControlHotkey.ProfileSwitch:
                RaiseProfileSwitchRequested();
                break;

            case ControlHotkey.EmergencyStop:
                StopAllCore();
                break;
        }
    }

    private void RaiseProfileSwitchRequested()
    {
        lock (_eventGate)
        {
            try
            {
                ProfileSwitchRequested?.Invoke(this, EventArgs.Empty);
            }
            catch
            {
                // ignored
            }
        }
    }

    private void ToggleRecordingFromHotkey()
    {
        SessionKind? kind;
        lock (_gate)
        {
            kind = _session?.Kind;
        }

        if (kind == null)
        {
            // Idle or Error: recording starts immediately, from any workspace.
            StartRecording();
        }
        else if (kind is SessionKind.RecordCountdown or SessionKind.Recording or SessionKind.RecordingFinalizing)
        {
            StopRecordingCore(emergency: false);
        }
    }
}
