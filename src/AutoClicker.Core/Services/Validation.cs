using AutoClicker.Core.Models;

namespace AutoClicker.Core.Services;

internal static class ValidationHelpers
{
    public const double MaxClickerIntervalMs = 86_400_000;
    public const int MaxRepeatCount = 1_000_000_000;
    public const int MaxMacroRepeatCount = 1_000_000;
    public const int MinVirtualKey = 1;
    public const int MaxVirtualKey = 254;
    public const int MinFixedCoordinate = -100_000;
    public const int MaxFixedCoordinate = 100_000;

    public static bool IsFiniteInRange(double value, double min, double max) =>
        double.IsFinite(value) && value >= min && value <= max;

    public static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id) && id.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_');
}

internal static class HotkeyValidation
{
    private const int KnownModifierFlags =
        (int)(HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift | HotkeyModifiers.Windows);

    /// <summary>
    /// Validates the shape of a single binding, adding issues using <paramref name="fieldPrefix"/> as the field key root.
    /// Returns true when the binding is shape-valid.
    /// </summary>
    public static bool ValidateShape(HotkeyBinding binding, string label, string fieldPrefix, List<ValidationIssue> issues)
    {
        var valid = true;

        if ((int)binding.Modifiers < 0 || ((int)binding.Modifiers & ~KnownModifierFlags) != 0)
        {
            issues.Add(new ValidationIssue(
                $"{fieldPrefix}.Modifiers",
                $"{label} hotkey uses unsupported modifier keys."));
            valid = false;
        }

        if (!Enum.IsDefined(binding.Kind))
        {
            issues.Add(new ValidationIssue(
                $"{fieldPrefix}.Kind",
                $"{label} hotkey has an unknown input type. Choose a keyboard key or a mouse button."));
            return false;
        }

        if (binding.Kind == HotkeyKind.Key)
        {
            if (binding.Code < ValidationHelpers.MinVirtualKey || binding.Code > ValidationHelpers.MaxVirtualKey)
            {
                issues.Add(new ValidationIssue(
                    $"{fieldPrefix}.Code",
                    $"{label} hotkey must use a valid keyboard key, not modifiers alone."));
                valid = false;
            }
        }
        else
        {
            if (!Enum.IsDefined(typeof(MouseButtonKind), binding.Code))
            {
                issues.Add(new ValidationIssue(
                    $"{fieldPrefix}.Code",
                    $"{label} hotkey must use a supported mouse button."));
                valid = false;
            }
        }

        return valid;
    }

    public static string FormatBinding(HotkeyBinding binding)
    {
        var parts = new List<string>(5);
        var modifiers = (int)binding.Modifiers;
        if ((modifiers & (int)HotkeyModifiers.Control) != 0) parts.Add("Ctrl");
        if ((modifiers & (int)HotkeyModifiers.Alt) != 0) parts.Add("Alt");
        if ((modifiers & (int)HotkeyModifiers.Shift) != 0) parts.Add("Shift");
        if ((modifiers & (int)HotkeyModifiers.Windows) != 0) parts.Add("Win");
        int unknownModifiers = modifiers & ~KnownModifierFlags;
        if (unknownModifiers != 0) parts.Add($"Mods 0x{unknownModifiers:X}");

        parts.Add(binding.Kind switch
        {
            HotkeyKind.Key => FormatKey(binding.Code),
            HotkeyKind.MouseButton => FormatMouseButton(binding.Code),
            _ => $"Input {binding.Code}",
        });

        return string.Join("+", parts);
    }

    private static string FormatKey(int virtualKey)
    {
        if (virtualKey >= 0x70 && virtualKey <= 0x87) return $"F{virtualKey - 0x70 + 1}";
        if (virtualKey >= 0x41 && virtualKey <= 0x5A) return ((char)virtualKey).ToString();
        if (virtualKey >= 0x30 && virtualKey <= 0x39) return ((char)virtualKey).ToString();
        if (virtualKey >= 0x60 && virtualKey <= 0x69) return $"Num {virtualKey - 0x60}";

        return virtualKey switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x13 => "Pause",
            0x14 => "Caps Lock",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "Page Up",
            0x22 => "Page Down",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0x2C => "Print Screen",
            0x2D => "Insert",
            0x2E => "Delete",
            0x5B or 0x5C => "Win",
            0x90 => "Num Lock",
            0x91 => "Scroll Lock",
            0xA0 => "Left Shift",
            0xA1 => "Right Shift",
            0xA2 => "Left Ctrl",
            0xA3 => "Right Ctrl",
            0xA4 => "Left Alt",
            0xA5 => "Right Alt",
            _ => $"VK 0x{virtualKey:X2}",
        };
    }

    private static string FormatMouseButton(int code) =>
        Enum.IsDefined(typeof(MouseButtonKind), code)
            ? $"Mouse {Enum.GetName(typeof(MouseButtonKind), code)}"
            : $"Mouse {code}";
}

public static class ClickerConfigValidator
{
    public static ValidationResult Validate(ClickerConfig config)
    {
        var issues = new List<ValidationIssue>();
        if (config is null)
        {
            issues.Add(new ValidationIssue("Clicker", "Clicker settings are missing."));
            return new ValidationResult(issues);
        }

        if (!Enum.IsDefined(config.TargetKind))
            issues.Add(new ValidationIssue("TargetKind", "Choose a supported clicker target (mouse button or key)."));

        if (!Enum.IsDefined(config.MouseButton))
            issues.Add(new ValidationIssue("MouseButton", "Choose a supported mouse button (left, right, middle, X1, or X2)."));

        if (config.TargetKind == ClickerTargetKind.Key)
        {
            if (config.KeyCode < ValidationHelpers.MinVirtualKey || config.KeyCode > ValidationHelpers.MaxVirtualKey)
            {
                issues.Add(new ValidationIssue("KeyCode", "Key presser key code must be between 1 and 254."));
            }

            if (config.KeyScanCode < 0)
            {
                issues.Add(new ValidationIssue("KeyScanCode", "Key presser scan code cannot be negative."));
            }
        }

        if (!Enum.IsDefined(config.ClickType))
            issues.Add(new ValidationIssue("ClickType", "Choose a supported click type (single, double, or triple)."));

        if (!Enum.IsDefined(config.RepeatMode))
            issues.Add(new ValidationIssue("RepeatMode", "Choose a supported repeat mode."));

        if (!Enum.IsDefined(config.PositionMode))
            issues.Add(new ValidationIssue("PositionMode", "Choose a supported position mode."));

        if (!Enum.IsDefined(config.ActivationMode))
            issues.Add(new ValidationIssue("ActivationMode", "Choose a supported activation mode (toggle or hold)."));

        if (!ValidationHelpers.IsFiniteInRange(config.IntervalMs, 1, ValidationHelpers.MaxClickerIntervalMs))
        {
            issues.Add(new ValidationIssue(
                "IntervalMs",
                "Click interval must be between 1 ms and 24 hours (86,400,000 ms)."));
        }
        else if (config.IntervalMs < 20)
        {
            issues.Add(new ValidationIssue(
                "IntervalMs",
                "Intervals below 20 ms use best-effort timing and may not be accurate.",
                ValidationSeverity.Warning));
        }

        if (config.RepeatMode == RepeatMode.FixedCount &&
            (config.RepeatCount < 1 || config.RepeatCount > ValidationHelpers.MaxRepeatCount))
        {
            issues.Add(new ValidationIssue(
                "RepeatCount",
                "Click count must be between 1 and 1,000,000,000."));
        }

        if (config.RepeatMode == RepeatMode.FixedDuration &&
            !ValidationHelpers.IsFiniteInRange(config.RepeatDurationSeconds, 0.001, 86_400))
        {
            issues.Add(new ValidationIssue(
                "RepeatDurationSeconds",
                "Repeat duration must be between 0.001 and 86,400 seconds (24 hours)."));
        }

        if (config.StartDelaySeconds < 0 || config.StartDelaySeconds > 3600)
        {
            issues.Add(new ValidationIssue(
                "StartDelaySeconds",
                "Start delay must be between 0 and 3600 seconds."));
        }

        if (!ValidationHelpers.IsFiniteInRange(config.MultiClickGapMs, ClickerLimits.MinMultiClickGapMs, ClickerLimits.MaxMultiClickGapMs))
        {
            issues.Add(new ValidationIssue(
                "MultiClickGapMs",
                $"Gap between multi-clicks must be between {ClickerLimits.MinMultiClickGapMs:0} and {ClickerLimits.MaxMultiClickGapMs:0} ms."));
        }

        if (!ValidationHelpers.IsFiniteInRange(config.HoldMs, ClickerLimits.MinHoldMs, ClickerLimits.MaxHoldMs))
        {
            issues.Add(new ValidationIssue(
                "HoldMs",
                $"Click hold duration must be between {ClickerLimits.MinHoldMs:0} and {ClickerLimits.MaxHoldMs:N0} ms (0 means an instant tap)."));
        }

        if (config.PositionMode == PositionMode.FixedPoint && config.TargetKind == ClickerTargetKind.MouseButton)
        {
            if (!config.HasFixedPoint)
            {
                issues.Add(new ValidationIssue(
                    "HasFixedPoint",
                    "Capture and enable a fixed point before using Fixed Point mode."));
            }

            if (config.FixedX < ValidationHelpers.MinFixedCoordinate || config.FixedX > ValidationHelpers.MaxFixedCoordinate)
            {
                issues.Add(new ValidationIssue(
                    "FixedX",
                    "Fixed point X must be between -100,000 and 100,000."));
            }

            if (config.FixedY < ValidationHelpers.MinFixedCoordinate || config.FixedY > ValidationHelpers.MaxFixedCoordinate)
            {
                issues.Add(new ValidationIssue(
                    "FixedY",
                    "Fixed point Y must be between -100,000 and 100,000."));
            }
        }

        return new ValidationResult(issues);
    }
}

public static class MacroValidator
{
    public static ValidationResult Validate(MacroDefinition macro) => ValidateCore(macro, validateTrigger: true);

    /// <summary>Validates everything except macro trigger shape (used by ProfileValidator, which reports triggers via hotkey validation).</summary>
    internal static ValidationResult ValidateCore(MacroDefinition macro, bool validateTrigger)
    {
        var issues = new List<ValidationIssue>();
        if (macro is null)
        {
            issues.Add(new ValidationIssue("Macro", "Macro data is missing."));
            return new ValidationResult(issues);
        }

        ValidateName(macro, issues);

        if (!Enum.IsDefined(macro.Type))
            issues.Add(new ValidationIssue("Type", "Choose a supported macro type (recorded, hold-to-repeat, or hold key)."));

        if (!Enum.IsDefined(macro.PlaybackMode))
            issues.Add(new ValidationIssue("PlaybackMode", "Choose a supported playback mode (once, repeat count, or loop until stopped)."));

        if (!ValidationHelpers.IsFiniteInRange(macro.PlaybackSpeed, MacroSpeedLimits.Min, MacroSpeedLimits.Max))
        {
            issues.Add(new ValidationIssue(
                "PlaybackSpeed",
                $"Playback speed must be between {MacroSpeedLimits.Min:0.0}x and {MacroSpeedLimits.Max:0.0}x."));
        }

        if (macro.Type == MacroType.Recorded)
        {
            ValidateRecorded(macro, issues);
        }
        else if (macro.Type == MacroType.HoldToRepeat)
        {
            ValidateHoldToRepeat(macro, issues);
        }
        else if (macro.Type == MacroType.HoldKey)
        {
            ValidateHoldKey(macro, issues);
        }

        if (validateTrigger)
        {
            if (macro.Trigger is not null)
            {
                HotkeyValidation.ValidateShape(macro.Trigger, "Macro trigger", "Trigger", issues);
            }

            if (macro.AdditionalTriggers is not null)
            {
                for (var i = 0; i < macro.AdditionalTriggers.Count; i++)
                {
                    var binding = macro.AdditionalTriggers[i];
                    if (binding is null)
                    {
                        continue;
                    }

                    HotkeyValidation.ValidateShape(binding, $"Macro trigger {i + 2}", $"AdditionalTriggers[{i}]", issues);
                }
            }
        }

        return new ValidationResult(issues);
    }

    internal static void ValidateName(MacroDefinition macro, List<ValidationIssue> issues)
    {
        var name = macro.Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            issues.Add(new ValidationIssue("Name", "Macro name is required."));
            return;
        }

        if (name != name.Trim())
            issues.Add(new ValidationIssue("Name", "Macro name must not start or end with spaces."));

        if (name.Length > MacroLimits.MaxNameLength)
        {
            issues.Add(new ValidationIssue(
                "Name",
                $"Macro name must be {MacroLimits.MaxNameLength} characters or fewer."));
        }
    }

    private static void ValidateRecorded(MacroDefinition macro, List<ValidationIssue> issues)
    {
        var actions = macro.Actions;
        if (actions is null)
        {
            issues.Add(new ValidationIssue("Actions", "A recorded macro must contain at least one action."));
        }
        else if (actions.Count == 0)
        {
            issues.Add(new ValidationIssue("Actions", "A recorded macro must contain at least one action."));
        }
        else if (actions.Count > MacroLimits.MaxActions)
        {
            issues.Add(new ValidationIssue(
                "Actions",
                $"A recorded macro can contain at most {MacroLimits.MaxActions:N0} actions."));
        }

        if (!ValidationHelpers.IsFiniteInRange(macro.LoopGapMs, 0, MacroLimits.MaxActionDurationMs))
        {
            issues.Add(new ValidationIssue(
                "LoopGapMs",
                "Loop gap must be between 0 and 86,400,000 ms (24 hours)."));
        }

        if (macro.PlaybackMode == MacroPlaybackMode.RepeatCount &&
            (macro.RepeatCount < 1 || macro.RepeatCount > ValidationHelpers.MaxMacroRepeatCount))
        {
            issues.Add(new ValidationIssue(
                "RepeatCount",
                "Repeat count must be between 1 and 1,000,000."));
        }

        if (macro.PlaybackMode == MacroPlaybackMode.LoopUntilStopped && actions is not null)
        {
            double total = 0;
            bool allFinite = true;
            foreach (var action in actions)
            {
                if (action is null) continue;
                double duration = action.ExecutionDurationMs;
                if (!double.IsFinite(duration))
                {
                    allFinite = false;
                    break;
                }
                total += duration;
            }

            if (allFinite)
            {
                if (!double.IsFinite(macro.LoopGapMs))
                {
                    allFinite = false;
                }
                else
                {
                    total += Math.Max(0, macro.LoopGapMs);
                }
            }

            if (allFinite && !(total > 0))
            {
                issues.Add(new ValidationIssue(
                    "PlaybackMode",
                    "A looped macro must have a total duration greater than 0 ms."));
            }
        }

        if (actions is not null)
        {
            for (var i = 0; i < actions.Count; i++)
            {
                ValidateAction(actions[i], i, issues);
            }

            ValidateActionStream(actions, issues);
        }
    }

    private static void ValidateActionStream(List<MacroAction> actions, List<ValidationIssue> issues)
    {
        var heldKeys = new HashSet<int>();
        var heldMouse = new HashSet<int>();

        for (var i = 0; i < actions.Count; i++)
        {
            var action = actions[i];
            if (action is null)
            {
                continue;
            }

            var prefix = $"Actions[{i}]";
            switch (action.Type)
            {
                case MacroActionType.KeyPress:
                    if (heldKeys.Contains(action.Code))
                    {
                        issues.Add(new ValidationIssue(
                            $"{prefix}.Code",
                            $"Action {i + 1}: key is already held down by an earlier action; use key up first."));
                    }
                    break;

                case MacroActionType.MouseButtonPress:
                    if (heldMouse.Contains(action.Code))
                    {
                        issues.Add(new ValidationIssue(
                            $"{prefix}.Code",
                            $"Action {i + 1}: mouse button is already held down by an earlier action; use mouse button up first."));
                    }
                    break;

                case MacroActionType.KeyDown:
                    if (!heldKeys.Add(action.Code))
                    {
                        issues.Add(new ValidationIssue(
                            $"{prefix}.Code",
                            $"Action {i + 1}: key is already held down by an earlier action."));
                    }
                    break;

                case MacroActionType.KeyUp:
                    if (!heldKeys.Remove(action.Code))
                    {
                        issues.Add(new ValidationIssue(
                            $"{prefix}.Code",
                            $"Action {i + 1}: key up has no matching earlier key down."));
                    }
                    break;

                case MacroActionType.MouseButtonDown:
                    if (!heldMouse.Add(action.Code))
                    {
                        issues.Add(new ValidationIssue(
                            $"{prefix}.Code",
                            $"Action {i + 1}: mouse button is already held down by an earlier action."));
                    }
                    break;

                case MacroActionType.MouseButtonUp:
                    if (!heldMouse.Remove(action.Code))
                    {
                        issues.Add(new ValidationIssue(
                            $"{prefix}.Code",
                            $"Action {i + 1}: mouse button up has no matching earlier mouse button down."));
                    }
                    break;
            }
        }

        if (heldKeys.Count > 0)
        {
            issues.Add(new ValidationIssue(
                "Actions",
                "Every key-down action must have a matching key-up action."));
        }

        if (heldMouse.Count > 0)
        {
            issues.Add(new ValidationIssue(
                "Actions",
                "Every mouse-button-down action must have a matching mouse-button-up action."));
        }
    }

    private static void ValidateAction(MacroAction? action, int index, List<ValidationIssue> issues)
    {
        var prefix = $"Actions[{index}]";
        var label = $"Action {index + 1}";

        if (action is null)
        {
            issues.Add(new ValidationIssue($"{prefix}.Type", $"{label} is missing."));
            return;
        }

        if (!Enum.IsDefined(action.Type))
        {
            issues.Add(new ValidationIssue($"{prefix}.Type", $"{label} has an unknown action type."));
        }

        if (action.Type == MacroActionType.Wait)
        {
            if (!ValidationHelpers.IsFiniteInRange(action.DelayBeforeMs, 1, MacroLimits.MaxActionDurationMs))
            {
                issues.Add(new ValidationIssue(
                    $"{prefix}.DelayBeforeMs",
                    $"{label}: wait duration must be between 1 and 86,400,000 ms."));
            }
        }
        else
        {
            if (!ValidationHelpers.IsFiniteInRange(action.DelayBeforeMs, 0, MacroLimits.MaxActionDurationMs))
            {
                issues.Add(new ValidationIssue(
                    $"{prefix}.DelayBeforeMs",
                    $"{label}: delay before action must be between 0 and 86,400,000 ms."));
            }
        }

        switch (action.Type)
        {
            case MacroActionType.KeyPress:
                ValidateKeyFields(action, prefix, label, issues);
                ValidateHold(action, prefix, label, issues);
                break;

            case MacroActionType.KeyDown:
            case MacroActionType.KeyUp:
                ValidateKeyFields(action, prefix, label, issues);
                break;

            case MacroActionType.MouseButtonPress:
                if (!Enum.IsDefined(typeof(MouseButtonKind), action.Code))
                {
                    issues.Add(new ValidationIssue(
                        $"{prefix}.Code",
                        $"{label}: choose a supported mouse button."));
                }

                ValidateHold(action, prefix, label, issues);
                if (action.HasFixedPoint)
                {
                    if (action.FixedX < ValidationHelpers.MinFixedCoordinate || action.FixedX > ValidationHelpers.MaxFixedCoordinate)
                    {
                        issues.Add(new ValidationIssue(
                            $"{prefix}.FixedX",
                            $"{label}: fixed point X must be between -100,000 and 100,000."));
                    }

                    if (action.FixedY < ValidationHelpers.MinFixedCoordinate || action.FixedY > ValidationHelpers.MaxFixedCoordinate)
                    {
                        issues.Add(new ValidationIssue(
                            $"{prefix}.FixedY",
                            $"{label}: fixed point Y must be between -100,000 and 100,000."));
                    }
                }
                break;

            case MacroActionType.MouseButtonDown:
            case MacroActionType.MouseButtonUp:
                if (!Enum.IsDefined(typeof(MouseButtonKind), action.Code))
                {
                    issues.Add(new ValidationIssue(
                        $"{prefix}.Code",
                        $"{label}: choose a supported mouse button."));
                }
                break;

            case MacroActionType.MouseWheel:
                if (action.WheelDelta == 0)
                {
                    issues.Add(new ValidationIssue(
                        $"{prefix}.WheelDelta",
                        $"{label}: mouse wheel delta cannot be zero."));
                }
                break;

            case MacroActionType.Wait:
                // HoldMs is intentionally ignored for Wait actions.
                break;
        }
    }

    private static void ValidateKeyFields(MacroAction action, string prefix, string label, List<ValidationIssue> issues)
    {
        if (action.Code < ValidationHelpers.MinVirtualKey || action.Code > ValidationHelpers.MaxVirtualKey)
        {
            issues.Add(new ValidationIssue(
                $"{prefix}.Code",
                $"{label}: key code must be between 1 and 254."));
        }

        if (action.ScanCode < 0)
        {
            issues.Add(new ValidationIssue(
                $"{prefix}.ScanCode",
                $"{label}: scan code cannot be negative."));
        }
    }

    private static void ValidateHold(MacroAction action, string prefix, string label, List<ValidationIssue> issues)
    {
        if (!ValidationHelpers.IsFiniteInRange(action.HoldMs, 1, MacroLimits.MaxActionDurationMs))
        {
            issues.Add(new ValidationIssue(
                $"{prefix}.HoldMs",
                $"{label}: hold duration must be between 1 and 86,400,000 ms."));
        }
    }

    private static void ValidateHoldToRepeat(MacroDefinition macro, List<ValidationIssue> issues)
    {
        var config = macro.HoldToRepeat;
        if (config is null)
        {
            issues.Add(new ValidationIssue(
                "HoldToRepeat",
                "Hold-to-Repeat settings are missing."));
            return;
        }

        if (!Enum.IsDefined(config.TargetKind))
        {
            issues.Add(new ValidationIssue(
                "HoldToRepeat.TargetKind",
                "Hold-to-Repeat target type must be a key or a mouse button."));
        }
        else if (config.TargetKind == InputTargetKind.Key)
        {
            if (config.Code < ValidationHelpers.MinVirtualKey || config.Code > ValidationHelpers.MaxVirtualKey)
            {
                issues.Add(new ValidationIssue(
                    "HoldToRepeat.Code",
                    "Hold-to-Repeat key code must be between 1 and 254."));
            }

            if (config.ScanCode < 0)
            {
                issues.Add(new ValidationIssue(
                    "HoldToRepeat.ScanCode",
                    "Hold-to-Repeat scan code cannot be negative."));
            }
        }
        else if (config.TargetKind == InputTargetKind.MouseButton)
        {
            if (!Enum.IsDefined(typeof(MouseButtonKind), config.Code))
            {
                issues.Add(new ValidationIssue(
                    "HoldToRepeat.Code",
                    "Hold-to-Repeat must target a supported mouse button."));
            }
        }

        if (!ValidationHelpers.IsFiniteInRange(config.IntervalMs, MacroLimits.MinIntervalMs, MacroLimits.MaxIntervalMs))
        {
            issues.Add(new ValidationIssue(
                "HoldToRepeat.IntervalMs",
                "Hold-to-Repeat interval must be between 1 and 86,400,000 ms."));
        }

        if (!double.IsFinite(config.HoldMs) || config.HoldMs < 1)
        {
            issues.Add(new ValidationIssue(
                "HoldToRepeat.HoldMs",
                "Hold-to-Repeat hold duration must be at least 1 ms."));
        }
        else if (double.IsFinite(config.IntervalMs) && config.HoldMs >= config.IntervalMs)
        {
            issues.Add(new ValidationIssue(
                "HoldToRepeat.HoldMs",
                "Hold-to-Repeat hold duration must be less than the repeat interval."));
        }
    }

    private static void ValidateHoldKey(MacroDefinition macro, List<ValidationIssue> issues)
    {
        var config = macro.HoldKey;
        if (config is null)
        {
            issues.Add(new ValidationIssue(
                "HoldKey",
                "Hold Key settings are missing."));
            return;
        }

        if (!Enum.IsDefined(config.TargetKind))
        {
            issues.Add(new ValidationIssue(
                "HoldKey.TargetKind",
                "Hold Key target type must be a key or a mouse button."));
        }
        else if (config.TargetKind == InputTargetKind.Key)
        {
            if (config.Code < ValidationHelpers.MinVirtualKey || config.Code > ValidationHelpers.MaxVirtualKey)
            {
                issues.Add(new ValidationIssue(
                    "HoldKey.Code",
                    "Hold Key key code must be between 1 and 254."));
            }

            if (config.ScanCode < 0)
            {
                issues.Add(new ValidationIssue(
                    "HoldKey.ScanCode",
                    "Hold Key scan code cannot be negative."));
            }
        }
        else if (config.TargetKind == InputTargetKind.MouseButton)
        {
            if (!Enum.IsDefined(typeof(MouseButtonKind), config.Code))
            {
                issues.Add(new ValidationIssue(
                    "HoldKey.Code",
                    "Hold Key must target a supported mouse button."));
            }
        }
    }
}

public static class ProfileValidator
{
    /// <summary>Validates profile name, clicker config, every macro, and hotkey conflicts.</summary>
    public static ValidationResult Validate(AppProfile profile)
    {
        var issues = new List<ValidationIssue>();
        if (profile is null)
        {
            issues.Add(new ValidationIssue("Profile", "Profile data is missing."));
            return new ValidationResult(issues);
        }

        if (string.IsNullOrWhiteSpace(profile.Id))
        {
            issues.Add(new ValidationIssue("Id", "Profile ID is required."));
        }
        else if (!ValidationHelpers.IsValidId(profile.Id))
        {
            issues.Add(new ValidationIssue(
                "Id",
                "Profile ID may contain only letters, digits, '-' and '_'."));
        }

        ValidateProfileName(profile, issues);

        if (profile.Clicker is null)
        {
            issues.Add(new ValidationIssue("Clicker", "Clicker settings are missing."));
        }
        else
        {
            foreach (var issue in ClickerConfigValidator.Validate(profile.Clicker).Issues)
            {
                issues.Add(new ValidationIssue($"Clicker.{issue.Field}", issue.Message, issue.Severity));
            }
        }

        if (profile.Macros is null)
        {
            issues.Add(new ValidationIssue("Macros", "The macro list is missing."));
        }
        else
        {
            var seenIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < profile.Macros.Count; i++)
            {
                var macro = profile.Macros[i];
                var prefix = $"Macros[{i}]";
                if (macro is null)
                {
                    issues.Add(new ValidationIssue(prefix, $"Macro {i + 1} is missing."));
                    continue;
                }

                foreach (var issue in MacroValidator.ValidateCore(macro, validateTrigger: false).Issues)
                {
                    issues.Add(new ValidationIssue($"{prefix}.{issue.Field}", issue.Message, issue.Severity));
                }

                var id = macro.Id ?? string.Empty;
                if (seenIds.TryGetValue(id, out var firstIndex))
                {
                    issues.Add(new ValidationIssue(
                        $"{prefix}.Id",
                        $"Macro ID '{id}' is used by more than one macro (macros {firstIndex + 1} and {i + 1})."));
                }
                else
                {
                    seenIds[id] = i;
                }
            }
        }

        issues.AddRange(ValidateHotkeys(profile).Issues);
        return new ValidationResult(issues);
    }

    internal static void ValidateProfileName(AppProfile profile, List<ValidationIssue> issues)
    {
        var name = profile.Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            issues.Add(new ValidationIssue("Name", "Profile name is required."));
            return;
        }

        if (name != name.Trim())
            issues.Add(new ValidationIssue("Name", "Profile name must not start or end with spaces."));

        if (name.Length > MacroLimits.MaxNameLength)
        {
            issues.Add(new ValidationIssue(
                "Name",
                $"Profile name must be {MacroLimits.MaxNameLength} characters or fewer."));
        }
    }

    /// <summary>Checks binding shapes, duplicate bindings, and conflicts across global actions and macro triggers.</summary>
    public static ValidationResult ValidateHotkeys(
        AppProfile profile,
        HotkeyBinding? appHotkey = null,
        string appHotkeyLabel = "Next profile",
        string appHotkeyField = "ProfileSwitchHotkey")
    {
        var issues = new List<ValidationIssue>();
        if (profile is null)
        {
            issues.Add(new ValidationIssue("Profile", "Profile data is missing."));
            return new ValidationResult(issues);
        }

        var entries = new List<(string Label, HotkeyBinding Binding, string Field)>();
        AddEntry(entries, "Start/Stop Auto Clicker", profile.StartStopClickerHotkey, "StartStopClickerHotkey");
        AddEntry(entries, "Capture Point", profile.CapturePointHotkey, "CapturePointHotkey");
        AddEntry(entries, "Record Macro", profile.RecordHotkey, "RecordHotkey");
        AddEntry(entries, "Stop Macro", profile.StopMacroHotkey, "StopMacroHotkey");
        AddEntry(entries, "Pause/Resume", profile.PauseResumeHotkey, "PauseResumeHotkey");
        AddEntry(entries, "Emergency Stop", profile.EmergencyStopHotkey, "EmergencyStopHotkey");
        AddEntry(entries, appHotkeyLabel, appHotkey, appHotkeyField);

        if (profile.Macros is not null)
        {
            for (var i = 0; i < profile.Macros.Count; i++)
            {
                var macro = profile.Macros[i];
                if (macro is null) continue;
                var label = $"Macro '{macro.Name}'";
                if (macro.Trigger is not null)
                {
                    entries.Add((label, macro.Trigger, $"Macros[{i}].Trigger"));
                }

                if (macro.AdditionalTriggers is not null)
                {
                    for (var j = 0; j < macro.AdditionalTriggers.Count; j++)
                    {
                        var trigger = macro.AdditionalTriggers[j];
                        if (trigger is null) continue;
                        entries.Add(($"{label} trigger {j + 2}", trigger, $"Macros[{i}].AdditionalTriggers[{j}]"));
                    }
                }
            }
        }

        if (profile.EmergencyStopHotkey is null)
        {
            issues.Add(new ValidationIssue(
                "EmergencyStopHotkey",
                "Emergency Stop hotkey is required so you can always stop automation."));
        }

        var validEntries = new List<(string Label, HotkeyBinding Binding, string Field)>();
        foreach (var entry in entries)
        {
            if (HotkeyValidation.ValidateShape(entry.Binding, entry.Label, entry.Field, issues))
            {
                validEntries.Add(entry);
            }
        }

        for (var i = 0; i < validEntries.Count; i++)
        {
            for (var j = i + 1; j < validEntries.Count; j++)
            {
                if (validEntries[i].Binding == validEntries[j].Binding)
                {
                    issues.Add(new ValidationIssue(
                        validEntries[j].Field,
                        $"Hotkey {HotkeyValidation.FormatBinding(validEntries[j].Binding)} is assigned to both {validEntries[i].Label} and {validEntries[j].Label}."));
                }
            }
        }

        return new ValidationResult(issues);
    }

    private static void AddEntry(
        List<(string Label, HotkeyBinding Binding, string Field)> entries,
        string label,
        HotkeyBinding? binding,
        string field)
    {
        if (binding is not null)
        {
            entries.Add((label, binding, field));
        }
    }
}

public static class MacroRecordingBuilder
{
    /// <summary>
    /// Live variant of <see cref="Build"/>: same grouping rules, but presses still held at <paramref name="nowMs"/>
    /// are closed at max(nowMs, latest event time) so the in-progress hold duration is visible in the recording preview.
    /// </summary>
    public static List<MacroAction> BuildLive(IReadOnlyList<RecordedInput> events, double nowMs) =>
        BuildCore(events, liveNowMs: nowMs);

    private sealed class PendingPress
    {
        public PendingPress(bool isMouse, int code, int scanCode, double downTime, int sequence)
        {
            IsMouse = isMouse;
            Code = code;
            ScanCode = scanCode;
            DownTime = downTime;
            Sequence = sequence;
        }

        public bool IsMouse { get; }

        public int Code { get; }

        public int ScanCode { get; }

        public double DownTime { get; }

        public int Sequence { get; }
    }

    /// <summary>
    /// Converts raw physical input events into grouped, sequential macro actions.
    /// Key/button pairs become press actions with DelayBeforeMs and HoldMs; wheel events are preserved;
    /// down events without a matching up are closed at the latest event time. Timestamps are milliseconds from recording start.
    /// </summary>
    public static List<MacroAction> Build(IReadOnlyList<RecordedInput> events) =>
        BuildCore(events, liveNowMs: null);

    private static List<MacroAction> BuildCore(IReadOnlyList<RecordedInput> events, double? liveNowMs)
    {
        var actions = new List<MacroAction>();
        if (events is null || events.Count == 0) return actions;

        var normalized = new List<(RecordedInput Input, double Time)>(events.Count);
        foreach (var input in events)
        {
            if (input is null) continue;
            double time = double.IsFinite(input.TimestampMs) ? Math.Max(0, input.TimestampMs) : 0;
            normalized.Add((input, time));
        }

        // OrderBy is a stable sort, so events with equal timestamps keep their captured order.
        var ordered = normalized.OrderBy(e => e.Time).ToList();

        if (HasOverlappingPresses(ordered, liveNowMs))
        {
            return BuildOverlapping(ordered, liveNowMs);
        }

        var keyDowns = new Dictionary<int, PendingPress>();
        var mouseDowns = new Dictionary<int, PendingPress>();
        var sequence = 0;
        var cursorEndMs = 0.0;
        var latestEventTime = 0.0;

        foreach (var (input, time) in ordered)
        {
            latestEventTime = Math.Max(latestEventTime, time);

            switch (input.Kind)
            {
                case RecordedInputKind.KeyDown:
                    if (!keyDowns.ContainsKey(input.Code))
                    {
                        keyDowns[input.Code] = new PendingPress(false, input.Code, input.ScanCode, time, sequence++);
                    }
                    break;

                case RecordedInputKind.KeyUp:
                    if (keyDowns.Remove(input.Code, out var keyDown))
                    {
                        EmitPress(actions, keyDown, time, ref cursorEndMs);
                    }
                    break;

                case RecordedInputKind.MouseButtonDown:
                    if (!mouseDowns.ContainsKey(input.Code))
                    {
                        mouseDowns[input.Code] = new PendingPress(true, input.Code, input.ScanCode, time, sequence++);
                    }
                    break;

                case RecordedInputKind.MouseButtonUp:
                    if (mouseDowns.Remove(input.Code, out var mouseDown))
                    {
                        EmitPress(actions, mouseDown, time, ref cursorEndMs);
                    }
                    break;

                case RecordedInputKind.MouseWheel:
                    actions.Add(MacroAction.WheelAction(
                        input.WheelDelta,
                        delayBeforeMs: Math.Max(0, time - cursorEndMs)));
                    cursorEndMs = Math.Max(cursorEndMs, time);
                    break;
            }
        }

        // Close any keys or buttons still held at the snapshot/recording end, in order of their down timestamps.
        // For a live snapshot this is max(nowMs, latestEventTime), so nowMs earlier than the latest event is clamped.
        var closeAt = latestEventTime;
        if (liveNowMs is double now && double.IsFinite(now) && now > closeAt)
        {
            closeAt = now;
        }

        var stillDown = keyDowns.Values
            .Concat(mouseDowns.Values)
            .OrderBy(p => p.DownTime)
            .ThenBy(p => p.Sequence);

        foreach (var pending in stillDown)
        {
            EmitPress(actions, pending, closeAt, ref cursorEndMs);
        }

        return actions;
    }

    private static bool HasOverlappingPresses(List<(RecordedInput Input, double Time)> ordered, double? liveNowMs)
    {
        var keyDowns = new Dictionary<int, double>();
        var mouseDowns = new Dictionary<int, double>();
        var intervals = new List<(double Start, double End)>();
        var latestEventTime = 0.0;

        foreach (var (input, time) in ordered)
        {
            latestEventTime = Math.Max(latestEventTime, time);
            switch (input.Kind)
            {
                case RecordedInputKind.KeyDown:
                    if (!keyDowns.ContainsKey(input.Code))
                    {
                        keyDowns[input.Code] = time;
                    }
                    break;

                case RecordedInputKind.KeyUp:
                    if (keyDowns.Remove(input.Code, out var keyStart))
                    {
                        intervals.Add((keyStart, Math.Max(time, keyStart)));
                    }
                    break;

                case RecordedInputKind.MouseButtonDown:
                    if (!mouseDowns.ContainsKey(input.Code))
                    {
                        mouseDowns[input.Code] = time;
                    }
                    break;

                case RecordedInputKind.MouseButtonUp:
                    if (mouseDowns.Remove(input.Code, out var mouseStart))
                    {
                        intervals.Add((mouseStart, Math.Max(time, mouseStart)));
                    }
                    break;
            }
        }

        var closeAt = latestEventTime;
        if (liveNowMs is double now && double.IsFinite(now) && now > closeAt)
        {
            closeAt = now;
        }

        foreach (var start in keyDowns.Values.Concat(mouseDowns.Values))
        {
            intervals.Add((start, Math.Max(closeAt, start)));
        }

        intervals.Sort((a, b) => a.Start.CompareTo(b.Start));
        var maxEnd = double.NegativeInfinity;
        foreach (var interval in intervals)
        {
            if (interval.Start < maxEnd)
            {
                return true;
            }

            if (interval.End > maxEnd)
            {
                maxEnd = interval.End;
            }
        }

        return false;
    }

    private static List<MacroAction> BuildOverlapping(List<(RecordedInput Input, double Time)> ordered, double? liveNowMs)
    {
        var actions = new List<MacroAction>();
        var heldKeys = new Dictionary<int, PendingPress>();
        var heldMouse = new Dictionary<int, PendingPress>();
        var latestEventTime = 0.0;
        var cursorEndMs = 0.0;
        var sequence = 0;

        foreach (var (input, time) in ordered)
        {
            latestEventTime = Math.Max(latestEventTime, time);
            var delay = Math.Max(0, time - cursorEndMs);

            switch (input.Kind)
            {
                case RecordedInputKind.KeyDown:
                    if (!heldKeys.ContainsKey(input.Code))
                    {
                        heldKeys[input.Code] = new PendingPress(false, input.Code, input.ScanCode, time, sequence++);
                        actions.Add(MacroAction.KeyDownAction(input.Code, input.ScanCode, delayBeforeMs: delay));
                        cursorEndMs = Math.Max(cursorEndMs, time);
                    }
                    break;

                case RecordedInputKind.KeyUp:
                    if (heldKeys.Remove(input.Code))
                    {
                        actions.Add(MacroAction.KeyUpAction(input.Code, input.ScanCode, delayBeforeMs: delay));
                        cursorEndMs = Math.Max(cursorEndMs, time);
                    }
                    break;

                case RecordedInputKind.MouseButtonDown:
                    if (!heldMouse.ContainsKey(input.Code))
                    {
                        heldMouse[input.Code] = new PendingPress(true, input.Code, input.ScanCode, time, sequence++);
                        actions.Add(MacroAction.MouseDownAction((MouseButtonKind)input.Code, delayBeforeMs: delay));
                        cursorEndMs = Math.Max(cursorEndMs, time);
                    }
                    break;

                case RecordedInputKind.MouseButtonUp:
                    if (heldMouse.Remove(input.Code))
                    {
                        actions.Add(MacroAction.MouseUpAction((MouseButtonKind)input.Code, delayBeforeMs: delay));
                        cursorEndMs = Math.Max(cursorEndMs, time);
                    }
                    break;

                case RecordedInputKind.MouseWheel:
                    actions.Add(MacroAction.WheelAction(input.WheelDelta, delayBeforeMs: delay));
                    cursorEndMs = Math.Max(cursorEndMs, time);
                    break;
            }
        }

        var closeAt = latestEventTime;
        if (liveNowMs is double now && double.IsFinite(now) && now > closeAt)
        {
            closeAt = now;
        }

        var stillDown = heldKeys.Values
            .Concat(heldMouse.Values)
            .OrderBy(p => p.DownTime)
            .ThenBy(p => p.Sequence);

        foreach (var pending in stillDown)
        {
            var delay = Math.Max(0, closeAt - cursorEndMs);
            actions.Add(pending.IsMouse
                ? MacroAction.MouseUpAction((MouseButtonKind)pending.Code, delayBeforeMs: delay)
                : MacroAction.KeyUpAction(pending.Code, pending.ScanCode, delayBeforeMs: delay));
            cursorEndMs = Math.Max(cursorEndMs, closeAt);
        }

        return actions;
    }

    private static void EmitPress(List<MacroAction> actions, PendingPress pending, double upTime, ref double cursorEndMs)
    {
        var start = pending.DownTime;
        var end = Math.Max(upTime, start + 1);
        var hold = Math.Max(1, end - start);
        var delay = Math.Max(0, start - cursorEndMs);

        actions.Add(pending.IsMouse
            ? MacroAction.MousePressAction((MouseButtonKind)pending.Code, delayBeforeMs: delay, holdMs: hold)
            : MacroAction.KeyPressAction(pending.Code, pending.ScanCode, delayBeforeMs: delay, holdMs: hold));

        cursorEndMs = Math.Max(cursorEndMs, start + hold);
    }
}
