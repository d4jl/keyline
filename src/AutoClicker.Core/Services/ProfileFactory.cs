using AutoClicker.Core.Models;

namespace AutoClicker.Core.Services;

/// <summary>Creates the built-in profiles and fresh user profiles. Implemented in AutoClicker.Core.</summary>
public static class ProfileFactory
{
    public const string DefaultProfileId = "default";

    /// <summary>Default profile: clicker hotkey F6, capture F5, record F7, stop macro F8, emergency Pause; no macros.</summary>
    public static AppProfile CreateDefault()
    {
        var now = DateTimeOffset.UtcNow;
        return new AppProfile
        {
            Id = DefaultProfileId,
            Name = "Default",
            IsBuiltIn = true,
            Clicker = new ClickerConfig(),
            Macros = new List<MacroDefinition>(),
            StartStopClickerHotkey = HotkeyDefaults.F6,
            CapturePointHotkey = HotkeyDefaults.F5,
            RecordHotkey = HotkeyDefaults.F7,
            StopMacroHotkey = HotkeyDefaults.F8,
            PauseResumeHotkey = HotkeyDefaults.F9,
            EmergencyStopHotkey = HotkeyDefaults.Pause,
            UpdatedAt = now,
        };
    }

    public static IReadOnlyList<AppProfile> CreateSeedProfiles() =>
        new List<AppProfile> { CreateDefault() };

    /// <summary>Creates a fresh non-built-in profile with a new id, default hotkeys, and no macros.</summary>
    public static AppProfile CreateNew(string name)
    {
        var now = DateTimeOffset.UtcNow;
        return new AppProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name,
            IsBuiltIn = false,
            Clicker = new ClickerConfig(),
            Macros = new List<MacroDefinition>(),
            StartStopClickerHotkey = HotkeyDefaults.F6,
            CapturePointHotkey = HotkeyDefaults.F5,
            RecordHotkey = HotkeyDefaults.F7,
            StopMacroHotkey = HotkeyDefaults.F8,
            PauseResumeHotkey = HotkeyDefaults.F9,
            EmergencyStopHotkey = HotkeyDefaults.Pause,
            UpdatedAt = now,
        };
    }
}
