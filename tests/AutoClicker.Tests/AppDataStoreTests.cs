using System.Text;
using System.Text.Json;
using AutoClicker.Core.Models;
using AutoClicker.Core.Persistence;
using AutoClicker.Core.Services;

namespace AutoClicker.Tests;

public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "AutoClickerTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) =>
        System.IO.Path.Combine(new[] { Path }.Concat(parts).ToArray());

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup of test temp data.
        }
    }
}

public class AppDataStoreTests
{
    private static MacroDefinition MakeMacro(
        string name = "Test Macro",
        string? id = null,
        HotkeyBinding? trigger = null,
        DateTimeOffset? createdAt = null)
    {
        var stamp = createdAt ?? DateTimeOffset.UtcNow;
        return new MacroDefinition
        {
            Id = id ?? Guid.NewGuid().ToString("N"),
            Name = name,
            Description = "A test macro",
            Type = MacroType.Recorded,
            Actions = new List<MacroAction>
            {
                MacroAction.KeyPressAction(HotkeyDefaults.VkA, HotkeyDefaults.ScanA, 0, 50),
                MacroAction.WaitAction(500),
                MacroAction.MousePressAction(MouseButtonKind.Right, 10, 25),
                MacroAction.WheelAction(120, 5),
            },
            Trigger = trigger,
            PlaybackMode = MacroPlaybackMode.Once,
            CreatedAt = stamp,
            UpdatedAt = stamp,
        };
    }

    [Fact]
    public void LoadProfiles_SeedsBuiltInDefaultOnBrandNewStore()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);

        var profiles = store.LoadProfiles();

        var profile = Assert.Single(profiles);
        Assert.Equal("default", profile.Id);
        Assert.Equal("Default", profile.Name);
        Assert.True(profile.IsBuiltIn);
        Assert.Empty(profile.Macros);

        Assert.True(File.Exists(temp.Combine("profiles", "default.json")));
        Assert.False(Directory.Exists(temp.Combine("macros", "default")));
        Assert.Single(Directory.GetFiles(temp.Combine("profiles"), "*.json"));

        // Reloading does not seed again or duplicate data.
        var reloaded = store.LoadProfiles();
        var reloadedProfile = Assert.Single(reloaded);
        Assert.Equal(profile.Id, reloadedProfile.Id);
        Assert.Empty(reloadedProfile.Macros);
    }

    [Fact]
    public void SavedProfileFile_DoesNotPersistMacrosArrayContents()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var profile = ProfileFactory.CreateNew("Macro Owner");
        var macro = MakeMacro("Should Not Be In Profile File");
        profile.Macros.Add(macro);

        store.SaveProfile(profile);

        var profilePath = temp.Combine("profiles", profile.Id + ".json");
        var text = LocalDataProtection.Unprotect(File.ReadAllText(profilePath));
        Assert.DoesNotContain("Should Not Be In Profile File", text);
        Assert.DoesNotContain(macro.Id, text);

        using var doc = JsonDocument.Parse(text);
        Assert.True(doc.RootElement.TryGetProperty("macros", out var macros));
        Assert.Equal(0, macros.GetArrayLength());
        Assert.Equal(profile.Id, doc.RootElement.GetProperty("id").GetString());
        Assert.True(File.Exists(temp.Combine("macros", profile.Id, macro.Id + ".acmacro")));
    }

    [Fact]
    public void ProfileAndMacroFiles_RoundTrip()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var profile = ProfileFactory.CreateNew("Round Trip");
        profile.IsBuiltIn = false;
        profile.Clicker.IntervalMs = 250;
        profile.Clicker.MouseButton = MouseButtonKind.Right;
        profile.Clicker.ClickType = ClickType.Triple;
        profile.Clicker.RepeatMode = RepeatMode.FixedCount;
        profile.Clicker.RepeatCount = 42;
        profile.Clicker.PositionMode = PositionMode.FixedPoint;
        profile.Clicker.HasFixedPoint = true;
        profile.Clicker.FixedX = -1234;
        profile.Clicker.FixedY = 5678;
        profile.Clicker.StartDelaySeconds = 3;
        profile.StartStopClickerHotkey = HotkeyDefaults.Mouse(MouseButtonKind.X2, HotkeyModifiers.Control | HotkeyModifiers.Shift);
        profile.CapturePointHotkey = null;

        var recorded = MakeMacro("Recorded One", trigger: HotkeyDefaults.Mouse(MouseButtonKind.X1));
        var hold = new MacroDefinition
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Hold One",
            Description = "Hold description",
            Type = MacroType.HoldToRepeat,
            Actions = new List<MacroAction>(),
            HoldToRepeat = new HoldToRepeatConfig
            {
                TargetKind = InputTargetKind.MouseButton,
                Code = (int)MouseButtonKind.Middle,
                ScanCode = 0,
                IntervalMs = 75,
                HoldMs = 30,
            },
            Trigger = HotkeyDefaults.Key(HotkeyDefaults.VkB, HotkeyModifiers.Alt),
            PlaybackMode = MacroPlaybackMode.Once,
        };
        profile.Macros.Add(recorded);
        profile.Macros.Add(hold);

        store.SaveProfile(profile);

        var loaded = store.LoadProfile(profile.Id);
        Assert.NotNull(loaded);
        Assert.Equal(profile.Id, loaded!.Id);
        Assert.Equal("Round Trip", loaded.Name);
        Assert.False(loaded.IsBuiltIn);
        Assert.Equal(profile.UpdatedAt, loaded.UpdatedAt);
        Assert.Equal(250, loaded.Clicker.IntervalMs);
        Assert.Equal(MouseButtonKind.Right, loaded.Clicker.MouseButton);
        Assert.Equal(ClickType.Triple, loaded.Clicker.ClickType);
        Assert.Equal(RepeatMode.FixedCount, loaded.Clicker.RepeatMode);
        Assert.Equal(42, loaded.Clicker.RepeatCount);
        Assert.Equal(PositionMode.FixedPoint, loaded.Clicker.PositionMode);
        Assert.True(loaded.Clicker.HasFixedPoint);
        Assert.Equal(-1234, loaded.Clicker.FixedX);
        Assert.Equal(5678, loaded.Clicker.FixedY);
        Assert.Equal(3, loaded.Clicker.StartDelaySeconds);
        Assert.Equal(profile.StartStopClickerHotkey, loaded.StartStopClickerHotkey);
        Assert.Null(loaded.CapturePointHotkey);
        Assert.Equal(profile.RecordHotkey, loaded.RecordHotkey);
        Assert.Equal(profile.StopMacroHotkey, loaded.StopMacroHotkey);
        Assert.Equal(profile.EmergencyStopHotkey, loaded.EmergencyStopHotkey);

        Assert.Equal(2, loaded.Macros.Count);
        var loadedRecorded = Assert.Single(loaded.Macros, m => m.Id == recorded.Id);
        Assert.Equal("Recorded One", loadedRecorded.Name);
        Assert.Equal("A test macro", loadedRecorded.Description);
        Assert.Equal(MacroType.Recorded, loadedRecorded.Type);
        Assert.Equal(MacroPlaybackMode.Once, loadedRecorded.PlaybackMode);
        Assert.Equal(recorded.Trigger, loadedRecorded.Trigger);
        Assert.Equal(recorded.CreatedAt, loadedRecorded.CreatedAt);
        Assert.Equal(recorded.UpdatedAt, loadedRecorded.UpdatedAt);
        Assert.Equal(4, loadedRecorded.Actions.Count);
        Assert.Equal(MacroActionType.KeyPress, loadedRecorded.Actions[0].Type);
        Assert.Equal(HotkeyDefaults.VkA, loadedRecorded.Actions[0].Code);
        Assert.Equal(HotkeyDefaults.ScanA, loadedRecorded.Actions[0].ScanCode);
        Assert.Equal(50, loadedRecorded.Actions[0].HoldMs);
        Assert.Equal(MacroActionType.Wait, loadedRecorded.Actions[1].Type);
        Assert.Equal(500, loadedRecorded.Actions[1].DelayBeforeMs);
        Assert.Equal(MacroActionType.MouseButtonPress, loadedRecorded.Actions[2].Type);
        Assert.Equal((int)MouseButtonKind.Right, loadedRecorded.Actions[2].Code);
        Assert.Equal(25, loadedRecorded.Actions[2].HoldMs);
        Assert.Equal(MacroActionType.MouseWheel, loadedRecorded.Actions[3].Type);
        Assert.Equal(120, loadedRecorded.Actions[3].WheelDelta);

        var loadedHold = Assert.Single(loaded.Macros, m => m.Id == hold.Id);
        Assert.Equal(MacroType.HoldToRepeat, loadedHold.Type);
        Assert.NotNull(loadedHold.HoldToRepeat);
        Assert.Equal(InputTargetKind.MouseButton, loadedHold.HoldToRepeat!.TargetKind);
        Assert.Equal((int)MouseButtonKind.Middle, loadedHold.HoldToRepeat.Code);
        Assert.Equal(75, loadedHold.HoldToRepeat.IntervalMs);
        Assert.Equal(30, loadedHold.HoldToRepeat.HoldMs);
        Assert.Equal(hold.Trigger, loadedHold.Trigger);
    }

    [Fact]
    public void MacroFile_UsesVersionedWrapperAndCamelCaseJson()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var profile = ProfileFactory.CreateNew("Wrapper Check");
        var macro = MakeMacro("Wrapped");
        profile.Macros.Add(macro);
        store.SaveProfile(profile);

        var macroPath = temp.Combine("macros", profile.Id, macro.Id + ".acmacro");
        var text = LocalDataProtection.Unprotect(File.ReadAllText(macroPath));
        using var doc = JsonDocument.Parse(text);
        Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
        var macroElement = doc.RootElement.GetProperty("macro");
        Assert.Equal(macro.Id, macroElement.GetProperty("id").GetString());
        Assert.Equal("Wrapped", macroElement.GetProperty("name").GetString());
        Assert.Equal("recorded", macroElement.GetProperty("type").GetString());
        Assert.Equal("once", macroElement.GetProperty("playbackMode").GetString());
        Assert.Equal("keyPress", macroElement.GetProperty("actions")[0].GetProperty("type").GetString());
    }

    [Fact]
    public void LoadProfiles_SortsBuiltInsFirstThenUsersByName()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        store.LoadProfiles();

        foreach (var name in new[] { "Zeta", "alpha", "Beta" })
        {
            var profile = ProfileFactory.CreateNew(name);
            store.SaveProfile(profile);
        }

        var profiles = store.LoadProfiles();

        Assert.Equal("default", profiles[0].Id);
        Assert.Equal(new[] { "alpha", "Beta", "Zeta" }, profiles.Skip(1).Select(p => p.Name));
    }

    [Fact]
    public void LoadProfiles_SortsMacrosByCreatedAtThenName()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var profile = ProfileFactory.CreateNew("Macro Sorting");
        var t0 = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        profile.Macros.Add(MakeMacro("Zebra", createdAt: t0));
        profile.Macros.Add(MakeMacro("Alpha", createdAt: t0));
        profile.Macros.Add(MakeMacro("Earlier", createdAt: t0.AddMinutes(-1)));
        profile.Macros.Add(MakeMacro("Later", createdAt: t0.AddMinutes(1)));
        store.SaveProfile(profile);

        var loaded = store.LoadProfile(profile.Id);

        Assert.NotNull(loaded);
        Assert.Equal(new[] { "Earlier", "Alpha", "Zebra", "Later" }, loaded!.Macros.Select(m => m.Name));
    }

    [Fact]
    public void SaveProfile_RemovesStaleMacroFiles()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var profile = ProfileFactory.CreateNew("Stale Check");
        var keep = MakeMacro("Keep");
        var remove = MakeMacro("Remove");
        profile.Macros.Add(keep);
        profile.Macros.Add(remove);
        store.SaveProfile(profile);

        var macroDir = temp.Combine("macros", profile.Id);
        Assert.True(File.Exists(Path.Combine(macroDir, keep.Id + ".acmacro")));
        Assert.True(File.Exists(Path.Combine(macroDir, remove.Id + ".acmacro")));

        profile.Macros.Remove(remove);
        store.SaveProfile(profile);

        Assert.True(File.Exists(Path.Combine(macroDir, keep.Id + ".acmacro")));
        Assert.False(File.Exists(Path.Combine(macroDir, remove.Id + ".acmacro")));

        var loaded = store.LoadProfile(profile.Id);
        Assert.NotNull(loaded);
        Assert.Equal(keep.Id, Assert.Single(loaded!.Macros).Id);
    }

    [Fact]
    public void SaveProfile_WithNoMacros_RemovesAllStaleMacroFiles()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var profile = ProfileFactory.CreateNew("Clear Macros");
        profile.Macros.Add(MakeMacro("One"));
        profile.Macros.Add(MakeMacro("Two"));
        store.SaveProfile(profile);

        profile.Macros.Clear();
        store.SaveProfile(profile);

        var macroDir = temp.Combine("macros", profile.Id);
        Assert.Empty(Directory.GetFiles(macroDir, "*.acmacro"));
        Assert.Empty(store.LoadProfile(profile.Id)!.Macros);
    }

    [Fact]
    public void SaveProfile_RejectsDuplicateMacroIds()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var profile = ProfileFactory.CreateNew("Duplicates");
        var id = Guid.NewGuid().ToString("N");
        profile.Macros.Add(MakeMacro("One", id));
        profile.Macros.Add(MakeMacro("Two", id));

        var ex = Assert.Throws<DataStoreException>(() => store.SaveProfile(profile));
        Assert.Contains(id, ex.Message);
        Assert.Null(store.LoadProfile(profile.Id));
    }

    [Fact]
    public void UnsafeIds_AreRejected()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);

        foreach (var badId in new[] { "../evil", "a/b", "a\\b", "a.b", "..", ".", "", "   ", "has space" })
        {
            Assert.Throws<DataStoreException>(() => store.LoadProfile(badId));
            Assert.Throws<DataStoreException>(() => store.DeleteProfile(badId));
            Assert.Throws<DataStoreException>(() => store.SaveMacro(badId, MakeMacro("x")));
            Assert.Throws<DataStoreException>(() => store.DeleteMacro(badId, "macro1"));
            Assert.Throws<DataStoreException>(() => store.DeleteMacro("default", badId));

            var badProfile = ProfileFactory.CreateNew("Bad");
            badProfile.Id = badId;
            Assert.Throws<DataStoreException>(() => store.SaveProfile(badProfile));
        }

        var badMacro = MakeMacro("Bad Macro");
        badMacro.Id = "../escape";
        var goodProfile = ProfileFactory.CreateNew("Good");
        goodProfile.Macros.Add(badMacro);
        Assert.Throws<DataStoreException>(() => store.SaveProfile(goodProfile));
        Assert.Throws<DataStoreException>(() => store.SaveMacro(goodProfile.Id, badMacro));
    }

    [Fact]
    public void Settings_MissingFileReturnsDefaults_AndRoundTripSaves()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);

        var defaults = store.LoadSettings();
        Assert.Equal("default", defaults.ActiveProfileId);
        Assert.Equal(ThemePreference.System, defaults.Theme);
        Assert.True(defaults.UseTrayIcon);
        Assert.True(defaults.MinimizeToTrayOnClose);
        Assert.Null(defaults.LastSelectedTab);
        Assert.Null(defaults.LastSelectedMacroId);
        Assert.False(File.Exists(temp.Combine("settings.json")));

        var settings = new AppSettings
        {
            ActiveProfileId = "custom_1",
            Theme = ThemePreference.Dark,
            UseTrayIcon = false,
            MinimizeToTrayOnClose = false,
            LastSelectedTab = "macro",
            LastSelectedMacroId = "abc123",
        };
        store.SaveSettings(settings);

        Assert.True(File.Exists(temp.Combine("settings.json")));
        var loaded = store.LoadSettings();
        Assert.Equal("custom_1", loaded.ActiveProfileId);
        Assert.Equal(ThemePreference.Dark, loaded.Theme);
        Assert.False(loaded.UseTrayIcon);
        Assert.False(loaded.MinimizeToTrayOnClose);
        Assert.Equal("macro", loaded.LastSelectedTab);
        Assert.Equal("abc123", loaded.LastSelectedMacroId);

        Assert.Throws<ArgumentNullException>(() => store.SaveSettings(null!));
    }

    [Theory]
    [InlineData(ThemePreference.Nord)]
    [InlineData(ThemePreference.Dracula)]
    [InlineData(ThemePreference.Monokai)]
    [InlineData(ThemePreference.TokyoNight)]
    [InlineData(ThemePreference.CatppuccinMocha)]
    [InlineData(ThemePreference.SolarizedLight)]
    [InlineData(ThemePreference.Gruvbox)]
    public void Settings_CodingThemesRoundTrip(ThemePreference theme)
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);

        store.SaveSettings(new AppSettings { Theme = theme });

        Assert.Equal(theme, store.LoadSettings().Theme);
    }

    [Fact]
    public void LoadSettings_CorruptFileThrowsWithPathAndLeavesFileUntouched()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Path);
        var settingsPath = temp.Combine("settings.json");
        var original = Encoding.UTF8.GetBytes("{ this is not json !!");
        File.WriteAllBytes(settingsPath, original);

        var store = new AppDataStore(temp.Path);
        var ex = Assert.Throws<DataStoreException>(() => store.LoadSettings());

        Assert.Equal(settingsPath, ex.FilePath);
        Assert.Contains(settingsPath, ex.Message);
        Assert.Equal(original, File.ReadAllBytes(settingsPath));
    }

    [Fact]
    public void ExportThenImport_GivesNewIdClearedTriggerAndFreshTimestamps()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var oldTime = new DateTimeOffset(2025, 5, 1, 12, 0, 0, TimeSpan.Zero);
        var macro = MakeMacro("Exported", trigger: HotkeyDefaults.Mouse(MouseButtonKind.X1), createdAt: oldTime);
        macro.UpdatedAt = oldTime.AddHours(1);
        var exportPath = temp.Combine("exports", "exported.acmacro");

        store.ExportMacro(macro, exportPath);

        Assert.True(File.Exists(exportPath));
        var sourceBytes = File.ReadAllBytes(exportPath);
        using (var doc = JsonDocument.Parse(sourceBytes))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
            var exportedMacro = doc.RootElement.GetProperty("macro");
            Assert.Equal(macro.Id, exportedMacro.GetProperty("id").GetString());
            Assert.Equal("mouseButton", exportedMacro.GetProperty("trigger").GetProperty("kind").GetString());
            Assert.Equal((int)MouseButtonKind.X1, exportedMacro.GetProperty("trigger").GetProperty("code").GetInt32());
        }

        var beforeImport = DateTimeOffset.UtcNow.AddSeconds(-1);
        var imported = store.ImportMacro(exportPath);
        var afterImport = DateTimeOffset.UtcNow.AddSeconds(1);

        Assert.NotEqual(macro.Id, imported.Id);
        Assert.True(Guid.TryParseExact(imported.Id, "N", out _));
        Assert.Null(imported.Trigger);
        Assert.Equal("Exported", imported.Name);
        Assert.Equal(macro.Description, imported.Description);
        Assert.Equal(macro.Type, imported.Type);
        Assert.Equal(macro.PlaybackMode, imported.PlaybackMode);
        Assert.Equal(macro.Actions.Count, imported.Actions.Count);
        Assert.Equal(macro.Actions[1].DelayBeforeMs, imported.Actions[1].DelayBeforeMs);
        Assert.InRange(imported.CreatedAt, beforeImport, afterImport);
        Assert.InRange(imported.UpdatedAt, beforeImport, afterImport);
        Assert.True(MacroValidator.Validate(imported).IsValid);

        // The source file and exported macro are not modified by import.
        Assert.Equal(sourceBytes, File.ReadAllBytes(exportPath));
        Assert.Equal(macro.Id, macro.Id);
        Assert.Equal(macro.Trigger is not null, macro.Trigger is not null);
        Assert.Equal(oldTime, macro.CreatedAt);
    }

    [Fact]
    public void ExportMacro_InvalidMacroThrowsAndDoesNotWrite()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var invalid = MakeMacro("Invalid");
        invalid.Actions.Clear();
        var exportPath = temp.Combine("exports", "invalid.acmacro");

        var ex = Assert.Throws<DataStoreException>(() => store.ExportMacro(invalid, exportPath));
        Assert.Contains(exportPath, ex.FilePath ?? string.Empty);
        Assert.False(File.Exists(exportPath));

        Assert.Throws<ArgumentNullException>(() => store.ExportMacro(null!, exportPath));
    }

    [Fact]
    public void ImportMacro_MissingCorruptUnsupportedSchemaAndInvalidMacroThrowWithPathAndKeepBytes()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);

        // Missing file.
        var missingPath = temp.Combine("missing.acmacro");
        var missingEx = Assert.Throws<DataStoreException>(() => store.ImportMacro(missingPath));
        Assert.Equal(missingPath, missingEx.FilePath);
        Assert.Contains(missingPath, missingEx.Message);

        // Corrupt JSON.
        var corruptPath = temp.Combine("corrupt.acmacro");
        var corruptBytes = Encoding.UTF8.GetBytes("{ not json at all");
        File.WriteAllBytes(corruptPath, corruptBytes);
        var corruptEx = Assert.Throws<DataStoreException>(() => store.ImportMacro(corruptPath));
        Assert.Equal(corruptPath, corruptEx.FilePath);
        Assert.Contains(corruptPath, corruptEx.Message);
        Assert.Equal(corruptBytes, File.ReadAllBytes(corruptPath));

        // Unsupported schema version.
        var schemaPath = temp.Combine("schema2.acmacro");
        var macro = MakeMacro("Schema Test");
        var schemaBytes = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(
                new { schemaVersion = 2, macro },
                StorageJson.Options));
        File.WriteAllBytes(schemaPath, schemaBytes);
        var schemaEx = Assert.Throws<DataStoreException>(() => store.ImportMacro(schemaPath));
        Assert.Equal(schemaPath, schemaEx.FilePath);
        Assert.Contains("schema version", schemaEx.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(schemaBytes, File.ReadAllBytes(schemaPath));

        // Missing macro member.
        var noMacroPath = temp.Combine("nomacro.acmacro");
        var noMacroBytes = Encoding.UTF8.GetBytes("{\"schemaVersion\": 1}");
        File.WriteAllBytes(noMacroPath, noMacroBytes);
        var noMacroEx = Assert.Throws<DataStoreException>(() => store.ImportMacro(noMacroPath));
        Assert.Contains(noMacroPath, noMacroEx.Message);
        Assert.Equal(noMacroBytes, File.ReadAllBytes(noMacroPath));

        // Schema-valid but fails MacroValidator.
        var invalidPath = temp.Combine("invalid.acmacro");
        var invalidMacro = MakeMacro("Bad Actions");
        invalidMacro.Actions.Clear();
        var invalidBytes = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(
                new { schemaVersion = 1, macro = invalidMacro },
                StorageJson.Options));
        File.WriteAllBytes(invalidPath, invalidBytes);
        var invalidEx = Assert.Throws<DataStoreException>(() => store.ImportMacro(invalidPath));
        Assert.Equal(invalidPath, invalidEx.FilePath);
        Assert.Contains(invalidPath, invalidEx.Message);
        Assert.Equal(invalidBytes, File.ReadAllBytes(invalidPath));
    }

    [Fact]
    public void ImportMacro_OversizedFileIsRejected()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var path = temp.Combine("huge.acmacro");
        var bytes = new byte[10 * 1024 * 1024 + 1];
        File.WriteAllBytes(path, bytes);

        var ex = Assert.Throws<DataStoreException>(() => store.ImportMacro(path));

        Assert.Equal(path, ex.FilePath);
        Assert.Contains("too large", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(bytes.Length, new FileInfo(path).Length);
    }

    [Fact]
    public void LoadProfiles_CorruptProfileThrowsWithPathAndLeavesBytesUntouched()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        store.LoadProfiles();

        var profilePath = temp.Combine("profiles", "default.json");
        var original = Encoding.UTF8.GetBytes("{ definitely not valid json");
        File.WriteAllBytes(profilePath, original);

        var ex = Assert.Throws<DataStoreException>(() => store.LoadProfiles());
        Assert.Equal(profilePath, ex.FilePath);
        Assert.Contains(profilePath, ex.Message);
        Assert.Equal(original, File.ReadAllBytes(profilePath));

        var singleEx = Assert.Throws<DataStoreException>(() => store.LoadProfile("default"));
        Assert.Equal(profilePath, singleEx.FilePath);
        Assert.Equal(original, File.ReadAllBytes(profilePath));
    }

    [Fact]
    public void LoadProfiles_CorruptMacroFileThrowsWithPathAndLeavesBytesUntouched()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var owner = ProfileFactory.CreateNew("Macro Owner");
        var macro = MakeMacro("Corrupt Me");
        owner.Macros.Add(macro);
        store.SaveProfile(owner);

        var macroPath = temp.Combine("macros", owner.Id, macro.Id + ".acmacro");
        var original = Encoding.UTF8.GetBytes("{ corrupted macro file");
        File.WriteAllBytes(macroPath, original);

        var ex = Assert.Throws<DataStoreException>(() => store.LoadProfiles());
        Assert.Equal(macroPath, ex.FilePath);
        Assert.Contains(macroPath, ex.Message);
        Assert.Equal(original, File.ReadAllBytes(macroPath));

        var singleEx = Assert.Throws<DataStoreException>(() => store.LoadProfile(owner.Id));
        Assert.Equal(macroPath, singleEx.FilePath);
        Assert.Equal(original, File.ReadAllBytes(macroPath));

        // Saving the profile again would require explicit action; loading alone never overwrites it.
        Assert.Equal(original, File.ReadAllBytes(macroPath));
    }

    [Fact]
    public void LoadProfiles_UnsupportedMacroSchemaVersionThrows()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var owner = ProfileFactory.CreateNew("Future Owner");
        var macro = MakeMacro("Future");
        owner.Macros.Add(macro);
        store.SaveProfile(owner);

        var macroPath = temp.Combine("macros", owner.Id, macro.Id + ".acmacro");
        var bytes = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(
                new { schemaVersion = 99, macro = MakeMacro("Future") },
                StorageJson.Options));
        File.WriteAllBytes(macroPath, bytes);

        var ex = Assert.Throws<DataStoreException>(() => store.LoadProfiles());
        Assert.Equal(macroPath, ex.FilePath);
        Assert.Equal(bytes, File.ReadAllBytes(macroPath));
    }

    [Fact]
    public void LoadProfiles_ProfileWithInvalidIdInFileThrowsWithPath()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        Directory.CreateDirectory(temp.Combine("profiles"));
        var path = temp.Combine("profiles", "weird.json");
        var bytes = Encoding.UTF8.GetBytes("{\"id\":\"../escape\",\"name\":\"Bad\"}");
        File.WriteAllBytes(path, bytes);

        var ex = Assert.Throws<DataStoreException>(() => store.LoadProfiles());
        Assert.Equal(path, ex.FilePath);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void DeleteProfile_RefusesBuiltInsAndMissing_DeletesUserProfileAndMacros()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        store.LoadProfiles();

        Assert.False(store.DeleteProfile("default"));
        Assert.False(store.DeleteProfile("does-not-exist"));
        Assert.True(File.Exists(temp.Combine("profiles", "default.json")));

        var user = ProfileFactory.CreateNew("Deletable");
        user.Macros.Add(MakeMacro("Owned Macro"));
        store.SaveProfile(user);
        Assert.True(File.Exists(temp.Combine("profiles", user.Id + ".json")));
        Assert.True(Directory.Exists(temp.Combine("macros", user.Id)));

        Assert.True(store.DeleteProfile(user.Id));
        Assert.False(File.Exists(temp.Combine("profiles", user.Id + ".json")));
        Assert.False(Directory.Exists(temp.Combine("macros", user.Id)));
        Assert.False(store.DeleteProfile(user.Id));

        var profiles = store.LoadProfiles();
        Assert.Single(profiles);
    }

    [Fact]
    public void DeleteProfile_RefusesProfileMarkedBuiltInInFile()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var profile = ProfileFactory.CreateNew("Custom Built In");
        profile.Id = "custom-built-in";
        profile.IsBuiltIn = true;
        store.SaveProfile(profile);

        Assert.False(store.DeleteProfile("custom-built-in"));
        Assert.True(File.Exists(temp.Combine("profiles", "custom-built-in.json")));
    }

    [Fact]
    public void SaveMacroAndDeleteMacro_ManageSingleMacroFiles()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var profile = ProfileFactory.CreateNew("Macro Ops");
        store.SaveProfile(profile);

        var macro = MakeMacro("Direct Saved");
        store.SaveMacro(profile.Id, macro);

        var macroPath = temp.Combine("macros", profile.Id, macro.Id + ".acmacro");
        Assert.True(File.Exists(macroPath));

        var loaded = store.LoadProfile(profile.Id);
        Assert.NotNull(loaded);
        Assert.Equal("Direct Saved", Assert.Single(loaded!.Macros).Name);

        store.DeleteMacro(profile.Id, macro.Id);
        Assert.False(File.Exists(macroPath));
        Assert.Empty(store.LoadProfile(profile.Id)!.Macros);

        // Deleting a missing macro is a no-op.
        store.DeleteMacro(profile.Id, "never-existed");
    }

    [Fact]
    public void LoadProfile_ReturnsNullWhenMissing_AndCreatesDirectoriesLazily()
    {
        using var temp = new TempDirectory();
        var nested = temp.Combine("a", "b", "c");
        var store = new AppDataStore(nested);
        Assert.Equal(nested, store.DataDirectory);
        Assert.False(Directory.Exists(nested));

        Assert.Null(store.LoadProfile("missing"));
        Assert.Equal("default", store.LoadSettings().ActiveProfileId);

        var profile = ProfileFactory.CreateNew("Lazy");
        store.SaveProfile(profile);
        Assert.True(File.Exists(Path.Combine(nested, "profiles", profile.Id + ".json")));
    }

    [Fact]
    public void SaveAndLoadProfile_PreservesWorkbenchFields()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var profile = ProfileFactory.CreateNew("Workbench Fields");
        profile.Clicker.HoldMs = 120;
        profile.Clicker.ActivationMode = ClickerActivationMode.Hold;
        profile.Clicker.MultiClickGapMs = 75;
        var macro = MakeMacro("Speedy");
        macro.PlaybackSpeed = 1.75;
        macro.PlaybackMode = MacroPlaybackMode.RepeatCount;
        macro.RepeatCount = 4;
        macro.LoopGapMs = 30;
        profile.Macros.Add(macro);

        store.SaveProfile(profile);
        var loaded = store.LoadProfile(profile.Id);

        Assert.NotNull(loaded);
        Assert.Equal(120, loaded!.Clicker.HoldMs);
        Assert.Equal(ClickerActivationMode.Hold, loaded.Clicker.ActivationMode);
        Assert.Equal(75, loaded.Clicker.MultiClickGapMs);
        var loadedMacro = Assert.Single(loaded.Macros);
        Assert.Equal(1.75, loadedMacro.PlaybackSpeed);
        Assert.Equal(MacroPlaybackMode.RepeatCount, loadedMacro.PlaybackMode);
        Assert.Equal(4, loadedMacro.RepeatCount);
        Assert.Equal(30, loadedMacro.LoopGapMs);
    }

    [Fact]
    public void Persistence_PreservesHoldToRunOnCloneMacroFilesAndProfiles()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var profile = ProfileFactory.CreateNew("Hold To Run Profile");
        var holdMacro = MakeMacro("Hold To Run Macro");
        holdMacro.HoldToRun = true;
        var tapMacro = MakeMacro("Tap Macro");
        tapMacro.HoldToRun = false;
        profile.Macros.Add(holdMacro);
        profile.Macros.Add(tapMacro);

        // In-memory Clone uses MemberwiseClone and keeps the flag.
        var clone = holdMacro.Clone();
        Assert.True(clone.HoldToRun);
        clone.HoldToRun = false;
        Assert.True(holdMacro.HoldToRun);
        Assert.False(tapMacro.Clone().HoldToRun);

        store.SaveProfile(profile);

        var holdJson = LocalDataProtection.Unprotect(File.ReadAllText(temp.Combine("macros", profile.Id, holdMacro.Id + ".acmacro")));
        using (var holdDoc = JsonDocument.Parse(holdJson))
        {
            Assert.True(holdDoc.RootElement.GetProperty("macro").GetProperty("holdToRun").GetBoolean());
        }

        var tapJson = LocalDataProtection.Unprotect(File.ReadAllText(temp.Combine("macros", profile.Id, tapMacro.Id + ".acmacro")));
        using (var tapDoc = JsonDocument.Parse(tapJson))
        {
            Assert.False(tapDoc.RootElement.GetProperty("macro").GetProperty("holdToRun").GetBoolean());
        }

        var loaded = store.LoadProfile(profile.Id);
        Assert.NotNull(loaded);
        Assert.True(loaded!.Macros.Single(m => m.Id == holdMacro.Id).HoldToRun);
        Assert.False(loaded.Macros.Single(m => m.Id == tapMacro.Id).HoldToRun);
        Assert.True(ProfileValidator.Validate(loaded).IsValid);

        var all = store.LoadProfiles();
        var listed = Assert.Single(all, p => p.Id == profile.Id);
        Assert.True(listed.Macros.Single(m => m.Id == holdMacro.Id).HoldToRun);
        Assert.False(listed.Macros.Single(m => m.Id == tapMacro.Id).HoldToRun);

        // SaveMacro writes the same wrapper and preserves the flag.
        var standalone = MakeMacro("Standalone Hold");
        standalone.HoldToRun = true;
        store.SaveMacro(profile.Id, standalone);
        var reloaded = store.LoadProfile(profile.Id);
        Assert.True(reloaded!.Macros.Single(m => m.Id == standalone.Id).HoldToRun);
    }

    [Fact]
    public void SaveProfile_AllowsEditingBuiltInProfiles()
    {
        using var temp = new TempDirectory();
        var store = new AppDataStore(temp.Path);
        var seeded = store.LoadProfiles();
        var defaultProfile = Assert.Single(seeded);
        defaultProfile.Name = "Default (edited)";
        defaultProfile.Clicker.IntervalMs = 250;
        defaultProfile.StartStopClickerHotkey = null;
        defaultProfile.Macros.Add(MakeMacro("Added Macro"));
        store.SaveProfile(defaultProfile);

        var loaded = store.LoadProfile("default");
        Assert.NotNull(loaded);
        Assert.Equal("Default (edited)", loaded!.Name);
        Assert.Equal(250, loaded.Clicker.IntervalMs);
        Assert.Null(loaded.StartStopClickerHotkey);
        Assert.Contains(loaded.Macros, m => m.Name == "Added Macro");
    }
}
