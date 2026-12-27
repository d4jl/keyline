namespace AutoClicker.Core.Models;

public enum MouseButtonKind
{
    Left = 0,
    Right = 1,
    Middle = 2,
    X1 = 3,
    X2 = 4,
}

public enum ClickType
{
    Single = 0,
    Double = 1,
    Triple = 2,
}

public enum ClickerActivationMode
{
    /// <summary>The global Start/Stop hotkey toggles clicking on and off.</summary>
    Toggle = 0,

    /// <summary>Clicking runs only while the global Start/Stop hotkey is physically held.</summary>
    Hold = 1,
}

/// <summary>Which workspace tab currently owns the primary action hotkey (Start/Stop Auto Clicker / Play selected macro).</summary>
public enum WorkspaceTool
{
    /// <summary>No tool is armed (for example, the Settings tab).</summary>
    None = 0,

    /// <summary>The Auto Clicker workspace owns the primary hotkey and capture hotkey.</summary>
    AutoClicker = 1,

    /// <summary>The Macro workspace owns the primary hotkey (selected macro) and per-macro trigger hotkeys.</summary>
    Macro = 2,
}

public enum RepeatMode
{
    UntilStopped = 0,
    FixedCount = 1,
    FixedDuration = 2,
}

public enum PositionMode
{
    FollowCursor = 0,
    FixedPoint = 1,
}

public enum HotkeyKind
{
    Key = 0,
    MouseButton = 1,
}

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Control = 1,
    Alt = 2,
    Shift = 4,
    Windows = 8,
}

public enum InputTargetKind
{
    Key = 0,
    MouseButton = 1,
}

public enum MacroType
{
    Recorded = 0,
    HoldToRepeat = 1,
    HoldKey = 2,
}

/// <summary>What the Auto Clicker sends on each tick: a mouse button or a keyboard key.</summary>
public enum ClickerTargetKind
{
    MouseButton = 0,
    Key = 1,
}

public enum MacroPlaybackMode
{
    Once = 0,
    RepeatCount = 1,
    LoopUntilStopped = 2,
}

public enum MacroActionType
{
    KeyPress = 0,
    MouseButtonPress = 1,
    MouseWheel = 2,
    Wait = 3,
    KeyDown = 4,
    KeyUp = 5,
    MouseButtonDown = 6,
    MouseButtonUp = 7,
}

public enum ThemePreference
{
    System = 0,
    Light = 1,
    Dark = 2,
    Nord = 3,
    Dracula = 4,
    Monokai = 5,
    TokyoNight = 6,
    CatppuccinMocha = 7,
    SolarizedLight = 8,
    Gruvbox = 9,
}

public enum EngineActivity
{
    Idle = 0,
    CountdownClicker = 1,
    CountdownRecording = 2,
    RunningClicker = 3,
    RunningMacro = 4,
    HoldToRepeat = 5,
    Recording = 6,
    Error = 7,
    HoldKey = 8,
}

public enum RecordingStopReason
{
    User = 0,
    Limit = 1,
    Emergency = 2,
    Error = 3,
}

public enum RecordedInputKind
{
    KeyDown = 0,
    KeyUp = 1,
    MouseButtonDown = 2,
    MouseButtonUp = 3,
    MouseWheel = 4,
}

public enum ValidationSeverity
{
    Error = 0,
    Warning = 1,
}
