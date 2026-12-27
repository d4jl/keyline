using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoClicker.Core.Models;
using AutoClicker.Core.Persistence;
using AutoClicker.Core.Services;

namespace AutoClicker.Tests;

public class ProfileBundleServiceTests
{
    private static readonly DateTimeOffset OldTime = new(2025, 3, 4, 5, 6, 7, TimeSpan.Zero);

    private static AppProfile CreateUnboundStarterProfile()
    {
        var now = OldTime;
        var profile = ProfileFactory.CreateNew("Starter");
        profile.StartStopClickerHotkey = null;
        profile.Macros.Add(new MacroDefinition
        {
            Id = "tap000000000000000000000000000001",
            Name = "Tap F",
            Description = "Sends one short press of F.",
            Type = MacroType.Recorded,
            Actions = new List<MacroAction>
            {
                MacroAction.KeyPressAction(HotkeyDefaults.VkF, HotkeyDefaults.ScanF, 0, 50),
            },
            PlaybackMode = MacroPlaybackMode.Once,
            CreatedAt = now,
            UpdatedAt = now,
        });
        profile.Macros.Add(new MacroDefinition
        {
            Id = "hold00000000000000000000000000002",
            Name = "Hold Q",
            Description = "Repeats Q while its trigger is held.",
            Type = MacroType.HoldToRepeat,
            Actions = new List<MacroAction>(),
            HoldToRepeat = new HoldToRepeatConfig
            {
                TargetKind = InputTargetKind.Key,
                Code = HotkeyDefaults.VkQ,
                ScanCode = HotkeyDefaults.ScanQ,
                IntervalMs = 500,
                HoldMs = 100,
            },
            PlaybackMode = MacroPlaybackMode.Once,
            CreatedAt = now,
            UpdatedAt = now,
        });
        return profile;
    }

    private static AppProfile CreateRichProfile()
    {
        var profile = ProfileFactory.CreateNew("Rich Custom");
        profile.IsBuiltIn = false;
        profile.UpdatedAt = OldTime.AddDays(1);
        profile.Clicker = new ClickerConfig
        {
            IntervalMs = 250,
            MouseButton = MouseButtonKind.Right,
            ClickType = ClickType.Triple,
            RepeatMode = RepeatMode.FixedCount,
            RepeatCount = 77,
            RepeatDurationSeconds = 12.5,
            PositionMode = PositionMode.FixedPoint,
            FixedX = -500,
            FixedY = 300,
            HasFixedPoint = true,
            StartDelaySeconds = 4,
            MultiClickGapMs = 75,
            HoldMs = 120,
            ActivationMode = ClickerActivationMode.Hold,
        };
        profile.StartStopClickerHotkey = HotkeyDefaults.Mouse(MouseButtonKind.X1, HotkeyModifiers.Control);
        profile.CapturePointHotkey = HotkeyDefaults.Key(0x7A); // F11
        profile.RecordHotkey = HotkeyDefaults.Key(0x79, HotkeyModifiers.Shift); // Shift+F10
        profile.StopMacroHotkey = null;
        profile.PauseResumeHotkey = HotkeyDefaults.Key(0x79); // F10
        profile.EmergencyStopHotkey = HotkeyDefaults.Key(0x1B, HotkeyModifiers.Alt); // Alt+Esc

        var combo = new MacroDefinition
        {
            Id = "combo000000000000000000000000001",
            Name = "Combo",
            Description = "Rich recorded macro",
            Type = MacroType.Recorded,
            PlaybackMode = MacroPlaybackMode.LoopUntilStopped,
            RepeatCount = 9,
            LoopGapMs = 250,
            PlaybackSpeed = 1.5,
            HoldToRun = true,
            Trigger = HotkeyDefaults.Mouse(MouseButtonKind.X2, HotkeyModifiers.Control),
            CreatedAt = OldTime,
            UpdatedAt = OldTime.AddMinutes(1),
            Actions = new List<MacroAction>
            {
                MacroAction.KeyPressAction(0x41, 0x1E, 25, 60),
                MacroAction.WaitAction(500),
                MacroAction.MousePressAction(MouseButtonKind.Right, 10, 35),
                MacroAction.WheelAction(-240, 15),
                MacroAction.KeyPressAction(0x46, 0x21, 0, 45),
            },
        };

        var repeatThree = new MacroDefinition
        {
            Id = "repeat00000000000000000000000002",
            Name = "Repeat 3",
            Description = "Repeats three times",
            Type = MacroType.Recorded,
            PlaybackMode = MacroPlaybackMode.RepeatCount,
            RepeatCount = 3,
            LoopGapMs = 20,
            PlaybackSpeed = 0.75,
            HoldToRun = false,
            Trigger = HotkeyDefaults.Key(0x51), // Q
            CreatedAt = OldTime.AddMinutes(2),
            UpdatedAt = OldTime.AddMinutes(3),
            Actions = new List<MacroAction>
            {
                MacroAction.KeyPressAction(0x51, 0x10, 0, 50),
            },
        };

        var holdF = new MacroDefinition
        {
            Id = "holdf000000000000000000000000003",
            Name = "Hold F",
            Description = "Hold-to-repeat F",
            Type = MacroType.HoldToRepeat,
            PlaybackMode = MacroPlaybackMode.Once,
            RepeatCount = 1,
            LoopGapMs = 0,
            PlaybackSpeed = 1.25,
            Trigger = HotkeyDefaults.Key(0x52), // R
            CreatedAt = OldTime.AddMinutes(4),
            UpdatedAt = OldTime.AddMinutes(5),
            Actions = new List<MacroAction>(),
            HoldToRepeat = new HoldToRepeatConfig
            {
                TargetKind = InputTargetKind.Key,
                Code = 0x46,
                ScanCode = 0x21,
                IntervalMs = 150,
                HoldMs = 60,
            },
        };

        var holdMouse = new MacroDefinition
        {
            Id = "holdm000000000000000000000000004",
            Name = "Hold Mouse",
            Description = "Hold-to-repeat right mouse",
            Type = MacroType.HoldToRepeat,
            PlaybackMode = MacroPlaybackMode.Once,
            RepeatCount = 1,
            LoopGapMs = 0,
            PlaybackSpeed = 1.0,
            Trigger = null,
            CreatedAt = OldTime.AddMinutes(6),
            UpdatedAt = OldTime.AddMinutes(7),
            Actions = new List<MacroAction>(),
            HoldToRepeat = new HoldToRepeatConfig
            {
                TargetKind = InputTargetKind.MouseButton,
                Code = (int)MouseButtonKind.Right,
                ScanCode = 0,
                IntervalMs = 80,
                HoldMs = 20,
            },
        };

        profile.Macros.Add(combo);
        profile.Macros.Add(repeatThree);
        profile.Macros.Add(holdF);
        profile.Macros.Add(holdMouse);
        return profile;
    }

    private static void AssertClickerEqual(ClickerConfig expected, ClickerConfig actual)
    {
        Assert.Equal(expected.IntervalMs, actual.IntervalMs);
        Assert.Equal(expected.MouseButton, actual.MouseButton);
        Assert.Equal(expected.ClickType, actual.ClickType);
        Assert.Equal(expected.RepeatMode, actual.RepeatMode);
        Assert.Equal(expected.RepeatCount, actual.RepeatCount);
        Assert.Equal(expected.RepeatDurationSeconds, actual.RepeatDurationSeconds);
        Assert.Equal(expected.PositionMode, actual.PositionMode);
        Assert.Equal(expected.FixedX, actual.FixedX);
        Assert.Equal(expected.FixedY, actual.FixedY);
        Assert.Equal(expected.HasFixedPoint, actual.HasFixedPoint);
        Assert.Equal(expected.StartDelaySeconds, actual.StartDelaySeconds);
        Assert.Equal(expected.MultiClickGapMs, actual.MultiClickGapMs);
        Assert.Equal(expected.HoldMs, actual.HoldMs);
        Assert.Equal(expected.ActivationMode, actual.ActivationMode);
    }

    private static void AssertActionsEqual(IReadOnlyList<MacroAction> expected, IReadOnlyList<MacroAction> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Type, actual[i].Type);
            Assert.Equal(expected[i].Code, actual[i].Code);
            Assert.Equal(expected[i].ScanCode, actual[i].ScanCode);
            Assert.Equal(expected[i].WheelDelta, actual[i].WheelDelta);
            Assert.Equal(expected[i].DelayBeforeMs, actual[i].DelayBeforeMs);
            Assert.Equal(expected[i].HoldMs, actual[i].HoldMs);
        }
    }

    [Fact]
    public void Export_DefaultProfile_WritesVersionedCamelCaseBundle()
    {
        using var temp = new TempDirectory();
        var profile = ProfileFactory.CreateDefault();
        var exportPath = temp.Combine("exports", "nested", "default" + ProfileBundleService.FileExtension);
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        ProfileBundleService.Export(profile, exportPath);
        var after = DateTimeOffset.UtcNow.AddSeconds(1);

        Assert.True(File.Exists(exportPath));
        var bytes = File.ReadAllBytes(exportPath);
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.InRange(root.GetProperty("exportedAtUtc").GetDateTimeOffset(), before, after);
        Assert.Equal("default", root.GetProperty("profile").GetProperty("id").GetString());

        var clicker = root.GetProperty("profile").GetProperty("clicker");
        Assert.Equal("left", clicker.GetProperty("mouseButton").GetString());
        Assert.Equal("single", clicker.GetProperty("clickType").GetString());
        Assert.Equal("untilStopped", clicker.GetProperty("repeatMode").GetString());
        Assert.Equal("followCursor", clicker.GetProperty("positionMode").GetString());
        Assert.Equal("toggle", clicker.GetProperty("activationMode").GetString());
        Assert.Equal(0, clicker.GetProperty("holdMs").GetDouble());

        var profileElement = root.GetProperty("profile");
        Assert.True(profileElement.GetProperty("isBuiltIn").GetBoolean());
        Assert.True(profileElement.TryGetProperty("emergencyStopHotkey", out _));
        Assert.Equal(0, profileElement.GetProperty("macros").GetArrayLength());

        // No stray temp files were left behind.
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(exportPath)!, "*.acprofile"));
    }

    [Fact]
    public void Export_UnboundHotkeysAndMixedMacros_ContainsReadableEnumsAndNulls()
    {
        using var temp = new TempDirectory();
        var profile = CreateUnboundStarterProfile();
        var exportPath = temp.Combine("starter.acprofile");

        ProfileBundleService.Export(profile, exportPath);

        var json = File.ReadAllText(exportPath);
        using var doc = JsonDocument.Parse(json);
        var profileElement = doc.RootElement.GetProperty("profile");
        Assert.Equal(profile.Id, profileElement.GetProperty("id").GetString());
        Assert.True(profileElement.TryGetProperty("startStopClickerHotkey", out var startStop));
        Assert.Equal(JsonValueKind.Null, startStop.ValueKind);

        var macros = profileElement.GetProperty("macros");
        Assert.Equal(2, macros.GetArrayLength());
        Assert.Equal("recorded", macros[0].GetProperty("type").GetString());
        Assert.Equal("keyPress", macros[0].GetProperty("actions")[0].GetProperty("type").GetString());
        Assert.Contains(macros.EnumerateArray(), m => m.GetProperty("type").GetString() == "holdToRepeat");
        Assert.Contains("holdToRepeat", json);
        Assert.Contains("keyPress", json);
    }

    [Fact]
    public void ExportThenImport_DefaultProfile_BecomesNewNonBuiltInProfile()
    {
        using var temp = new TempDirectory();
        var source = ProfileFactory.CreateDefault();
        var exportPath = temp.Combine("default.acprofile");
        ProfileBundleService.Export(source, exportPath);
        var sourceBytes = File.ReadAllBytes(exportPath);
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        var imported = ProfileBundleService.Import(exportPath);
        var after = DateTimeOffset.UtcNow.AddSeconds(1);

        Assert.NotEqual("default", imported.Id);
        Assert.True(Guid.TryParseExact(imported.Id, "N", out _));
        Assert.Equal("Default", imported.Name);
        Assert.False(imported.IsBuiltIn);
        Assert.InRange(imported.UpdatedAt, before, after);
        Assert.NotEqual(source.UpdatedAt, imported.UpdatedAt);
        AssertClickerEqual(source.Clicker, imported.Clicker);
        Assert.Equal(source.StartStopClickerHotkey, imported.StartStopClickerHotkey);
        Assert.Equal(source.CapturePointHotkey, imported.CapturePointHotkey);
        Assert.Equal(source.RecordHotkey, imported.RecordHotkey);
        Assert.Equal(source.StopMacroHotkey, imported.StopMacroHotkey);
        Assert.Equal(source.EmergencyStopHotkey, imported.EmergencyStopHotkey);
        Assert.Empty(imported.Macros);
        Assert.True(ProfileValidator.Validate(imported).IsValid);
        Assert.Equal(sourceBytes, File.ReadAllBytes(exportPath));
    }

    [Fact]
    public void ExportThenImport_UnboundStarterProfile_PreservesUnboundHotkeysAndRefreshesMacroIds()
    {
        using var temp = new TempDirectory();
        var source = CreateUnboundStarterProfile();
        var sourceMacroIds = source.Macros.Select(m => m.Id).ToList();
        var sourceTimestamps = source.Macros.Select(m => (m.CreatedAt, m.UpdatedAt)).ToList();
        var exportPath = temp.Combine("starter.acprofile");
        ProfileBundleService.Export(source, exportPath);
        var sourceBytes = File.ReadAllBytes(exportPath);
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        var imported = ProfileBundleService.Import(exportPath);
        var after = DateTimeOffset.UtcNow.AddSeconds(1);

        Assert.NotEqual(source.Id, imported.Id);
        Assert.Equal("Starter", imported.Name);
        Assert.False(imported.IsBuiltIn);
        Assert.InRange(imported.UpdatedAt, before, after);
        Assert.Null(imported.StartStopClickerHotkey);
        Assert.Equal(source.CapturePointHotkey, imported.CapturePointHotkey);
        Assert.Equal(source.RecordHotkey, imported.RecordHotkey);
        Assert.Equal(source.StopMacroHotkey, imported.StopMacroHotkey);
        Assert.Equal(source.EmergencyStopHotkey, imported.EmergencyStopHotkey);
        AssertClickerEqual(source.Clicker, imported.Clicker);

        Assert.Equal(2, imported.Macros.Count);
        Assert.Equal(2, imported.Macros.Select(m => m.Id).Distinct().Count());
        foreach (var macro in imported.Macros)
        {
            Assert.DoesNotContain(macro.Id, sourceMacroIds);
            Assert.True(Guid.TryParseExact(macro.Id, "N", out _));
            Assert.InRange(macro.CreatedAt, before, after);
            Assert.InRange(macro.UpdatedAt, before, after);
            Assert.Null(macro.Trigger);
            Assert.False(macro.HoldToRun);
        }

        foreach (var original in source.Macros)
        {
            var copy = Assert.Single(imported.Macros, m => m.Name == original.Name);
            Assert.Equal(original.Description, copy.Description);
            Assert.Equal(original.Type, copy.Type);
            Assert.Equal(original.PlaybackMode, copy.PlaybackMode);
            Assert.Equal(original.PlaybackSpeed, copy.PlaybackSpeed);
            Assert.Equal(original.LoopGapMs, copy.LoopGapMs);
            Assert.Equal(original.HoldToRun, copy.HoldToRun);
            AssertActionsEqual(original.Actions, copy.Actions);
            if (original.HoldToRepeat is null)
            {
                Assert.Null(copy.HoldToRepeat);
            }
            else
            {
                Assert.NotNull(copy.HoldToRepeat);
                Assert.Equal(original.HoldToRepeat.TargetKind, copy.HoldToRepeat!.TargetKind);
                Assert.Equal(original.HoldToRepeat.Code, copy.HoldToRepeat.Code);
                Assert.Equal(original.HoldToRepeat.ScanCode, copy.HoldToRepeat.ScanCode);
                Assert.Equal(original.HoldToRepeat.IntervalMs, copy.HoldToRepeat.IntervalMs);
                Assert.Equal(original.HoldToRepeat.HoldMs, copy.HoldToRepeat.HoldMs);
            }
        }

        Assert.All(imported.Macros, m => Assert.DoesNotContain(
            (m.CreatedAt, m.UpdatedAt),
            sourceTimestamps));

        Assert.True(ProfileValidator.Validate(imported).IsValid);
        Assert.Equal(sourceBytes, File.ReadAllBytes(exportPath));
    }

    [Fact]
    public void ExportThenImport_RichCustomProfile_PreservesAllFields()
    {
        using var temp = new TempDirectory();
        var source = CreateRichProfile();
        Assert.True(ProfileValidator.Validate(source).IsValid, ProfileValidator.Validate(source).Summary);
        var sourceMacroIds = source.Macros.Select(m => m.Id).ToList();
        var exportPath = temp.Combine("rich.acprofile");

        ProfileBundleService.Export(source, exportPath);
        var sourceBytes = File.ReadAllBytes(exportPath);
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        var imported = ProfileBundleService.Import(exportPath);
        var after = DateTimeOffset.UtcNow.AddSeconds(1);

        Assert.NotEqual(source.Id, imported.Id);
        Assert.Equal("Rich Custom", imported.Name);
        Assert.False(imported.IsBuiltIn);
        Assert.InRange(imported.UpdatedAt, before, after);
        AssertClickerEqual(source.Clicker, imported.Clicker);
        Assert.Equal(ClickerActivationMode.Hold, imported.Clicker.ActivationMode);
        Assert.Equal(120, imported.Clicker.HoldMs);
        Assert.Equal(75, imported.Clicker.MultiClickGapMs);

        Assert.Equal(source.StartStopClickerHotkey, imported.StartStopClickerHotkey);
        Assert.Equal(source.CapturePointHotkey, imported.CapturePointHotkey);
        Assert.Equal(source.RecordHotkey, imported.RecordHotkey);
        Assert.Null(imported.StopMacroHotkey);
        Assert.Equal(source.PauseResumeHotkey, imported.PauseResumeHotkey);
        Assert.Equal(source.EmergencyStopHotkey, imported.EmergencyStopHotkey);

        Assert.Equal(source.Macros.Count, imported.Macros.Count);
        Assert.Equal(4, imported.Macros.Select(m => m.Id).Distinct().Count());

        foreach (var original in source.Macros)
        {
            var copy = Assert.Single(imported.Macros, m => m.Name == original.Name);
            Assert.NotEqual(original.Id, copy.Id);
            Assert.DoesNotContain(copy.Id, sourceMacroIds);
            Assert.True(Guid.TryParseExact(copy.Id, "N", out _));
            Assert.InRange(copy.CreatedAt, before, after);
            Assert.InRange(copy.UpdatedAt, before, after);
            Assert.NotEqual(original.CreatedAt, copy.CreatedAt);
            Assert.NotEqual(original.UpdatedAt, copy.UpdatedAt);
            Assert.Equal(original.Name, copy.Name);
            Assert.Equal(original.Description, copy.Description);
            Assert.Equal(original.Type, copy.Type);
            Assert.Equal(original.PlaybackMode, copy.PlaybackMode);
            Assert.Equal(original.RepeatCount, copy.RepeatCount);
            Assert.Equal(original.LoopGapMs, copy.LoopGapMs);
            Assert.Equal(original.PlaybackSpeed, copy.PlaybackSpeed);
            Assert.Equal(original.HoldToRun, copy.HoldToRun);
            Assert.Equal(original.Trigger, copy.Trigger);
            AssertActionsEqual(original.Actions, copy.Actions);

            if (original.HoldToRepeat is null)
            {
                Assert.Null(copy.HoldToRepeat);
            }
            else
            {
                Assert.NotNull(copy.HoldToRepeat);
                Assert.Equal(original.HoldToRepeat.TargetKind, copy.HoldToRepeat!.TargetKind);
                Assert.Equal(original.HoldToRepeat.Code, copy.HoldToRepeat.Code);
                Assert.Equal(original.HoldToRepeat.ScanCode, copy.HoldToRepeat.ScanCode);
                Assert.Equal(original.HoldToRepeat.IntervalMs, copy.HoldToRepeat.IntervalMs);
                Assert.Equal(original.HoldToRepeat.HoldMs, copy.HoldToRepeat.HoldMs);
            }
        }

        var combo = imported.Macros.Single(m => m.Name == "Combo");
        Assert.Equal(1.5, combo.PlaybackSpeed);
        Assert.Equal(250, combo.LoopGapMs);
        Assert.Equal(MacroPlaybackMode.LoopUntilStopped, combo.PlaybackMode);
        Assert.True(combo.HoldToRun);
        Assert.Equal(HotkeyDefaults.Mouse(MouseButtonKind.X2, HotkeyModifiers.Control), combo.Trigger);
        Assert.Equal(5, combo.Actions.Count);

        var repeatThree = imported.Macros.Single(m => m.Name == "Repeat 3");
        Assert.False(repeatThree.HoldToRun);
        Assert.False(imported.Macros.Single(m => m.Name == "Hold F").HoldToRun);

        var exportedJson = File.ReadAllText(exportPath);
        Assert.Contains("\"holdToRun\": true", exportedJson);
        Assert.Contains("\"holdToRun\": false", exportedJson);

        var importedValidation = ProfileValidator.Validate(imported);
        Assert.True(importedValidation.IsValid, importedValidation.Summary);
        Assert.Equal(sourceBytes, File.ReadAllBytes(exportPath));
    }

    [Fact]
    public void Export_InvalidProfile_ThrowsAndDoesNotCreateFile()
    {
        using var temp = new TempDirectory();
        var profile = ProfileFactory.CreateDefault();
        profile.EmergencyStopHotkey = null;
        var exportPath = temp.Combine("invalid.acprofile");

        var ex = Assert.Throws<DataStoreException>(() => ProfileBundleService.Export(profile, exportPath));
        Assert.StartsWith("Cannot export profile: ", ex.Message);
        Assert.Contains("Emergency Stop", ex.Message);
        Assert.False(File.Exists(exportPath));

        Assert.Throws<ArgumentNullException>(() => ProfileBundleService.Export(null!, exportPath));
        Assert.Throws<DataStoreException>(() => ProfileBundleService.Export(ProfileFactory.CreateDefault(), ""));
        Assert.Throws<DataStoreException>(() => ProfileBundleService.Export(ProfileFactory.CreateDefault(), "   "));
    }

    [Fact]
    public void Export_OverwritesExistingFileAtomically()
    {
        using var temp = new TempDirectory();
        var exportPath = temp.Combine("overwrite.acprofile");
        var first = ProfileFactory.CreateDefault();
        var second = ProfileFactory.CreateNew("Second Profile");
        ProfileBundleService.Export(first, exportPath);
        Assert.Contains("Default", File.ReadAllText(exportPath));

        ProfileBundleService.Export(second, exportPath);

        var json = File.ReadAllText(exportPath);
        Assert.DoesNotContain("\"name\": \"Default\"", json);
        var imported = ProfileBundleService.Import(exportPath);
        Assert.Equal("Second Profile", imported.Name);
        Assert.Single(Directory.GetFiles(temp.Path, "*.acprofile"));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));
    }

    [Fact]
    public void ExportAndImport_InvalidPathsAndFiles_ThrowReadableDataStoreExceptions()
    {
        using var temp = new TempDirectory();

        Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(null!));
        Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(""));
        Assert.Throws<DataStoreException>(() => ProfileBundleService.Import("   "));

        var missingPath = temp.Combine("missing.acprofile");
        var missingEx = Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(missingPath));
        Assert.Equal(missingPath, missingEx.FilePath);
        Assert.Contains(missingPath, missingEx.Message);

        var corruptPath = temp.Combine("corrupt.acprofile");
        var corruptBytes = Encoding.UTF8.GetBytes("{ this is not a bundle");
        File.WriteAllBytes(corruptPath, corruptBytes);
        var corruptEx = Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(corruptPath));
        Assert.Equal(corruptPath, corruptEx.FilePath);
        Assert.Contains(corruptPath, corruptEx.Message);
        Assert.Equal(corruptBytes, File.ReadAllBytes(corruptPath));

        var nullJsonPath = temp.Combine("null.acprofile");
        var nullBytes = Encoding.UTF8.GetBytes("null");
        File.WriteAllBytes(nullJsonPath, nullBytes);
        var nullEx = Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(nullJsonPath));
        Assert.Equal(nullJsonPath, nullEx.FilePath);
        Assert.Contains(nullJsonPath, nullEx.Message);
        Assert.Equal(nullBytes, File.ReadAllBytes(nullJsonPath));

        var noProfilePath = temp.Combine("noprofile.acprofile");
        var noProfileBytes = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"exportedAtUtc\":\"2026-01-01T00:00:00Z\"}");
        File.WriteAllBytes(noProfilePath, noProfileBytes);
        var noProfileEx = Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(noProfilePath));
        Assert.Equal(noProfilePath, noProfileEx.FilePath);
        Assert.Contains(noProfilePath, noProfileEx.Message);
        Assert.Contains("profile", noProfileEx.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(noProfileBytes, File.ReadAllBytes(noProfilePath));
    }

    [Fact]
    public void Import_UnsupportedSchemaVersion_ThrowsAndLeavesBytesUntouched()
    {
        using var temp = new TempDirectory();
        var exportPath = temp.Combine("valid.acprofile");
        ProfileBundleService.Export(ProfileFactory.CreateDefault(), exportPath);

        var node = JsonNode.Parse(File.ReadAllText(exportPath))!.AsObject();
        node["schemaVersion"] = 2;
        var path2 = temp.Combine("schema2.acprofile");
        File.WriteAllText(path2, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var bytes2 = File.ReadAllBytes(path2);

        var ex2 = Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(path2));
        Assert.Equal(path2, ex2.FilePath);
        Assert.Contains(path2, ex2.Message);
        Assert.Contains("2", ex2.Message);
        Assert.Contains("unsupported schema version", ex2.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(bytes2, File.ReadAllBytes(path2));

        // Missing schemaVersion (0) is also rejected.
        var node2 = JsonNode.Parse(File.ReadAllText(exportPath))!.AsObject();
        node2.Remove("schemaVersion");
        var missingPath = temp.Combine("noschema.acprofile");
        File.WriteAllText(missingPath, node2.ToJsonString());
        var bytesMissing = File.ReadAllBytes(missingPath);
        var exMissing = Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(missingPath));
        Assert.Contains("unsupported schema version", exMissing.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(bytesMissing, File.ReadAllBytes(missingPath));
    }

    [Fact]
    public void Import_InvalidProfiles_ThrowWithErrorSummaryAndLeaveSourceUntouched()
    {
        using var temp = new TempDirectory();
        var basePath = temp.Combine("rich.acprofile");
        ProfileBundleService.Export(CreateRichProfile(), basePath);
        var baseJson = File.ReadAllText(basePath);

        // Missing Emergency Stop hotkey (explicit null).
        var missingEmergency = JsonNode.Parse(baseJson)!.AsObject();
        missingEmergency["profile"]!["emergencyStopHotkey"] = null;
        var missingEmergencyPath = temp.Combine("missing-emergency.acprofile");
        File.WriteAllText(missingEmergencyPath, missingEmergency.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var missingEmergencyBytes = File.ReadAllBytes(missingEmergencyPath);
        var missingEmergencyEx = Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(missingEmergencyPath));
        Assert.Equal(missingEmergencyPath, missingEmergencyEx.FilePath);
        Assert.Contains(missingEmergencyPath, missingEmergencyEx.Message);
        Assert.Contains("Emergency Stop", missingEmergencyEx.Message);
        Assert.Equal(missingEmergencyBytes, File.ReadAllBytes(missingEmergencyPath));

        // Empty macro name.
        var emptyName = JsonNode.Parse(baseJson)!.AsObject();
        emptyName["profile"]!["macros"]![0]!["name"] = "   ";
        var emptyNamePath = temp.Combine("empty-name.acprofile");
        File.WriteAllText(emptyNamePath, emptyName.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var emptyNameBytes = File.ReadAllBytes(emptyNamePath);
        var emptyNameEx = Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(emptyNamePath));
        Assert.Equal(emptyNamePath, emptyNameEx.FilePath);
        Assert.Contains(emptyNamePath, emptyNameEx.Message);
        Assert.Contains("Macro name is required", emptyNameEx.Message);
        Assert.Equal(emptyNameBytes, File.ReadAllBytes(emptyNamePath));

        // Invalid action (key code out of range).
        var invalidAction = JsonNode.Parse(baseJson)!.AsObject();
        invalidAction["profile"]!["macros"]![0]!["actions"]![0]!["code"] = 0;
        var invalidActionPath = temp.Combine("invalid-action.acprofile");
        File.WriteAllText(invalidActionPath, invalidAction.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var invalidActionBytes = File.ReadAllBytes(invalidActionPath);
        var invalidActionEx = Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(invalidActionPath));
        Assert.Equal(invalidActionPath, invalidActionEx.FilePath);
        Assert.Contains(invalidActionPath, invalidActionEx.Message);
        Assert.Contains("key code", invalidActionEx.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(invalidActionBytes, File.ReadAllBytes(invalidActionPath));

        // Invalid playback speed.
        var invalidSpeed = JsonNode.Parse(baseJson)!.AsObject();
        invalidSpeed["profile"]!["macros"]![0]!["playbackSpeed"] = 3.5;
        var invalidSpeedPath = temp.Combine("invalid-speed.acprofile");
        File.WriteAllText(invalidSpeedPath, invalidSpeed.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var invalidSpeedBytes = File.ReadAllBytes(invalidSpeedPath);
        var invalidSpeedEx = Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(invalidSpeedPath));
        Assert.Contains("Playback speed", invalidSpeedEx.Message);
        Assert.Equal(invalidSpeedBytes, File.ReadAllBytes(invalidSpeedPath));

        // The original exported bundle remains importable and unchanged.
        var originalBytes = File.ReadAllBytes(basePath);
        var imported = ProfileBundleService.Import(basePath);
        Assert.Equal("Rich Custom", imported.Name);
        Assert.Equal(originalBytes, File.ReadAllBytes(basePath));
    }

    [Fact]
    public void Import_OversizedFileIsRejected()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("huge.acprofile");
        var bytes = new byte[10 * 1024 * 1024 + 1];
        File.WriteAllBytes(path, bytes);

        var ex = Assert.Throws<DataStoreException>(() => ProfileBundleService.Import(path));

        Assert.Equal(path, ex.FilePath);
        Assert.Contains("too large", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(bytes.Length, new FileInfo(path).Length);
    }

    [Fact]
    public void Export_DoesNotMutateSourceProfile()
    {
        using var temp = new TempDirectory();
        var source = CreateRichProfile();
        var before = JsonSerializer.Serialize(source, StorageJson.Options);
        var exportPath = temp.Combine("snapshot.acprofile");

        ProfileBundleService.Export(source, exportPath);

        Assert.Equal(before, JsonSerializer.Serialize(source, StorageJson.Options));
        Assert.Equal("Rich Custom", source.Name);
        Assert.True(source.IsBuiltIn == false);
        Assert.Equal(4, source.Macros.Count);
    }
}
