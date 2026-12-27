namespace AutoClicker.Core.Models;

public sealed class ClickerConfig
{
    public double IntervalMs { get; set; } = 100;

    /// <summary>Whether each tick emits a mouse click or a keyboard key press.</summary>
    public ClickerTargetKind TargetKind { get; set; } = ClickerTargetKind.MouseButton;

    /// <summary>Virtual-key and scan code used when <see cref="TargetKind"/> is Key.</summary>
    public int KeyCode { get; set; } = HotkeyDefaults.VkF;

    public int KeyScanCode { get; set; } = HotkeyDefaults.ScanF;

    public MouseButtonKind MouseButton { get; set; } = MouseButtonKind.Left;

    public ClickType ClickType { get; set; } = ClickType.Single;

    public RepeatMode RepeatMode { get; set; } = RepeatMode.UntilStopped;

    public int RepeatCount { get; set; } = 100;

    public double RepeatDurationSeconds { get; set; } = 10;

    public PositionMode PositionMode { get; set; } = PositionMode.FollowCursor;

    public int FixedX { get; set; }

    public int FixedY { get; set; }

    public bool HasFixedPoint { get; set; }

    public int StartDelaySeconds { get; set; }

    /// <summary>Delay between the down/up pairs of a double or triple click.</summary>
    public double MultiClickGapMs { get; set; } = 50;

    /// <summary>
    /// How long each physical click holds the mouse button down. 0 means an immediate normal tap.
    /// </summary>
    public double HoldMs { get; set; }

    /// <summary>Whether the global Start/Stop hotkey toggles clicking or must be physically held.</summary>
    public ClickerActivationMode ActivationMode { get; set; } = ClickerActivationMode.Toggle;

    public double Cps => IntervalMs > 0 ? 1000.0 / IntervalMs : 0;

    public ClickerConfig Clone() => (ClickerConfig)MemberwiseClone();
}

public sealed class HotkeySettings
{
    public HotkeyBinding? StartStopClicker { get; set; }

    public HotkeyBinding? CapturePoint { get; set; }

    public HotkeyBinding? Record { get; set; }

    public HotkeyBinding? StopMacro { get; set; }

    public HotkeyBinding? PauseResume { get; set; }

    public HotkeyBinding? EmergencyStop { get; set; }

    /// <summary>App-level Next Profile hotkey (not stored on the profile itself).</summary>
    public HotkeyBinding? ProfileSwitch { get; set; }

    public HotkeySettings Clone() => (HotkeySettings)MemberwiseClone();
}

public readonly record struct CursorPoint(int X, int Y);
