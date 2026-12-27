using AutoClicker.Core.Models;
using AutoClicker.Core.Services;

namespace AutoClicker.Tests;

public class WorkbenchClickerValidatorTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(0.5, true)]
    [InlineData(40, true)]
    [InlineData(60_000, true)]
    [InlineData(-0.1, false)]
    [InlineData(-1, false)]
    [InlineData(60_000.1, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(double.NegativeInfinity, false)]
    public void HoldMs_Bounds(double holdMs, bool valid)
    {
        var config = new ClickerConfig { HoldMs = holdMs };
        var result = ClickerConfigValidator.Validate(config);
        Assert.Equal(valid, result.IsValid);
        Assert.Equal(!valid, result.Errors.Any(e => e.Field == "HoldMs"));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(50, true)]
    [InlineData(5000, true)]
    [InlineData(-0.01, false)]
    [InlineData(-1, false)]
    [InlineData(5000.01, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void MultiClickGapMs_Bounds(double gap, bool valid)
    {
        var config = new ClickerConfig { MultiClickGapMs = gap };
        var result = ClickerConfigValidator.Validate(config);
        Assert.Equal(valid, result.IsValid);
        Assert.Equal(!valid, result.Errors.Any(e => e.Field == "MultiClickGapMs"));
    }

    [Fact]
    public void ActivationMode_MustBeDefined()
    {
        var toggle = new ClickerConfig { ActivationMode = ClickerActivationMode.Toggle };
        var hold = new ClickerConfig { ActivationMode = ClickerActivationMode.Hold };
        Assert.True(ClickerConfigValidator.Validate(toggle).IsValid);
        Assert.True(ClickerConfigValidator.Validate(hold).IsValid);

        var invalid = new ClickerConfig { ActivationMode = (ClickerActivationMode)99 };
        var result = ClickerConfigValidator.Validate(invalid);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == "ActivationMode");
    }

    [Fact]
    public void NewFields_DoNotBreakExistingValidConfig()
    {
        var config = new ClickerConfig();
        Assert.Equal(0, config.HoldMs);
        Assert.Equal(ClickerActivationMode.Toggle, config.ActivationMode);
        Assert.Equal(50, config.MultiClickGapMs);
        Assert.True(ClickerConfigValidator.Validate(config).IsValid);
    }

    [Fact]
    public void NewFields_AreValidatedThroughProfileValidatorWithClickerPrefix()
    {
        var profile = ProfileFactory.CreateDefault();
        profile.Clicker.HoldMs = -5;
        profile.Clicker.ActivationMode = (ClickerActivationMode)42;

        var result = ProfileValidator.Validate(profile);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == "Clicker.HoldMs");
        Assert.Contains(result.Errors, e => e.Field == "Clicker.ActivationMode");
    }
}

public class WorkbenchMacroValidatorTests
{
    private static MacroDefinition RecordedMacro(double speed = 1.0) => new()
    {
        Id = "macro1",
        Name = "Recorded",
        Type = MacroType.Recorded,
        PlaybackSpeed = speed,
        Actions = new List<MacroAction> { MacroAction.KeyPressAction(0x41, 0x1E, 0, 40) },
    };

    private static MacroDefinition HoldMacro(double speed = 1.0) => new()
    {
        Id = "macro2",
        Name = "Hold",
        Type = MacroType.HoldToRepeat,
        PlaybackSpeed = speed,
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

    [Theory]
    [InlineData(0.5, true)]
    [InlineData(0.75, true)]
    [InlineData(1.0, true)]
    [InlineData(1.5, true)]
    [InlineData(2.0, true)]
    [InlineData(0.49, false)]
    [InlineData(2.01, false)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(double.NegativeInfinity, false)]
    public void PlaybackSpeed_Bounds_ForEveryMacroType(double speed, bool valid)
    {
        var recorded = MacroValidator.Validate(RecordedMacro(speed));
        Assert.Equal(valid, recorded.IsValid);
        Assert.Equal(!valid, recorded.Errors.Any(e => e.Field == "PlaybackSpeed"));

        var hold = MacroValidator.Validate(HoldMacro(speed));
        Assert.Equal(valid, hold.IsValid);
        Assert.Equal(!valid, hold.Errors.Any(e => e.Field == "PlaybackSpeed"));
    }

    [Fact]
    public void PlaybackSpeed_DefaultIsValid()
    {
        Assert.Equal(1.0, RecordedMacro().PlaybackSpeed);
        Assert.True(MacroValidator.Validate(RecordedMacro()).IsValid);
        Assert.True(MacroValidator.Validate(HoldMacro()).IsValid);
    }

    [Fact]
    public void LoopDuration_ZeroDelayIsStillRejectedAtAnySpeed()
    {
        var macro = RecordedMacro(speed: 2.0);
        macro.PlaybackMode = MacroPlaybackMode.LoopUntilStopped;
        macro.Actions = new List<MacroAction> { MacroAction.WheelAction(120, delayBeforeMs: 0) };
        var result = MacroValidator.Validate(macro);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == "PlaybackMode");

        macro.Actions = new List<MacroAction> { MacroAction.WheelAction(120, delayBeforeMs: 10) };
        macro.PlaybackSpeed = 0.5;
        Assert.True(MacroValidator.Validate(macro).IsValid);
        macro.PlaybackSpeed = 2.0;
        Assert.True(MacroValidator.Validate(macro).IsValid);
    }

    [Fact]
    public void PlaybackSpeed_ErrorIsPrefixedInProfileValidation()
    {
        var profile = ProfileFactory.CreateDefault();
        var macro = RecordedMacro(speed: 3.0);
        profile.Macros.Add(macro);
        var result = ProfileValidator.Validate(profile);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Field == "Macros[0].PlaybackSpeed");
    }
}
