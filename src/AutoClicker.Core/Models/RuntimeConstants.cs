namespace AutoClicker.Core.Models;

public static class RecordingLimits
{
    /// <summary>Default pre-roll is 0: recording starts immediately unless the user opts into a short pre-roll.</summary>
    public const int CountdownSeconds = 0;
    public const int MinPreRollSeconds = 0;
    public const int MaxPreRollSeconds = 5;
    public const int MaxEvents = 10_000;
    public const double MaxDurationMs = 30 * 60 * 1000;
}

public static class UiTiming
{
    public static readonly TimeSpan ToastDuration = TimeSpan.FromSeconds(3);
}

public static class HistoryLimits
{
    public const int MaxEntries = 10;

    /// <summary>Non-essential history is permanently deleted after this many days.</summary>
    public const int RetentionDays = 7;
}

public static class ClickerLimits
{
    public const double MinHoldMs = 0;
    public const double MaxHoldMs = 60_000;
    public const double MinMultiClickGapMs = 0;
    public const double MaxMultiClickGapMs = 5_000;
}

public static class MacroSpeedLimits
{
    public const double Min = 0.5;
    public const double Max = 2.0;
}

public static class MacroLimits
{
    public const int MaxNameLength = 80;
    public const int MaxActions = 10_000;
    public const double MaxActionDurationMs = 24 * 60 * 60 * 1000;
    public const double MinIntervalMs = 1;
    public const double MaxIntervalMs = 24 * 60 * 60 * 1000;
}
