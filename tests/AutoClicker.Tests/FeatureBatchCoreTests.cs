using AutoClicker.Core.Models;
using AutoClicker.Core.Persistence;
using AutoClicker.Core.Services;

namespace AutoClicker.Tests;

public class FeatureBatchCoreTests
{
    private static MacroDefinition Recorded(string name, params MacroAction[] actions) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Name = name,
        Type = MacroType.Recorded,
        PlaybackMode = MacroPlaybackMode.Once,
        Actions = actions.ToList(),
    };

    [Fact]
    public void ClickerConfig_KeyboardTarget_ValidatesKeyAndSkipsFixedPointRequirement()
    {
        var config = new ClickerConfig
        {
            TargetKind = ClickerTargetKind.Key,
            KeyCode = HotkeyDefaults.VkF,
            KeyScanCode = HotkeyDefaults.ScanF,
            PositionMode = PositionMode.FixedPoint,
            HasFixedPoint = false,
        };
        var result = ClickerConfigValidator.Validate(config);
        Assert.True(result.IsValid, result.Summary);

        config.KeyCode = 0;
        var invalid = ClickerConfigValidator.Validate(config);
        Assert.Contains(invalid.Errors, e => e.Field == "KeyCode");
    }

    [Theory]
    [InlineData(MouseButtonKind.X1)]
    [InlineData(MouseButtonKind.X2)]
    public void ClickerConfig_AcceptsX1AndX2Targets(MouseButtonKind button)
    {
        var config = new ClickerConfig { MouseButton = button };
        Assert.True(ClickerConfigValidator.Validate(config).IsValid);
    }

    [Fact]
    public void HoldKeyMacro_RequiresConfigAndValidatesTarget()
    {
        var macro = new MacroDefinition { Id = "h1", Name = "Hold Shift", Type = MacroType.HoldKey };
        Assert.Contains(MacroValidator.Validate(macro).Errors, e => e.Field == "HoldKey");

        macro.HoldKey = new HoldKeyConfig { TargetKind = InputTargetKind.Key, Code = HotkeyDefaults.VkLShift, ScanCode = HotkeyDefaults.ScanLShift };
        Assert.True(MacroValidator.Validate(macro).IsValid, MacroValidator.Validate(macro).Summary);

        macro.HoldKey.Code = 0;
        Assert.Contains(MacroValidator.Validate(macro).Errors, e => e.Field == "HoldKey.Code");

        macro.HoldKey = new HoldKeyConfig { TargetKind = InputTargetKind.MouseButton, Code = (int)MouseButtonKind.X2 };
        Assert.True(MacroValidator.Validate(macro).IsValid, MacroValidator.Validate(macro).Summary);
    }

    [Fact]
    public void RecordedMacro_ValidatesOverlappingKeyDownUpAndFixedCoordinates()
    {
        var macro = Recorded(
            "Overlap",
            MacroAction.KeyDownAction(HotkeyDefaults.VkLShift, HotkeyDefaults.ScanLShift),
            MacroAction.KeyPressAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF, 10, 40),
            MacroAction.KeyUpAction(HotkeyDefaults.VkLShift, HotkeyDefaults.ScanLShift, 10));
        Assert.True(MacroValidator.Validate(macro).IsValid, MacroValidator.Validate(macro).Summary);

        var unmatched = Recorded("Unmatched", MacroAction.KeyDownAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF));
        Assert.Contains(MacroValidator.Validate(unmatched).Errors, e => e.Field == "Actions");

        var extraUp = Recorded("ExtraUp", MacroAction.KeyUpAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF));
        Assert.Contains(MacroValidator.Validate(extraUp).Errors, e => e.Field == "Actions[0].Code");

        var fixedClick = MacroAction.MousePressAction(MouseButtonKind.Left, 0, 20);
        fixedClick.HasFixedPoint = true;
        fixedClick.FixedX = 123;
        fixedClick.FixedY = -456;
        Assert.True(MacroValidator.Validate(Recorded("Fixed", fixedClick)).IsValid);

        fixedClick.FixedX = 200_000;
        Assert.Contains(MacroValidator.Validate(Recorded("BadFixed", fixedClick)).Errors, e => e.Field == "Actions[0].FixedX");
    }

    [Fact]
    public void ProfileValidation_ConflictsAcrossMultipleTriggersPauseAndProfileSwitchHotkeys()
    {
        var profile = ProfileFactory.CreateDefault();
        var macro = Recorded("Multi", MacroAction.KeyPressAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF, 0, 40));
        macro.Trigger = HotkeyDefaults.Key(0x78); // F9 collides with Pause/Resume default on new profiles
        macro.AdditionalTriggers.Add(HotkeyDefaults.Key(0x79)); // F10
        profile.Macros.Add(macro);

        var result = ProfileValidator.Validate(profile);
        Assert.Contains(result.Errors, e => e.Field == "Macros[0].AdditionalTriggers[0]" || e.Field == "Macros[0].Trigger");

        macro.Trigger = null;
        macro.AdditionalTriggers.Clear();
        macro.AdditionalTriggers.Add(HotkeyDefaults.Key(0x79)); // F10 unique

        // App-level profile-switch hotkey conflicts with a macro trigger.
        var withAppSwitch = ProfileValidator.ValidateHotkeys(profile, HotkeyDefaults.Key(0x79));
        Assert.False(withAppSwitch.IsValid);
        Assert.Contains(withAppSwitch.Errors, e => e.Message.Contains("Next profile", StringComparison.Ordinal));

        Assert.True(ProfileValidator.ValidateHotkeys(profile, HotkeyDefaults.Key(0x7A)).IsValid);
    }

    [Fact]
    public void ProfileBundle_RoundTripsNewFields()
    {
        using var temp = new TempDirectory();
        var profile = ProfileFactory.CreateNew("New Features");
        profile.Clicker.TargetKind = ClickerTargetKind.Key;
        profile.Clicker.KeyCode = HotkeyDefaults.VkQ;
        profile.Clicker.KeyScanCode = HotkeyDefaults.ScanQ;

        var click = MacroAction.MousePressAction(MouseButtonKind.Right, 25, 30);
        click.HasFixedPoint = true;
        click.FixedX = 111;
        click.FixedY = 222;
        var recorded = Recorded("Coords", click);
        recorded.Trigger = HotkeyDefaults.Key(0x7A);
        recorded.AdditionalTriggers.Add(HotkeyDefaults.Mouse(MouseButtonKind.X2));
        var holdKey = new MacroDefinition
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Hold Shift",
            Type = MacroType.HoldKey,
            HoldKey = new HoldKeyConfig { TargetKind = InputTargetKind.Key, Code = HotkeyDefaults.VkLShift, ScanCode = HotkeyDefaults.ScanLShift },
            Trigger = HotkeyDefaults.Key(0x7B),
        };
        profile.Macros.Add(recorded);
        profile.Macros.Add(holdKey);
        profile.PauseResumeHotkey = HotkeyDefaults.Key(0x78);

        Assert.True(ProfileValidator.Validate(profile).IsValid, ProfileValidator.Validate(profile).Summary);
        var path = temp.Combine("features.acprofile");
        ProfileBundleService.Export(profile, path);
        var imported = ProfileBundleService.Import(path);

        Assert.Equal(ClickerTargetKind.Key, imported.Clicker.TargetKind);
        Assert.Equal(HotkeyDefaults.VkQ, imported.Clicker.KeyCode);
        Assert.Equal(HotkeyDefaults.ScanQ, imported.Clicker.KeyScanCode);
        Assert.Equal(profile.PauseResumeHotkey, imported.PauseResumeHotkey);

        var importedRecorded = imported.Macros.Single(m => m.Name == "Coords");
        Assert.Equal(2, importedRecorded.AllTriggers().Count());
        Assert.Contains(HotkeyDefaults.Key(0x7A), importedRecorded.AllTriggers());
        Assert.Contains(HotkeyDefaults.Mouse(MouseButtonKind.X2), importedRecorded.AllTriggers());
        Assert.True(importedRecorded.Actions[0].HasFixedPoint);
        Assert.Equal(111, importedRecorded.Actions[0].FixedX);
        Assert.Equal(222, importedRecorded.Actions[0].FixedY);

        var importedHoldKey = imported.Macros.Single(m => m.Name == "Hold Shift");
        Assert.Equal(MacroType.HoldKey, importedHoldKey.Type);
        Assert.NotNull(importedHoldKey.HoldKey);
        Assert.Equal(HotkeyDefaults.VkLShift, importedHoldKey.HoldKey!.Code);
    }

    [Fact]
    public void ProfileFactory_NewProfilesBindPauseResumeToF9()
    {
        Assert.Equal(HotkeyDefaults.F9, ProfileFactory.CreateDefault().PauseResumeHotkey);
        Assert.Equal(HotkeyDefaults.F9, ProfileFactory.CreateNew("X").PauseResumeHotkey);
    }

    [Fact]
    public void AppSettings_MiniHudVisibilityAndContentOptions_RoundTrip()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        store.SaveSettings(new AppSettings
        {
            ShowMiniHud = true,
            ShowHudCounter = false,
            ShowHudTimer = true,
            ShowHudGraph = true,
            ShowHudBadge = false,
        });

        var loaded = store.LoadSettings();
        Assert.True(loaded.ShowMiniHud);
        Assert.False(loaded.ShowHudCounter);
        Assert.True(loaded.ShowHudTimer);
        Assert.True(loaded.ShowHudGraph);
        Assert.False(loaded.ShowHudBadge);
    }

    [Fact]
    public void LocalFiles_AreEncryptedAtRest_AndExportsRemainPlaintextJson()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        store.SaveSettings(new AppSettings { ShowMiniHud = true });

        var profile = ProfileFactory.CreateNew("Encrypted Profile");
        var macro = Recorded("Encrypted Macro", MacroAction.KeyPressAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF, 0, 40));
        profile.Macros.Add(macro);
        store.SaveProfile(profile);

        var settingsRaw = File.ReadAllText(store.SettingsPath);
        Assert.True(LocalDataProtection.IsProtected(settingsRaw));
        Assert.DoesNotContain("showMiniHud", settingsRaw);
        Assert.StartsWith("KEYLINE-DPAPI-V1", settingsRaw);

        var profileRaw = File.ReadAllText(temp.Combine("profiles", profile.Id + ".json"));
        Assert.True(LocalDataProtection.IsProtected(profileRaw));
        Assert.DoesNotContain("Encrypted Profile", profileRaw);

        var macroPath = temp.Combine("macros", profile.Id, macro.Id + ".acmacro");
        var macroRaw = File.ReadAllText(macroPath);
        Assert.True(LocalDataProtection.IsProtected(macroRaw));
        Assert.DoesNotContain("Encrypted Macro", macroRaw);

        // Loaded data round-trips through DPAPI.
        Assert.True(store.LoadSettings().ShowMiniHud);
        var loadedProfile = store.LoadProfile(profile.Id);
        Assert.NotNull(loadedProfile);
        Assert.Equal("Encrypted Profile", loadedProfile!.Name);
        Assert.Equal("Encrypted Macro", Assert.Single(loadedProfile.Macros).Name);

        // User exports remain readable JSON (not encrypted).
        var exportPath = temp.Combine("export.acmacro");
        store.ExportMacro(macro, exportPath);
        var exportRaw = File.ReadAllText(exportPath);
        Assert.False(LocalDataProtection.IsProtected(exportRaw));
        Assert.Contains("\"schemaVersion\": 1", exportRaw);
    }

    [Fact]
    public void LegacyPlaintextLocalFile_IsMigratedToEncryptedOnLoad()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        File.WriteAllText(store.SettingsPath, "{ \"showMiniHud\": true, \"activeProfileId\": \"default\" }", new System.Text.UTF8Encoding(false));

        var loaded = store.LoadSettings();
        Assert.True(loaded.ShowMiniHud);

        var raw = File.ReadAllText(store.SettingsPath);
        Assert.True(LocalDataProtection.IsProtected(raw));
        Assert.DoesNotContain("showMiniHud", raw);
        Assert.Contains("\"showMiniHud\": true", LocalDataProtection.Unprotect(raw));
    }

    [Fact]
    public void LocalDataProtection_RoundTripsPlaintext_AndRejectsCorruptProtectedFile()
    {
        const string json = "{ \"value\": \"sensitive-marker\" }";
        var protectedText = LocalDataProtection.Protect(json);
        Assert.True(LocalDataProtection.IsProtected(protectedText));
        Assert.DoesNotContain("sensitive-marker", protectedText);
        Assert.Equal(json, LocalDataProtection.Unprotect(protectedText));
        Assert.Equal(json, LocalDataProtection.Unprotect(json));

        var corrupt = "KEYLINE-DPAPI-V1\nnot-base64";
        Assert.Throws<DataStoreException>(() => LocalDataProtection.Unprotect(corrupt));
    }

    [Fact]
    public void RecentRunHistory_OlderThanSevenDays_IsPermanentlyDeletedOnSaveAndLoad()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var now = DateTimeOffset.UtcNow;
        var fresh = new RunHistoryEntry
        {
            Id = "fresh-run",
            StartedAt = now.AddDays(-2),
            EndedAt = now.AddDays(-2),
            Mode = "Auto Clicker",
            ClickCount = 5,
        };
        var expired = new RunHistoryEntry
        {
            Id = "expired-run",
            StartedAt = now.AddDays(-8),
            EndedAt = now.AddDays(-8),
            Mode = "Macro",
            ClickCount = 9,
        };

        store.SaveSettings(new AppSettings
        {
            ShowMiniHud = true,
            RecentRuns = new List<RunHistoryEntry> { fresh, expired },
        });

        var raw = File.ReadAllText(temp.Combine("settings.json"));
        Assert.True(LocalDataProtection.IsProtected(raw));
        Assert.DoesNotContain("fresh-run", raw);
        Assert.DoesNotContain("expired-run", raw);
        var json = LocalDataProtection.Unprotect(raw);
        Assert.Contains("fresh-run", json);
        Assert.DoesNotContain("expired-run", json);

        var loaded = store.LoadSettings();
        var entry = Assert.Single(loaded.RecentRuns);
        Assert.Equal("fresh-run", entry.Id);
        Assert.True(loaded.ShowMiniHud);
    }

    [Fact]
    public void LoadSettings_WithExpiredHistoryOnDisk_RewritesFileWithoutExpiredEntries()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var now = DateTimeOffset.UtcNow;
        var payload = "{ \"recentRuns\": [" +
            $"{{ \"id\": \"old\", \"startedAt\": \"{now.AddDays(-9):O}\", \"endedAt\": \"{now.AddDays(-9):O}\" }}," +
            $"{{ \"id\": \"new\", \"startedAt\": \"{now.AddDays(-1):O}\", \"endedAt\": \"{now.AddDays(-1):O}\" }}" +
            "] }";
        File.WriteAllText(store.SettingsPath, payload, new System.Text.UTF8Encoding(false));

        var loaded = store.LoadSettings();
        var entry = Assert.Single(loaded.RecentRuns);
        Assert.Equal("new", entry.Id);

        var rawRewritten = File.ReadAllText(store.SettingsPath);
        Assert.True(LocalDataProtection.IsProtected(rawRewritten));
        var rewritten = LocalDataProtection.Unprotect(rawRewritten);
        Assert.DoesNotContain("\"old\"", rewritten);
        Assert.Contains("\"new\"", rewritten);
    }
}
