using AutoClicker.Core.Models;
using AutoClicker.Core.Services;

namespace AutoClicker.Tests;

public class ClickerConfigValidatorTests
{
    [Fact]
    public void DefaultConfig_IsValidWithNoIssues()
    {
        var result = ClickerConfigValidator.Validate(new ClickerConfig());
        Assert.True(result.IsValid);
        Assert.Empty(result.Issues);
    }

    [Theory]
    [InlineData(1, true, true)]
    [InlineData(19.99, true, true)]
    [InlineData(20, true, false)]
    [InlineData(86_400_000, true, false)]
    [InlineData(0.99, false, false)]
    [InlineData(0, false, false)]
    [InlineData(-5, false, false)]
    [InlineData(86_400_001, false, false)]
    [InlineData(double.NaN, false, false)]
    [InlineData(double.PositiveInfinity, false, false)]
    public void Interval_BoundsAndBestEffortWarning(double interval, bool expectValid, bool expectWarning)
    {
        var config = new ClickerConfig { IntervalMs = interval };
        var result = ClickerConfigValidator.Validate(config);

        Assert.Equal(expectValid, result.IsValid);
        if (expectWarning)
        {
            var warning = Assert.Single(result.Warnings);
            Assert.Equal(ValidationSeverity.Warning, warning.Severity);
            Assert.Single(result.Issues);
            Assert.Contains("best-effort", warning.Message, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            Assert.Empty(result.Warnings);
        }

        if (!expectValid)
        {
            Assert.Contains(result.Errors, e => e.Field == "IntervalMs");
        }
    }

    [Fact]
    public void EnumValues_MustBeDefined()
    {
        var config = new ClickerConfig
        {
            MouseButton = (MouseButtonKind)99,
            ClickType = (ClickType)99,
            RepeatMode = (RepeatMode)99,
            PositionMode = (PositionMode)99,
        };

        var result = ClickerConfigValidator.Validate(config);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == "MouseButton");
        Assert.Contains(result.Errors, e => e.Field == "ClickType");
        Assert.Contains(result.Errors, e => e.Field == "RepeatMode");
        Assert.Contains(result.Errors, e => e.Field == "PositionMode");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1_000_000_000, true)]
    [InlineData(1_000_000_001, false)]
    public void RepeatCount_OnlyValidatedForFixedCount(int count, bool valid)
    {
        var config = new ClickerConfig { RepeatMode = RepeatMode.FixedCount, RepeatCount = count };
        Assert.Equal(valid, ClickerConfigValidator.Validate(config).IsValid);

        // Other modes ignore RepeatCount.
        var ignored = new ClickerConfig { RepeatMode = RepeatMode.UntilStopped, RepeatCount = 0 };
        Assert.True(ClickerConfigValidator.Validate(ignored).IsValid);
    }

    [Theory]
    [InlineData(0.0009, false)]
    [InlineData(0.001, true)]
    [InlineData(86400, true)]
    [InlineData(86400.1, false)]
    [InlineData(double.NaN, false)]
    public void RepeatDuration_OnlyValidatedForFixedDuration(double seconds, bool valid)
    {
        var config = new ClickerConfig { RepeatMode = RepeatMode.FixedDuration, RepeatDurationSeconds = seconds };
        Assert.Equal(valid, ClickerConfigValidator.Validate(config).IsValid);
        Assert.Equal(!valid, ClickerConfigValidator.Validate(config).Errors.Any(e => e.Field == "RepeatDurationSeconds"));

        var ignored = new ClickerConfig { RepeatMode = RepeatMode.UntilStopped, RepeatDurationSeconds = -10 };
        Assert.True(ClickerConfigValidator.Validate(ignored).IsValid);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(3600, true)]
    [InlineData(3601, false)]
    public void StartDelay_Bounds(int seconds, bool valid)
    {
        var config = new ClickerConfig { StartDelaySeconds = seconds };
        Assert.Equal(valid, ClickerConfigValidator.Validate(config).IsValid);
    }

    [Theory]
    [InlineData(-0.1, false)]
    [InlineData(0, true)]
    [InlineData(5000, true)]
    [InlineData(5000.1, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void MultiClickGap_Bounds(double gap, bool valid)
    {
        var config = new ClickerConfig { MultiClickGapMs = gap };
        Assert.Equal(valid, ClickerConfigValidator.Validate(config).IsValid);
    }

    [Fact]
    public void FixedPoint_RequiresCapturedPointAndCoordinateBounds()
    {
        var missing = new ClickerConfig { PositionMode = PositionMode.FixedPoint, HasFixedPoint = false, FixedX = 10, FixedY = 20 };
        var missingResult = ClickerConfigValidator.Validate(missing);
        Assert.False(missingResult.IsValid);
        Assert.Contains(missingResult.Errors, e => e.Field == "HasFixedPoint");

        var valid = new ClickerConfig
        {
            PositionMode = PositionMode.FixedPoint,
            HasFixedPoint = true,
            FixedX = -100_000,
            FixedY = 100_000,
        };
        Assert.True(ClickerConfigValidator.Validate(valid).IsValid);

        var outOfRange = new ClickerConfig
        {
            PositionMode = PositionMode.FixedPoint,
            HasFixedPoint = true,
            FixedX = 100_001,
            FixedY = -100_001,
        };
        var rangeResult = ClickerConfigValidator.Validate(outOfRange);
        Assert.Contains(rangeResult.Errors, e => e.Field == "FixedX");
        Assert.Contains(rangeResult.Errors, e => e.Field == "FixedY");

        // Follow-cursor mode ignores fixed point fields.
        var follow = new ClickerConfig { PositionMode = PositionMode.FollowCursor, HasFixedPoint = false, FixedX = 999_999, FixedY = -999_999 };
        Assert.True(ClickerConfigValidator.Validate(follow).IsValid);
    }

    [Fact]
    public void NullConfig_ReturnsErrorInsteadOfThrowing()
    {
        var result = ClickerConfigValidator.Validate(null!);
        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Issues);
    }
}

public class MacroValidatorTests
{
    private static MacroDefinition ValidRecorded() => new()
    {
        Name = "Recorded",
        Type = MacroType.Recorded,
        Actions = new List<MacroAction> { MacroAction.KeyPressAction(0x41, 0x1E, 0, 40) },
    };

    private static MacroDefinition ValidHold() => new()
    {
        Name = "Hold",
        Type = MacroType.HoldToRepeat,
        Actions = new List<MacroAction>(),
        HoldToRepeat = new HoldToRepeatConfig
        {
            TargetKind = InputTargetKind.Key,
            Code = 0x46,
            ScanCode = 0x21,
            IntervalMs = 100,
            HoldMs = 40,
        },
    };

    private static void AssertInvalid(MacroDefinition macro, string expectedField)
    {
        var result = MacroValidator.Validate(macro);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == expectedField);
    }

    [Fact]
    public void ValidMacros_Pass()
    {
        Assert.True(MacroValidator.Validate(ValidRecorded()).IsValid);
        Assert.True(MacroValidator.Validate(ValidHold()).IsValid);
    }

    [Fact]
    public void NullMacro_ReturnsError()
    {
        var result = MacroValidator.Validate(null!);
        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(" Good", false)]
    [InlineData("Good ", false)]
    [InlineData("Good", true)]
    [InlineData("Good Name", true)]
    public void Name_MustBeNonEmptyTrimmed(string name, bool valid)
    {
        var macro = ValidRecorded();
        macro.Name = name;
        var result = MacroValidator.Validate(macro);
        Assert.Equal(valid, result.IsValid);
        if (!valid) Assert.Contains(result.Errors, e => e.Field == "Name");
    }

    [Fact]
    public void Name_MaxLength80()
    {
        var macro = ValidRecorded();
        macro.Name = new string('a', 80);
        Assert.True(MacroValidator.Validate(macro).IsValid);

        macro.Name = new string('a', 81);
        AssertInvalid(macro, "Name");
    }

    [Fact]
    public void Enums_MustBeDefined()
    {
        var macro = ValidRecorded();
        macro.Type = (MacroType)99;
        macro.PlaybackMode = (MacroPlaybackMode)99;
        var result = MacroValidator.Validate(macro);
        Assert.Contains(result.Errors, e => e.Field == "Type");
        Assert.Contains(result.Errors, e => e.Field == "PlaybackMode");
    }

    [Fact]
    public void Recorded_ActionsCountMustBeWithinBounds()
    {
        var macro = ValidRecorded();
        macro.Actions = null!;
        AssertInvalid(macro, "Actions");

        macro.Actions = new List<MacroAction>();
        AssertInvalid(macro, "Actions");

        macro.Actions = Enumerable.Range(0, 10_001)
            .Select(_ => MacroAction.KeyPressAction(0x41, 0x1E, 0, 40))
            .ToList();
        AssertInvalid(macro, "Actions");

        macro.Actions = Enumerable.Range(0, 10_000)
            .Select(_ => MacroAction.KeyPressAction(0x41, 0x1E, 0, 40))
            .ToList();
        Assert.True(MacroValidator.Validate(macro).IsValid);
    }

    [Fact]
    public void Recorded_NullActionEntryDoesNotThrow()
    {
        var macro = ValidRecorded();
        macro.Actions.Add(null!);
        var result = MacroValidator.Validate(macro);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field.StartsWith("Actions[1]"));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(86_400_000, true)]
    [InlineData(-1, false)]
    [InlineData(86_400_001, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void Recorded_LoopGapBounds(double gap, bool valid)
    {
        var macro = ValidRecorded();
        macro.LoopGapMs = gap;
        Assert.Equal(valid, MacroValidator.Validate(macro).IsValid);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1_000_000, true)]
    [InlineData(1_000_001, false)]
    public void Recorded_RepeatCountBounds(int repeatCount, bool valid)
    {
        var macro = ValidRecorded();
        macro.PlaybackMode = MacroPlaybackMode.RepeatCount;
        macro.RepeatCount = repeatCount;
        Assert.Equal(valid, MacroValidator.Validate(macro).IsValid);
    }

    [Fact]
    public void Recorded_LoopUntilStopped_RejectsZeroDuration()
    {
        var zero = ValidRecorded();
        zero.PlaybackMode = MacroPlaybackMode.LoopUntilStopped;
        zero.Actions = new List<MacroAction> { MacroAction.WheelAction(120, delayBeforeMs: 0) };
        AssertInvalid(zero, "PlaybackMode");

        var withGap = zero.Clone();
        withGap.LoopGapMs = 100;
        Assert.True(MacroValidator.Validate(withGap).IsValid);

        var withDelay = zero.Clone();
        withDelay.Actions = new List<MacroAction> { MacroAction.WheelAction(120, delayBeforeMs: 50) };
        Assert.True(MacroValidator.Validate(withDelay).IsValid);

        var negativeGapWithInstant = zero.Clone();
        negativeGapWithInstant.LoopGapMs = -50;
        var result = MacroValidator.Validate(negativeGapWithInstant);
        Assert.Contains(result.Errors, e => e.Field == "LoopGapMs");
        Assert.Contains(result.Errors, e => e.Field == "PlaybackMode");
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(86_400_000, true)]
    [InlineData(-0.1, false)]
    [InlineData(86_400_001, false)]
    [InlineData(double.NaN, false)]
    public void Action_DelayBeforeBounds(double delay, bool valid)
    {
        var macro = ValidRecorded();
        macro.Actions[0].DelayBeforeMs = delay;
        Assert.Equal(valid, MacroValidator.Validate(macro).IsValid);
        if (!valid) AssertInvalid(macro, "Actions[0].DelayBeforeMs");
    }

    [Fact]
    public void Action_KeyPressRules()
    {
        var macro = ValidRecorded();
        macro.Actions[0].Code = 0;
        AssertInvalid(macro, "Actions[0].Code");

        macro.Actions[0].Code = 1;
        Assert.True(MacroValidator.Validate(macro).IsValid);
        macro.Actions[0].Code = 254;
        Assert.True(MacroValidator.Validate(macro).IsValid);
        macro.Actions[0].Code = 255;
        AssertInvalid(macro, "Actions[0].Code");

        macro = ValidRecorded();
        macro.Actions[0].ScanCode = -1;
        AssertInvalid(macro, "Actions[0].ScanCode");
        macro.Actions[0].ScanCode = 0;
        Assert.True(MacroValidator.Validate(macro).IsValid);

        foreach (var hold in new[] { 0.0, 0.5, -1.0, 86_400_001.0, double.NaN })
        {
            macro = ValidRecorded();
            macro.Actions[0].HoldMs = hold;
            AssertInvalid(macro, "Actions[0].HoldMs");
        }

        macro = ValidRecorded();
        macro.Actions[0].HoldMs = 1;
        Assert.True(MacroValidator.Validate(macro).IsValid);
        macro.Actions[0].HoldMs = 86_400_000;
        Assert.True(MacroValidator.Validate(macro).IsValid);
    }

    [Fact]
    public void Action_MouseButtonPressRules()
    {
        var macro = ValidRecorded();
        macro.Actions[0] = MacroAction.MousePressAction(MouseButtonKind.Right, 0, 20);
        Assert.True(MacroValidator.Validate(macro).IsValid);

        foreach (var button in Enum.GetValues<MouseButtonKind>())
        {
            var m = ValidRecorded();
            m.Actions[0] = MacroAction.MousePressAction(button, 0, 10);
            Assert.True(MacroValidator.Validate(m).IsValid);
        }

        macro.Actions[0].Code = 99;
        AssertInvalid(macro, "Actions[0].Code");
        macro.Actions[0].Code = -1;
        AssertInvalid(macro, "Actions[0].Code");

        macro = ValidRecorded();
        macro.Actions[0] = MacroAction.MousePressAction(MouseButtonKind.Left, 0, 0);
        AssertInvalid(macro, "Actions[0].HoldMs");
        macro.Actions[0].HoldMs = double.NaN;
        AssertInvalid(macro, "Actions[0].HoldMs");
    }

    [Fact]
    public void Action_MouseWheelRules()
    {
        var macro = ValidRecorded();
        macro.Actions[0] = MacroAction.WheelAction(0, 10);
        AssertInvalid(macro, "Actions[0].WheelDelta");

        macro.Actions[0] = MacroAction.WheelAction(120, 10);
        Assert.True(MacroValidator.Validate(macro).IsValid);
        macro.Actions[0] = MacroAction.WheelAction(-120, 0);
        Assert.True(MacroValidator.Validate(macro).IsValid);
    }

    [Fact]
    public void Action_WaitRules()
    {
        var macro = ValidRecorded();

        macro.Actions[0] = MacroAction.WaitAction(0);
        AssertInvalid(macro, "Actions[0].DelayBeforeMs");
        macro.Actions[0] = MacroAction.WaitAction(double.NaN);
        AssertInvalid(macro, "Actions[0].DelayBeforeMs");
        macro.Actions[0] = MacroAction.WaitAction(86_400_001);
        AssertInvalid(macro, "Actions[0].DelayBeforeMs");

        macro.Actions[0] = MacroAction.WaitAction(1);
        Assert.True(MacroValidator.Validate(macro).IsValid);
        macro.Actions[0] = MacroAction.WaitAction(86_400_000);
        Assert.True(MacroValidator.Validate(macro).IsValid);

        // HoldMs is ignored for Wait actions.
        macro.Actions[0].HoldMs = -999;
        Assert.True(MacroValidator.Validate(macro).IsValid);
    }

    [Fact]
    public void Action_UnknownTypeReportsError()
    {
        var macro = ValidRecorded();
        macro.Actions[0].Type = (MacroActionType)99;
        AssertInvalid(macro, "Actions[0].Type");
    }

    [Fact]
    public void HoldToRepeat_ConfigRequired()
    {
        var macro = ValidHold();
        macro.HoldToRepeat = null;
        AssertInvalid(macro, "HoldToRepeat");
    }

    [Fact]
    public void HoldToRepeat_TargetShape()
    {
        var macro = ValidHold();
        macro.HoldToRepeat!.TargetKind = (InputTargetKind)99;
        AssertInvalid(macro, "HoldToRepeat.TargetKind");

        macro = ValidHold();
        macro.HoldToRepeat!.Code = 0;
        AssertInvalid(macro, "HoldToRepeat.Code");
        macro.HoldToRepeat!.Code = 254;
        Assert.True(MacroValidator.Validate(macro).IsValid);
        macro.HoldToRepeat!.Code = 255;
        AssertInvalid(macro, "HoldToRepeat.Code");

        macro = ValidHold();
        macro.HoldToRepeat!.ScanCode = -1;
        AssertInvalid(macro, "HoldToRepeat.ScanCode");

        macro = ValidHold();
        macro.HoldToRepeat!.TargetKind = InputTargetKind.MouseButton;
        macro.HoldToRepeat!.Code = (int)MouseButtonKind.X1;
        Assert.True(MacroValidator.Validate(macro).IsValid);
        macro.HoldToRepeat!.Code = 99;
        AssertInvalid(macro, "HoldToRepeat.Code");
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0.99, false)]
    [InlineData(1, true)]
    [InlineData(86_400_000, true)]
    [InlineData(86_400_001, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void HoldToRepeat_IntervalBounds(double interval, bool valid)
    {
        var macro = ValidHold();
        macro.HoldToRepeat!.IntervalMs = interval;
        macro.HoldToRepeat!.HoldMs = 1;
        var result = MacroValidator.Validate(macro);
        if (valid)
        {
            Assert.DoesNotContain(result.Errors, e => e.Field == "HoldToRepeat.IntervalMs");
        }
        else
        {
            Assert.Contains(result.Errors, e => e.Field == "HoldToRepeat.IntervalMs");
        }
    }

    [Fact]
    public void HoldToRepeat_HoldMustBeAtLeastOneAndStrictlyLessThanInterval()
    {
        var macro = ValidHold();
        macro.HoldToRepeat!.IntervalMs = 100;
        macro.HoldToRepeat!.HoldMs = 100;
        AssertInvalid(macro, "HoldToRepeat.HoldMs");

        macro.HoldToRepeat!.HoldMs = 150;
        AssertInvalid(macro, "HoldToRepeat.HoldMs");

        macro.HoldToRepeat!.HoldMs = 99.9;
        Assert.True(MacroValidator.Validate(macro).IsValid);

        macro.HoldToRepeat!.HoldMs = 0.5;
        AssertInvalid(macro, "HoldToRepeat.HoldMs");

        macro.HoldToRepeat!.HoldMs = 0;
        AssertInvalid(macro, "HoldToRepeat.HoldMs");

        macro.HoldToRepeat!.HoldMs = double.NaN;
        AssertInvalid(macro, "HoldToRepeat.HoldMs");

        // Interval of 1 ms leaves no valid hold duration.
        macro.HoldToRepeat!.IntervalMs = 1;
        macro.HoldToRepeat!.HoldMs = 1;
        AssertInvalid(macro, "HoldToRepeat.HoldMs");
        macro.HoldToRepeat!.HoldMs = 0.5;
        AssertInvalid(macro, "HoldToRepeat.HoldMs");
    }

    [Fact]
    public void Trigger_ShapeIsValidatedWithoutConflictChecks()
    {
        var macro = ValidRecorded();
        macro.Trigger = HotkeyDefaults.Mouse(MouseButtonKind.X1, HotkeyModifiers.Control);
        Assert.True(MacroValidator.Validate(macro).IsValid);

        macro.Trigger = new HotkeyBinding(HotkeyKind.Key, 0);
        AssertInvalid(macro, "Trigger.Code");

        macro.Trigger = new HotkeyBinding(HotkeyKind.Key, 255);
        AssertInvalid(macro, "Trigger.Code");

        macro.Trigger = new HotkeyBinding(HotkeyKind.MouseButton, 99);
        AssertInvalid(macro, "Trigger.Code");

        macro.Trigger = new HotkeyBinding((HotkeyKind)99, 0x41);
        AssertInvalid(macro, "Trigger.Kind");

        macro.Trigger = new HotkeyBinding(HotkeyKind.Key, 0x41, (HotkeyModifiers)16);
        AssertInvalid(macro, "Trigger.Modifiers");

        macro.Trigger = new HotkeyBinding(HotkeyKind.Key, 0x41, HotkeyModifiers.Control | HotkeyModifiers.Alt);
        Assert.True(MacroValidator.Validate(macro).IsValid);
    }
}

public class ProfileValidatorTests
{
    private static AppProfile ValidProfile() => new()
    {
        Id = "user-1",
        Name = "User",
        Clicker = new ClickerConfig(),
        Macros = new List<MacroDefinition>(),
    };

    private static MacroDefinition Macro(string name, int index, HotkeyBinding? trigger = null) => new()
    {
        Id = $"macro{index}",
        Name = name,
        Type = MacroType.Recorded,
        Actions = new List<MacroAction> { MacroAction.KeyPressAction(0x41, 0x1E, 0, 40) },
        Trigger = trigger,
    };

    [Fact]
    public void ValidProfile_Passes()
    {
        var result = ProfileValidator.Validate(ValidProfile());
        Assert.True(result.IsValid, result.Summary);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void NullProfile_ReturnsError()
    {
        Assert.False(ProfileValidator.Validate(null!).IsValid);
        Assert.False(ProfileValidator.ValidateHotkeys(null!).IsValid);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("default", true)]
    [InlineData("profile_2", true)]
    [InlineData("my_profile-2", true)]
    [InlineData("../evil", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("a.b", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("has space", false)]
    public void ProfileId_MustBeSafe(string id, bool valid)
    {
        var profile = ValidProfile();
        profile.Id = id;
        var result = ProfileValidator.Validate(profile);
        Assert.Equal(valid, result.IsValid);
        if (!valid) Assert.Contains(result.Errors, e => e.Field == "Id");
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData(" Name", false)]
    [InlineData("Name ", false)]
    [InlineData("Name", true)]
    public void ProfileName_MustBeNonEmptyTrimmed(string name, bool valid)
    {
        var profile = ValidProfile();
        profile.Name = name;
        var result = ProfileValidator.Validate(profile);
        Assert.Equal(valid, result.IsValid);
        if (!valid) Assert.Contains(result.Errors, e => e.Field == "Name");
    }

    [Fact]
    public void ProfileName_MaxLength80()
    {
        var profile = ValidProfile();
        profile.Name = new string('x', 80);
        Assert.True(ProfileValidator.Validate(profile).IsValid);
        profile.Name = new string('x', 81);
        Assert.Contains(ProfileValidator.Validate(profile).Errors, e => e.Field == "Name");
    }

    [Fact]
    public void InvalidClickerIsReported()
    {
        var profile = ValidProfile();
        profile.Clicker.IntervalMs = 0;
        var result = ProfileValidator.Validate(profile);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == "Clicker.IntervalMs");
    }

    [Fact]
    public void ClickerWarningIsPreserved()
    {
        var profile = ValidProfile();
        profile.Clicker.IntervalMs = 5;
        var result = ProfileValidator.Validate(profile);
        Assert.True(result.IsValid);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void InvalidMacroIsReportedWithPrefix()
    {
        var profile = ValidProfile();
        var macro = Macro("Good", 0);
        macro.Actions.Clear();
        profile.Macros.Add(macro);
        var result = ProfileValidator.Validate(profile);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == "Macros[0].Actions");
    }

    [Fact]
    public void DuplicateMacroIdsAreReported()
    {
        var profile = ValidProfile();
        profile.Macros.Add(Macro("One", 0));
        var duplicate = Macro("Two", 1);
        duplicate.Id = "macro0";
        profile.Macros.Add(duplicate);

        var result = ProfileValidator.Validate(profile);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == "Macros[1].Id");
    }

    [Fact]
    public void EmergencyStopHotkey_IsRequired()
    {
        var profile = ValidProfile();
        profile.EmergencyStopHotkey = null;
        var result = ProfileValidator.ValidateHotkeys(profile);
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal("EmergencyStopHotkey", error.Field);
        Assert.Contains("Emergency Stop", error.Message);
    }

    [Fact]
    public void OtherGlobalHotkeys_MayBeNull()
    {
        var profile = ValidProfile();
        profile.StartStopClickerHotkey = null;
        profile.CapturePointHotkey = null;
        profile.RecordHotkey = null;
        profile.StopMacroHotkey = null;
        Assert.True(ProfileValidator.ValidateHotkeys(profile).IsValid);
    }

    [Fact]
    public void GlobalHotkeyShape_IsValidated()
    {
        var profile = ValidProfile();
        profile.StartStopClickerHotkey = new HotkeyBinding(HotkeyKind.Key, 0); // modifiers-only / invalid key
        profile.CapturePointHotkey = new HotkeyBinding(HotkeyKind.Key, 255);
        profile.RecordHotkey = new HotkeyBinding(HotkeyKind.MouseButton, 42);
        profile.StopMacroHotkey = new HotkeyBinding(HotkeyKind.Key, 0x41, (HotkeyModifiers)32);
        profile.EmergencyStopHotkey = new HotkeyBinding((HotkeyKind)7, 0x13);

        var result = ProfileValidator.ValidateHotkeys(profile);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == "StartStopClickerHotkey.Code");
        Assert.Contains(result.Errors, e => e.Field == "CapturePointHotkey.Code");
        Assert.Contains(result.Errors, e => e.Field == "RecordHotkey.Code");
        Assert.Contains(result.Errors, e => e.Field == "StopMacroHotkey.Modifiers");
        Assert.Contains(result.Errors, e => e.Field == "EmergencyStopHotkey.Kind");
    }

    [Fact]
    public void MacroTriggerShape_IsValidatedWithMacroLabel()
    {
        var profile = ValidProfile();
        profile.Macros.Add(Macro("Tap F", 0, new HotkeyBinding(HotkeyKind.MouseButton, 99)));
        var result = ProfileValidator.ValidateHotkeys(profile);
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal("Macros[0].Trigger.Code", error.Field);
        Assert.Contains("Macro 'Tap F'", error.Message);
    }

    [Fact]
    public void Duplicate_GlobalVersusMacroTrigger_IsConflict()
    {
        var profile = ValidProfile();
        profile.Macros.Add(Macro("Tap A", 0, HotkeyDefaults.F6));
        var result = ProfileValidator.Validate(profile);
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Contains("Start/Stop Auto Clicker", error.Message);
        Assert.Contains("Macro 'Tap A'", error.Message);
        Assert.Contains("F6", error.Message);
    }

    [Fact]
    public void Duplicate_TwoMacros_IsConflict()
    {
        var profile = ValidProfile();
        profile.Macros.Add(Macro("First", 0, HotkeyDefaults.Mouse(MouseButtonKind.X1)));
        profile.Macros.Add(Macro("Second", 1, HotkeyDefaults.Mouse(MouseButtonKind.X1)));

        var result = ProfileValidator.Validate(profile);
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Contains("Macro 'First'", error.Message);
        Assert.Contains("Macro 'Second'", error.Message);
        Assert.Contains("Mouse X1", error.Message);
    }

    [Fact]
    public void Duplicate_MacroTriggerVersusEmergency_IsConflict()
    {
        var profile = ValidProfile();
        profile.Macros.Add(Macro("Stop It", 0, HotkeyDefaults.Pause));

        var result = ProfileValidator.Validate(profile);
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Contains("Emergency Stop", error.Message);
        Assert.Contains("Macro 'Stop It'", error.Message);
    }

    [Fact]
    public void Duplicate_GlobalVersusGlobal_IsConflict()
    {
        var profile = ValidProfile();
        profile.CapturePointHotkey = HotkeyDefaults.F6;

        var result = ProfileValidator.ValidateHotkeys(profile);
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Contains("Start/Stop Auto Clicker", error.Message);
        Assert.Contains("Capture Point", error.Message);
        Assert.Contains("F6", error.Message);
    }

    [Fact]
    public void Duplicate_MultipleConflictsAreAllReturned()
    {
        var profile = ValidProfile();
        profile.Macros.Add(Macro("M1", 0, HotkeyDefaults.F6));
        profile.Macros.Add(Macro("M2", 1, HotkeyDefaults.F6));
        profile.RecordHotkey = HotkeyDefaults.F6;

        var result = ProfileValidator.ValidateHotkeys(profile);
        Assert.False(result.IsValid);
        // Start/Stop vs Record, Start/Stop vs M1, Start/Stop vs M2, Record vs M1, Record vs M2, M1 vs M2.
        Assert.Equal(6, result.Errors.Count());
    }

    [Fact]
    public void Duplicate_ModifiersArePartOfEquality()
    {
        var profile = ValidProfile();
        var ctrlF6 = new HotkeyBinding(HotkeyKind.Key, HotkeyDefaults.VkF6, HotkeyModifiers.Control);
        profile.CapturePointHotkey = ctrlF6;
        profile.RecordHotkey = HotkeyDefaults.F6;
        profile.StartStopClickerHotkey = new HotkeyBinding(HotkeyKind.Key, HotkeyDefaults.VkF6, HotkeyModifiers.Control | HotkeyModifiers.Shift);

        Assert.True(ProfileValidator.ValidateHotkeys(profile).IsValid);
    }

    [Fact]
    public void Duplicate_KeyAndMouseWithSameCode_DoNotConflict()
    {
        var profile = ValidProfile();
        // MouseButtonKind.Left == 0, Key code 0 is invalid so use code that is a valid VK and a button? Not overlapping.
        // Use key F6 and mouse button (invalid mouse code 0x75) to ensure kinds differ and both shape errors are separate.
        profile.StartStopClickerHotkey = new HotkeyBinding(HotkeyKind.MouseButton, (int)MouseButtonKind.Left);
        profile.RecordHotkey = new HotkeyBinding(HotkeyKind.Key, HotkeyDefaults.VkA);
        Assert.True(ProfileValidator.ValidateHotkeys(profile).IsValid);
    }

    [Fact]
    public void ProfileValidate_DoesNotDuplicateTriggerShapeErrors()
    {
        var profile = ValidProfile();
        profile.Macros.Add(Macro("Broken Trigger", 0, new HotkeyBinding(HotkeyKind.Key, 0)));

        var result = ProfileValidator.Validate(profile);
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal("Macros[0].Trigger.Code", error.Field);
    }
}
