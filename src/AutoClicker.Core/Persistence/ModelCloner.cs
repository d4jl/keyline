using AutoClicker.Core.Models;

namespace AutoClicker.Core.Persistence;

/// <summary>Defensive deep copies used for persistence so serialization never observes half-mutated models.</summary>
internal static class ModelCloner
{
    public static AppProfile CloneProfileWithMacros(AppProfile profile) => CloneProfile(profile, includeMacros: true);

    public static AppProfile CloneProfileWithoutMacros(AppProfile profile) => CloneProfile(profile, includeMacros: false);

    private static AppProfile CloneProfile(AppProfile profile, bool includeMacros)
    {
        var clone = new AppProfile
        {
            Id = profile.Id,
            Name = profile.Name,
            IsBuiltIn = profile.IsBuiltIn,
            Clicker = profile.Clicker?.Clone() ?? new ClickerConfig(),
            Macros = new List<MacroDefinition>(),
            StartStopClickerHotkey = profile.StartStopClickerHotkey,
            CapturePointHotkey = profile.CapturePointHotkey,
            RecordHotkey = profile.RecordHotkey,
            StopMacroHotkey = profile.StopMacroHotkey,
            PauseResumeHotkey = profile.PauseResumeHotkey,
            EmergencyStopHotkey = profile.EmergencyStopHotkey,
            UpdatedAt = profile.UpdatedAt,
        };

        if (includeMacros && profile.Macros is not null)
        {
            foreach (var macro in profile.Macros)
            {
                if (macro is not null)
                {
                    clone.Macros.Add(CloneMacro(macro));
                }
            }
        }

        return clone;
    }

    public static MacroDefinition CloneMacro(MacroDefinition macro)
    {
        var clone = new MacroDefinition
        {
            Id = macro.Id,
            Name = macro.Name,
            Description = macro.Description,
            Type = macro.Type,
            Actions = new List<MacroAction>(),
            HoldToRepeat = macro.HoldToRepeat?.Clone(),
            HoldKey = macro.HoldKey?.Clone(),
            Trigger = macro.Trigger,
            AdditionalTriggers = macro.AdditionalTriggers?.ToList() ?? new List<HotkeyBinding?>(),
            HoldToRun = macro.HoldToRun,
            PlaybackMode = macro.PlaybackMode,
            RepeatCount = macro.RepeatCount,
            LoopGapMs = macro.LoopGapMs,
            PlaybackSpeed = macro.PlaybackSpeed,
            CreatedAt = macro.CreatedAt,
            UpdatedAt = macro.UpdatedAt,
        };

        if (macro.Actions is not null)
        {
            foreach (var action in macro.Actions)
            {
                if (action is not null)
                {
                    clone.Actions.Add(action.Clone());
                }
            }
        }

        return clone;
    }
}
