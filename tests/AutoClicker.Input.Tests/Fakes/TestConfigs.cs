using AutoClicker.Core.Models;

namespace AutoClicker.Input.Tests.Fakes;

internal static class TestConfigs
{
    public static ClickerConfig Clicker(
        double intervalMs = 100,
        ClickType clickType = ClickType.Single,
        RepeatMode repeat = RepeatMode.FixedCount,
        int repeatCount = 3,
        double durationSeconds = 10,
        MouseButtonKind button = MouseButtonKind.Left,
        PositionMode position = PositionMode.FollowCursor,
        int delaySeconds = 0,
        double multiClickGapMs = 50,
        double holdMs = 0,
        ClickerActivationMode activationMode = ClickerActivationMode.Toggle,
        ClickerTargetKind targetKind = ClickerTargetKind.MouseButton,
        int keyCode = 0x46,
        int keyScanCode = 0x21) => new()
    {
        IntervalMs = intervalMs,
        TargetKind = targetKind,
        KeyCode = keyCode,
        KeyScanCode = keyScanCode,
        ClickType = clickType,
        RepeatMode = repeat,
        RepeatCount = repeatCount,
        RepeatDurationSeconds = durationSeconds,
        MouseButton = button,
        PositionMode = position,
        StartDelaySeconds = delaySeconds,
        MultiClickGapMs = multiClickGapMs,
        HoldMs = holdMs,
        ActivationMode = activationMode,
        HasFixedPoint = position == PositionMode.FixedPoint,
    };

    public static HotkeySettings ControlHotkeys() => new()
    {
        StartStopClicker = HotkeyDefaults.F6,
        CapturePoint = HotkeyDefaults.F5,
        Record = HotkeyDefaults.F7,
        StopMacro = HotkeyDefaults.F8,
        EmergencyStop = HotkeyDefaults.Pause,
    };

    public static MacroDefinition RecordedMacro(
        string id,
        string name,
        MacroPlaybackMode mode,
        IEnumerable<MacroAction> actions,
        int repeatCount = 1,
        double loopGapMs = 0,
        HotkeyBinding? trigger = null,
        double playbackSpeed = 1.0,
        bool holdToRun = false) => new()
    {
        Id = id,
        Name = name,
        Type = MacroType.Recorded,
        PlaybackMode = mode,
        RepeatCount = repeatCount,
        LoopGapMs = loopGapMs,
        Trigger = trigger,
        PlaybackSpeed = playbackSpeed,
        HoldToRun = holdToRun,
        Actions = actions.ToList(),
    };

    public static MacroDefinition HoldMacro(
        string id,
        string name,
        InputTargetKind targetKind,
        int code,
        int scanCode,
        double intervalMs,
        double holdMs,
        HotkeyBinding? trigger = null) => new()
    {
        Id = id,
        Name = name,
        Type = MacroType.HoldToRepeat,
        Trigger = trigger,
        HoldToRepeat = new HoldToRepeatConfig
        {
            TargetKind = targetKind,
            Code = code,
            ScanCode = scanCode,
            IntervalMs = intervalMs,
            HoldMs = holdMs,
        },
    };
}
