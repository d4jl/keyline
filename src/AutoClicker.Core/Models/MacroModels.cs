namespace AutoClicker.Core.Models;

/// <summary>
/// One editable macro action.
/// <para>
/// For <see cref="MacroActionType.KeyPress"/> and <see cref="MacroActionType.MouseButtonPress"/>:
/// <see cref="DelayBeforeMs"/> is the pause before the press, and <see cref="HoldMs"/> is how long it is held.
/// For <see cref="MacroActionType.MouseWheel"/>: <see cref="DelayBeforeMs"/> is the pause before the wheel event.
/// For <see cref="MacroActionType.Wait"/>: <see cref="DelayBeforeMs"/> is the wait duration and <see cref="HoldMs"/> is unused.
/// </para>
/// </summary>
public sealed class MacroAction
{
    public MacroActionType Type { get; set; }

    /// <summary>Virtual-key code for key presses; cast <see cref="MouseButtonKind"/> for mouse presses.</summary>
    public int Code { get; set; }

    public int ScanCode { get; set; }

    public int WheelDelta { get; set; }

    public double DelayBeforeMs { get; set; }

    public double HoldMs { get; set; } = 40;

    /// <summary>When true, a MouseButtonPress action moves the cursor to (FixedX, FixedY) before clicking.</summary>
    public bool HasFixedPoint { get; set; }

    public int FixedX { get; set; }

    public int FixedY { get; set; }

    public bool IsPress => Type is MacroActionType.KeyPress or MacroActionType.MouseButtonPress;

    public bool IsKeyAction => Type is MacroActionType.KeyPress or MacroActionType.KeyDown or MacroActionType.KeyUp;

    public bool IsMouseAction => Type is MacroActionType.MouseButtonPress or MacroActionType.MouseButtonDown or MacroActionType.MouseButtonUp;

    public bool IsMousePress => Type == MacroActionType.MouseButtonPress;

    public double ExecutionDurationMs => Type switch
    {
        MacroActionType.KeyPress or MacroActionType.MouseButtonPress => DelayBeforeMs + HoldMs,
        _ => DelayBeforeMs,
    };

    public static MacroAction KeyPressAction(int virtualKey, int scanCode, double delayBeforeMs = 0, double holdMs = 40) =>
        new()
        {
            Type = MacroActionType.KeyPress,
            Code = virtualKey,
            ScanCode = scanCode,
            DelayBeforeMs = delayBeforeMs,
            HoldMs = holdMs,
        };

    public static MacroAction KeyDownAction(int virtualKey, int scanCode, double delayBeforeMs = 0) =>
        new()
        {
            Type = MacroActionType.KeyDown,
            Code = virtualKey,
            ScanCode = scanCode,
            DelayBeforeMs = delayBeforeMs,
            HoldMs = 0,
        };

    public static MacroAction KeyUpAction(int virtualKey, int scanCode, double delayBeforeMs = 0) =>
        new()
        {
            Type = MacroActionType.KeyUp,
            Code = virtualKey,
            ScanCode = scanCode,
            DelayBeforeMs = delayBeforeMs,
            HoldMs = 0,
        };

    public static MacroAction MousePressAction(MouseButtonKind button, double delayBeforeMs = 0, double holdMs = 40) =>
        new()
        {
            Type = MacroActionType.MouseButtonPress,
            Code = (int)button,
            DelayBeforeMs = delayBeforeMs,
            HoldMs = holdMs,
        };

    public static MacroAction MouseDownAction(MouseButtonKind button, double delayBeforeMs = 0) =>
        new()
        {
            Type = MacroActionType.MouseButtonDown,
            Code = (int)button,
            DelayBeforeMs = delayBeforeMs,
            HoldMs = 0,
        };

    public static MacroAction MouseUpAction(MouseButtonKind button, double delayBeforeMs = 0) =>
        new()
        {
            Type = MacroActionType.MouseButtonUp,
            Code = (int)button,
            DelayBeforeMs = delayBeforeMs,
            HoldMs = 0,
        };

    public static MacroAction WheelAction(int wheelDelta, double delayBeforeMs = 0) =>
        new()
        {
            Type = MacroActionType.MouseWheel,
            WheelDelta = wheelDelta,
            DelayBeforeMs = delayBeforeMs,
            HoldMs = 0,
        };

    public static MacroAction WaitAction(double durationMs) =>
        new()
        {
            Type = MacroActionType.Wait,
            DelayBeforeMs = durationMs,
            HoldMs = 0,
        };

    public MacroAction Clone() => (MacroAction)MemberwiseClone();
}

public sealed class HoldToRepeatConfig
{
    public InputTargetKind TargetKind { get; set; } = InputTargetKind.Key;

    /// <summary>Virtual-key code for a key target; cast <see cref="MouseButtonKind"/> for a mouse target.</summary>
    public int Code { get; set; } = HotkeyDefaults.VkF;

    public int ScanCode { get; set; } = HotkeyDefaults.ScanF;

    public double IntervalMs { get; set; } = 100;

    public double HoldMs { get; set; } = 40;

    public HoldToRepeatConfig Clone() => (HoldToRepeatConfig)MemberwiseClone();
}

/// <summary>Target for a Hold Key macro: the key or mouse button is held down only while its trigger is held.</summary>
public sealed class HoldKeyConfig
{
    public InputTargetKind TargetKind { get; set; } = InputTargetKind.Key;

    public int Code { get; set; } = HotkeyDefaults.VkLShift;

    public int ScanCode { get; set; } = HotkeyDefaults.ScanLShift;

    public HoldKeyConfig Clone() => (HoldKeyConfig)MemberwiseClone();
}

public sealed class MacroDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "New Macro";

    public string Description { get; set; } = string.Empty;

    public MacroType Type { get; set; } = MacroType.Recorded;

    public List<MacroAction> Actions { get; set; } = new();

    public HoldToRepeatConfig? HoldToRepeat { get; set; }

    public HoldKeyConfig? HoldKey { get; set; }

    public HotkeyBinding? Trigger { get; set; }

    /// <summary>Extra trigger hotkeys beyond the primary <see cref="Trigger"/> (works from any tab). Null entries are unassigned slots.</summary>
    public List<HotkeyBinding?> AdditionalTriggers { get; set; } = new();

    /// <summary>All trigger bindings for this macro, primary first.</summary>
    public IEnumerable<HotkeyBinding> AllTriggers()
    {
        if (Trigger is not null)
        {
            yield return Trigger;
        }

        if (AdditionalTriggers is not null)
        {
            foreach (var trigger in AdditionalTriggers)
            {
                if (trigger is not null)
                {
                    yield return trigger;
                }
            }
        }
    }

    /// <summary>
    /// Recorded macros only: when true, holding the trigger (or the workspace primary hotkey while this macro is selected)
    /// repeats the macro until released; releasing lets the current iteration finish and then stops.
    /// When false, a tap toggles playback using <see cref="PlaybackMode"/> as before.
    /// Hold-to-Repeat macros ignore this flag (they always run while held).
    /// </summary>
    public bool HoldToRun { get; set; }

    public MacroPlaybackMode PlaybackMode { get; set; } = MacroPlaybackMode.Once;

    public int RepeatCount { get; set; } = 1;

    public double LoopGapMs { get; set; }

    /// <summary>Playback speed multiplier for recorded macros (0.5 = half speed, 2.0 = double speed).</summary>
    public double PlaybackSpeed { get; set; } = 1.0;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// Duration of one loop iteration for a recorded macro, including <see cref="LoopGapMs"/>.
    /// Returns 0 for <see cref="MacroType.HoldToRepeat"/> macros.
    /// </summary>
    public double IterationDurationMs =>
        Type is MacroType.HoldToRepeat or MacroType.HoldKey
            ? 0
            : Actions.Sum(a => a.ExecutionDurationMs) + Math.Max(0, LoopGapMs);

    public MacroDefinition Clone()
    {
        var clone = (MacroDefinition)MemberwiseClone();
        clone.Actions = Actions.Select(a => a.Clone()).ToList();
        clone.HoldToRepeat = HoldToRepeat?.Clone();
        clone.HoldKey = HoldKey?.Clone();
        clone.AdditionalTriggers = AdditionalTriggers?.ToList() ?? new List<HotkeyBinding?>();
        return clone;
    }
}

/// <summary>Raw physical input captured by the global listener, timestamped from the start of recording.</summary>
public sealed record RecordedInput(
    RecordedInputKind Kind,
    int Code,
    int ScanCode,
    double TimestampMs,
    int WheelDelta = 0);
