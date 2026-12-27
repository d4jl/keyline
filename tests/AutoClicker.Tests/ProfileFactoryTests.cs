using AutoClicker.Core.Models;
using AutoClicker.Core.Services;

namespace AutoClicker.Tests;

public class ProfileFactoryTests
{
    [Fact]
    public void CreateDefault_HasExpectedMetadataDefaultsAndHotkeys()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        var profile = ProfileFactory.CreateDefault();
        var after = DateTimeOffset.UtcNow.AddSeconds(1);

        Assert.Equal("default", profile.Id);
        Assert.Equal("Default", profile.Name);
        Assert.True(profile.IsBuiltIn);
        Assert.Empty(profile.Macros);

        var clicker = profile.Clicker;
        Assert.Equal(100, clicker.IntervalMs);
        Assert.Equal(MouseButtonKind.Left, clicker.MouseButton);
        Assert.Equal(ClickType.Single, clicker.ClickType);
        Assert.Equal(RepeatMode.UntilStopped, clicker.RepeatMode);
        Assert.Equal(PositionMode.FollowCursor, clicker.PositionMode);
        Assert.Equal(0, clicker.StartDelaySeconds);

        Assert.Equal(HotkeyDefaults.F6, profile.StartStopClickerHotkey);
        Assert.Equal(HotkeyDefaults.F5, profile.CapturePointHotkey);
        Assert.Equal(HotkeyDefaults.F7, profile.RecordHotkey);
        Assert.Equal(HotkeyDefaults.F8, profile.StopMacroHotkey);
        Assert.Equal(HotkeyDefaults.Pause, profile.EmergencyStopHotkey);

        Assert.InRange(profile.UpdatedAt, before, after);
        Assert.True(ProfileValidator.Validate(profile).IsValid);
    }

    [Fact]
    public void CreateSeedProfiles_ReturnsDefaultWithFreshInstances()
    {
        var first = ProfileFactory.CreateSeedProfiles();
        var seeded = Assert.Single(first);
        Assert.Equal("default", seeded.Id);
        Assert.Equal("Default", seeded.Name);
        Assert.True(seeded.IsBuiltIn);

        seeded.Name = "Changed";
        seeded.Macros.Add(new MacroDefinition());
        var second = ProfileFactory.CreateSeedProfiles();
        var fresh = Assert.Single(second);
        Assert.Equal("Default", fresh.Name);
        Assert.Empty(fresh.Macros);
        Assert.NotSame(seeded, fresh);
    }

    [Fact]
    public void CreateNew_ProducesNonBuiltInProfileWithUniqueIdAndDefaults()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        var a = ProfileFactory.CreateNew("My Profile");
        var b = ProfileFactory.CreateNew("My Profile");
        var after = DateTimeOffset.UtcNow.AddSeconds(1);

        Assert.Equal("My Profile", a.Name);
        Assert.False(a.IsBuiltIn);
        Assert.False(string.IsNullOrWhiteSpace(a.Id));
        Assert.Matches("^[0-9a-f]{32}$", a.Id);
        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(100, a.Clicker.IntervalMs);
        Assert.Empty(a.Macros);
        Assert.Equal(HotkeyDefaults.F6, a.StartStopClickerHotkey);
        Assert.Equal(HotkeyDefaults.F5, a.CapturePointHotkey);
        Assert.Equal(HotkeyDefaults.F7, a.RecordHotkey);
        Assert.Equal(HotkeyDefaults.F8, a.StopMacroHotkey);
        Assert.Equal(HotkeyDefaults.Pause, a.EmergencyStopHotkey);
        Assert.InRange(a.UpdatedAt, before, after);
        Assert.True(ProfileValidator.Validate(a).IsValid);
    }
}
