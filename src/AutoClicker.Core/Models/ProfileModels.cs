namespace AutoClicker.Core.Models;

public sealed class AppProfile
{
    public string Id { get; set; } = "default";

    public string Name { get; set; } = "Default";

    public bool IsBuiltIn { get; set; }

    public ClickerConfig Clicker { get; set; } = new();

    public List<MacroDefinition> Macros { get; set; } = new();

    public HotkeyBinding? StartStopClickerHotkey { get; set; } = HotkeyDefaults.F6;

    public HotkeyBinding? CapturePointHotkey { get; set; } = HotkeyDefaults.F5;

    public HotkeyBinding? RecordHotkey { get; set; } = HotkeyDefaults.F7;

    public HotkeyBinding? StopMacroHotkey { get; set; } = HotkeyDefaults.F8;

    public HotkeyBinding? PauseResumeHotkey { get; set; }

    public HotkeyBinding? EmergencyStopHotkey { get; set; } = HotkeyDefaults.Pause;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public HotkeySettings ToHotkeySettings() => new()
    {
        StartStopClicker = StartStopClickerHotkey,
        CapturePoint = CapturePointHotkey,
        Record = RecordHotkey,
        StopMacro = StopMacroHotkey,
        PauseResume = PauseResumeHotkey,
        EmergencyStop = EmergencyStopHotkey,
    };

    public AppProfile Clone()
    {
        var clone = (AppProfile)MemberwiseClone();
        clone.Clicker = Clicker.Clone();
        clone.Macros = Macros.Select(m => m.Clone()).ToList();
        return clone;
    }
}

public sealed class AppSettings
{
    public string ActiveProfileId { get; set; } = "default";

    public ThemePreference Theme { get; set; } = ThemePreference.System;

    public bool UseTrayIcon { get; set; } = true;

    public bool MinimizeToTrayOnClose { get; set; } = true;

    public bool ShowMiniHud { get; set; }

    /// <summary>Mini HUD content toggles (persisted across restarts).</summary>
    public bool ShowHudCounter { get; set; } = true;

    public bool ShowHudTimer { get; set; }

    public bool ShowHudGraph { get; set; }

    public bool ShowHudBadge { get; set; } = true;

    /// <summary>Saved top-left position (device-independent pixels) of the mini HUD; null means use the default corner.</summary>
    public double? MiniHudLeft { get; set; }

    public double? MiniHudTop { get; set; }

    /// <summary>Whether the mini HUD is shown in its compact layout.</summary>
    public bool MiniHudCompact { get; set; }

    /// <summary>Optional pre-roll before recording starts, 0–5 seconds. 0 (default) starts recording immediately.</summary>
    public int RecordingPreRollSeconds { get; set; }

    /// <summary>Optional user accent colour override as #RRGGBB; null uses the active theme's accent.</summary>
    public string? AccentColorOverride { get; set; }

    public string? LastSelectedTab { get; set; }

    public string? LastSelectedMacroId { get; set; }

    /// <summary>App-level hotkey that cycles to the next profile; unbound by default.</summary>
    public HotkeyBinding? ProfileSwitchHotkey { get; set; }

    /// <summary>Newest-first recent automation runs, capped at <see cref="HistoryLimits.MaxEntries"/> and pruned after <see cref="HistoryLimits.RetentionDays"/> days.</summary>
    public List<RunHistoryEntry> RecentRuns { get; set; } = new();

    public AppSettings Clone()
    {
        var clone = (AppSettings)MemberwiseClone();
        clone.RecentRuns = RecentRuns.Select(r => r.Clone()).ToList();
        return clone;
    }
}

/// <summary>One finished clicker or macro run shown in the Workbench monitor history.</summary>
public sealed class RunHistoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;

    public DateTimeOffset EndedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>"Auto Clicker", "Macro", or "Hold-to-Repeat".</summary>
    public string Mode { get; set; } = "Auto Clicker";

    public string ProfileName { get; set; } = string.Empty;

    /// <summary>Macro name for macro and hold-to-repeat runs.</summary>
    public string? TargetName { get; set; }

    public long ClickCount { get; set; }

    public double DurationMs { get; set; }

    public double AverageCps { get; set; }

    public double PeakCps { get; set; }

    /// <summary>"Completed", "Stopped", or "Error".</summary>
    public string Outcome { get; set; } = "Completed";

    public RunHistoryEntry Clone() => (RunHistoryEntry)MemberwiseClone();
}
